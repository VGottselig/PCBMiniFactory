using ClipperLib;
using PCBMiniFactory.Core;
using System;
using System.Collections.Generic;
using System.Linq;

namespace PCBMiniFactory.Toolpath
{
    using ClipperPolygons = List<List<IntPoint>>;

    public static class OffsetPolyLinesCalculator
    {
        // Muss zur Skalierung im Import passen.
        private const double ClipperUnitsPerMm = 1E5;

        /// <summary>Legt Bahnen außen um die Polygone, zum Freistellen von Kupfer.</summary>
        public static ToolpathSet Negative(IReadOnlyList<Polygon> polygons, float width, int count)
        {
            RequireWidth(width);
            if (count < 0) throw new ArgumentOutOfRangeException(nameof(count), count, "Die Anzahl darf nicht negativ sein.");
            return ToSortedSet(GetOutwardShells(ToClipper(polygons), Math.Abs(width), count));
        }

        /// <summary>Füllt die Polygone von außen nach innen vollständig.</summary>
        public static ToolpathSet Positive(IReadOnlyList<Polygon> polygons, float width)
        {
            RequireWidth(width);
            return ToSortedSet(GetInwardFill(ToClipper(polygons), Math.Abs(width)));
        }

        /// <summary>
        /// Füllt die Polygone mit Bahnen der Breite <paramref name="width"/>, sodass die Linienkante genau auf der
        /// Kontur liegt: die erste Bahn um die halbe Breite nach innen, jede weitere um eine Breite.
        /// Bereiche schmaler als eine Linienbreite entfallen.
        /// </summary>
        public static ToolpathSet Fill(IReadOnlyList<Polygon> polygons, double width)
        {
            RequireWidth((float)width);
            var clipperPolygons = ToClipper(polygons);
            if (clipperPolygons.Count == 0) return new ToolpathSet();
            double w = Math.Abs(width);
            var first = Clipper.OffsetPolygons(clipperPolygons, -w / 2 * ClipperUnitsPerMm, JoinType.jtMiter);
            if (first.Count == 0) return new ToolpathSet();
            var shells = new List<ClipperPolygons> { first };
            shells.AddRange(GetInwardFill(first, (float)w));
            return ToSortedSet(shells, exact: true);
        }

        private static void RequireWidth(float width)
        {
            if (width == 0) throw new ArgumentOutOfRangeException(nameof(width), width, "Die Linienbreite darf nicht 0 sein.");
        }

        private static ToolpathSet ToSortedSet(List<ClipperPolygons> shells, bool exact = false)
        {
            if (shells.Count == 0) return new ToolpathSet();
            ClipperPolygons passes = SortByNearestStart(shells.SelectMany(p => p).ToList());
            ClipperPolygons outlines = SortByNearestStart(shells.First());
            return new ToolpathSet { Outlines = ToPolylines(outlines, exact), Passes = ToPolylines(passes, exact) };
        }

        private static List<ClipperPolygons> GetOutwardShells(ClipperPolygons polygons, float width, int count)
        {
            var shells = new List<ClipperPolygons>();
            double offset = width * ClipperUnitsPerMm;
            for (int i = 0; i < count && polygons.Count > 0; i++)
            {
                polygons = Clipper.OffsetPolygons(polygons, offset, JoinType.jtMiter);
                if (polygons.Count == 0) break;
                shells.Add(polygons);
            }
            return shells;
        }

        private static List<ClipperPolygons> GetInwardFill(ClipperPolygons polygons, float width)
        {
            var shells = new List<ClipperPolygons>();
            if (polygons.Count == 0) return shells;

            double offset = -width * ClipperUnitsPerMm;
            // Eine nach innen schrumpfende Fläche ist spätestens nach der halben Ausdehnung leer.
            // Die Grenze schützt nur vor einer Endlosschleife, im Normalfall wird sie nicht erreicht.
            int maxSteps = (int)Math.Ceiling(LargestExtent(polygons) / 2 / -offset) + 2;
            while (true)
            {
                polygons = Clipper.OffsetPolygons(polygons, offset, JoinType.jtMiter);
                if (polygons.Count == 0) return shells;
                if (shells.Count >= maxSteps)
                    throw new InvalidOperationException("Die Fläche wird beim Füllen nicht kleiner.");
                shells.Add(polygons);
            }
        }

        private static double LargestExtent(ClipperPolygons polygons)
        {
            var points = polygons.SelectMany(p => p).ToList();
            return Math.Max(
                points.Max(p => p.X) - points.Min(p => p.X),
                points.Max(p => p.Y) - points.Min(p => p.Y));
        }

        private static ClipperPolygons SortByNearestStart(ClipperPolygons polygons)
        {
            var remaining = polygons.Where(p => p.Count > 0).ToList();
            var sorted = new ClipperPolygons(remaining.Count);
            var position = new IntPoint();
            while (remaining.Count > 0)
            {
                int nearest = 0;
                double nearestDistance = double.MaxValue;
                for (int i = 0; i < remaining.Count; i++)
                {
                    double distance = Distance(remaining[i][0], position);
                    if (distance < nearestDistance)
                    {
                        nearest = i;
                        nearestDistance = distance;
                    }
                }
                sorted.Add(remaining[nearest]);
                position = remaining[nearest][0];
                remaining.RemoveAt(nearest);
            }
            return sorted;
        }

        private static double Distance(IntPoint a, IntPoint b)
        {
            return Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));
        }

        private static ClipperPolygons ToClipper(IReadOnlyList<Polygon> polygons)
        {
            return polygons
                .Select(p => p.Points
                    .Select(v => new IntPoint((long)Math.Round(v.X * ClipperUnitsPerMm), (long)Math.Round(v.Y * ClipperUnitsPerMm)))
                    .ToList())
                .ToList();
        }

        private static List<Polyline> ToPolylines(ClipperPolygons polygons, bool exact)
        {
            return polygons.Select(p => ToPolyline(p, exact)).ToList();
        }

        private static Polyline ToPolyline(List<IntPoint> polygon, bool exact)
        {
            // Die Division über float entspricht dem bisherigen Verhalten von Negative und Positive und bestimmt
            // dort die Werte im G-Code. Siehe TODO.md: Sie kostet bei 100 mm rund 8 µm Genauigkeit.
            // Neue Verfahren rechnen genau.
            var points = polygon.Select(p => exact
                    ? new Point2D(p.X / ClipperUnitsPerMm, p.Y / ClipperUnitsPerMm)
                    : new Point2D(p.X / 100000.0f, p.Y / 100000.0f))
                .ToList();
            if (points.Count > 0 && points[^1] != points[0]) points.Add(points[0]);
            return new Polyline(points);
        }
    }
}
