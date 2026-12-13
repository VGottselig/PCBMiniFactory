using PCBMiniFactory.Core;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;

namespace PCBMiniFactory.Workflow
{
    public enum ShapeKind
    {
        [Description("Linie")]
        Line,

        [Description("Rechteck")]
        Rectangle,

        [Description("Kreis")]
        Circle,

        [Description("Oval")]
        Ellipse,
    }

    /// <summary>
    /// Einfache Bearbeitung einer Vektorgrafik: Formen anlegen, Pfade treffen, verschieben, löschen. Koordinaten der
    /// Grafik sind die der Datei; die Maus liefert Maschinenkoordinaten, die über die Lage umgerechnet werden.
    /// </summary>
    public static class SvgEditing
    {
        /// <summary>Bezugspunkt der Lage für diese Grafik, wie in <see cref="SvgPlanner.Place"/>.</summary>
        public static Point2D Reference(VectorDrawing drawing, SvgPlacementSettings placement)
        {
            var b = drawing.Bounds;
            if (b.IsEmpty) return default;
            return placement.Origin switch
            {
                SvgOrigin.BottomLeft => new Point2D(b.MinX, b.MinY),
                SvgOrigin.Center => b.Center,
                _ => new Point2D(0, 0),
            };
        }

        /// <summary>Punkt auf der Maschine → Punkt in der Grafik.</summary>
        public static Point2D ToDocument(Point2D placed, VectorDrawing drawing, SvgPlacementSettings placement)
        {
            var r = Reference(drawing, placement);
            double f = placement.Scale / 100.0;
            return new Point2D((placed.X - placement.OffsetX) / f + r.X, (placed.Y - placement.OffsetY) / f + r.Y);
        }

        /// <summary>
        /// Nach einer Änderung der Grafik den Versatz so nachführen, dass alles Unveränderte auf der Maschine liegen bleibt,
        /// auch wenn sich der Bezugspunkt (linke untere Ecke, Mitte) verschoben hat.
        /// </summary>
        public static void KeepInPlace(VectorDrawing before, VectorDrawing after, SvgPlacementSettings placement)
        {
            if (after.Bounds.IsEmpty) return;
            // Eine leere Grafik hat den Bezugspunkt im Nullpunkt, so wie ToDocument gerechnet hat.
            var r0 = Reference(before, placement);
            var r1 = Reference(after, placement);
            double f = placement.Scale / 100.0;
            placement.OffsetX = Math.Round(placement.OffsetX + (r1.X - r0.X) * f, 4);
            placement.OffsetY = Math.Round(placement.OffsetY + (r1.Y - r0.Y) * f, 4);
        }

        /// <summary>Eine Form zwischen zwei Punkten (Grafik-Koordinaten). Null, wenn sie keine Ausdehnung hat.</summary>
        /// <param name="a">Linie: Anfang. Rechteck, Oval: eine Ecke. Kreis: Mitte.</param>
        /// <param name="b">Linie: Ende. Rechteck, Oval: gegenüberliegende Ecke. Kreis: Punkt auf dem Rand.</param>
        public static DrawingPath CreateShape(ShapeKind kind, Point2D a, Point2D b, bool filled, string color)
        {
            double dx = b.X - a.X, dy = b.Y - a.Y;
            switch (kind)
            {
                case ShapeKind.Line:
                    if (Math.Abs(dx) < 1e-6 && Math.Abs(dy) < 1e-6) return null;
                    return new DrawingPath(false, color, new[] { new Polyline(new[] { a, b }) });
                case ShapeKind.Rectangle:
                {
                    if (Math.Abs(dx) < 1e-6 || Math.Abs(dy) < 1e-6) return null;
                    double x0 = Math.Min(a.X, b.X), x1 = Math.Max(a.X, b.X), y0 = Math.Min(a.Y, b.Y), y1 = Math.Max(a.Y, b.Y);
                    var ring = new[] { new Point2D(x0, y0), new Point2D(x1, y0), new Point2D(x1, y1), new Point2D(x0, y1), new Point2D(x0, y0) };
                    return new DrawingPath(filled, color, new[] { new Polyline(ring) });
                }
                case ShapeKind.Circle:
                {
                    double r = Math.Sqrt(dx * dx + dy * dy);
                    if (r < 1e-6) return null;
                    return new DrawingPath(filled, color, new[] { Ellipse(a, r, r) });
                }
                case ShapeKind.Ellipse:
                {
                    if (Math.Abs(dx) < 1e-6 || Math.Abs(dy) < 1e-6) return null;
                    var c = new Point2D((a.X + b.X) / 2, (a.Y + b.Y) / 2);
                    return new DrawingPath(filled, color, new[] { Ellipse(c, Math.Abs(dx) / 2, Math.Abs(dy) / 2) });
                }
                default:
                    throw new ArgumentOutOfRangeException(nameof(kind));
            }
        }

        /// <summary>Geschlossener Linienzug, fein genug für Laser und Fräser (Sehnenfehler unter 0,01 mm).</summary>
        public static Polyline Ellipse(Point2D center, double rx, double ry)
        {
            double r = Math.Max(rx, ry);
            int n = (int)Math.Ceiling(Math.PI / Math.Acos(Math.Max(-1, 1 - Math.Min(0.01, r) / r)));
            n = Math.Clamp(n, 24, 720);
            var points = new List<Point2D>(n + 1);
            for (int i = 0; i < n; i++)
            {
                double t = 2 * Math.PI * i / n;
                points.Add(new Point2D(center.X + rx * Math.Cos(t), center.Y + ry * Math.Sin(t)));
            }
            points.Add(points[0]);
            return new Polyline(points);
        }

        /// <summary>Der oberste Pfad unter dem Punkt: in einer Füllung oder nahe an einer Linie. -1: keiner.</summary>
        public static int HitTest(VectorDrawing drawing, Point2D p, double tolerance)
        {
            for (int i = drawing.Paths.Count - 1; i >= 0; i--)
            {
                var path = drawing.Paths[i];
                if (path.Subpaths.Any(l => DistanceTo(l, p) <= tolerance)) return i;
                if (path.IsFill && Inside(path, p)) return i;
            }
            return -1;
        }

        public static DrawingPath Translate(DrawingPath path, Point2D delta) =>
            path with { Subpaths = path.Subpaths.Select(l => new Polyline(l.Points.Select(q => new Point2D(q.X + delta.X, q.Y + delta.Y)).ToList())).ToList() };

        /// <summary>Gefüllt oder nicht: Linien, die nicht geschlossen sind, bleiben Linien.</summary>
        public static DrawingPath WithFill(DrawingPath path, bool filled) =>
            filled && !path.Subpaths.All(DrawingPath.IsClosed) ? path : path with { IsFill = filled };

        public static VectorDrawing Replace(VectorDrawing drawing, int index, DrawingPath path)
        {
            var paths = drawing.Paths.ToList();
            if (path == null) paths.RemoveAt(index);
            else paths[index] = path;
            return new VectorDrawing(drawing.Name, paths);
        }

        public static VectorDrawing Add(VectorDrawing drawing, DrawingPath path) =>
            new VectorDrawing(drawing.Name, drawing.Paths.Append(path).ToList());

        private static bool Inside(DrawingPath path, Point2D p)
        {
            // Gerade-ungerade über alle Teilpfade: Löcher zählen nicht als getroffen.
            int crossings = 0;
            foreach (var line in path.Subpaths)
            {
                var pts = line.Points;
                for (int i = 0, j = pts.Count - 1; i < pts.Count; j = i++)
                {
                    if ((pts[i].Y > p.Y) != (pts[j].Y > p.Y)
                        && p.X < (pts[j].X - pts[i].X) * (p.Y - pts[i].Y) / (pts[j].Y - pts[i].Y) + pts[i].X)
                        crossings++;
                }
            }
            return crossings % 2 == 1;
        }

        private static double DistanceTo(Polyline line, Point2D p)
        {
            double best = double.MaxValue;
            for (int i = 1; i < line.Points.Count; i++)
                best = Math.Min(best, Segment(line.Points[i - 1], line.Points[i], p));
            if (line.Points.Count == 1) best = Math.Min(best, Dist(line.Points[0], p));
            return best;
        }

        private static double Segment(Point2D a, Point2D b, Point2D p)
        {
            double dx = b.X - a.X, dy = b.Y - a.Y, len = dx * dx + dy * dy;
            double t = len <= 0 ? 0 : Math.Clamp(((p.X - a.X) * dx + (p.Y - a.Y) * dy) / len, 0, 1);
            return Dist(new Point2D(a.X + t * dx, a.Y + t * dy), p);
        }

        private static double Dist(Point2D a, Point2D b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));
    }
}
