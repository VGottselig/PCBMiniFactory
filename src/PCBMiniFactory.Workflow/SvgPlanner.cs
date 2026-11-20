using PCBMiniFactory.Core;
using PCBMiniFactory.Machine;
using PCBMiniFactory.Toolpath;
using System;
using System.Collections.Generic;
using System.Linq;

namespace PCBMiniFactory.Workflow
{
    /// <summary>Berechnet für eine SVG-Grafik die Werkzeugwege einer Bearbeitung, mit Laser oder Fräser.</summary>
    public static class SvgPlanner
    {
        public static Tool ToolOf(SvgOperation operation) =>
            operation is SvgOperation.LaserFill or SvgOperation.LaserLines ? Tool.Laser : Tool.Spindle;

        /// <summary>Die Grafik so, wie sie auf der Maschine liegt: Bezugspunkt auf dem Versatz, skaliert.</summary>
        public static VectorDrawing Place(VectorDrawing drawing, SvgPlacementSettings placement)
        {
            if (drawing == null) throw new ArgumentNullException(nameof(drawing));
            if (placement.Scale <= 0) throw new ArgumentOutOfRangeException(nameof(placement.Scale), "Die Größe muss größer als 0 % sein.");
            var b = drawing.Bounds;
            Point2D reference = b.IsEmpty ? default : placement.Origin switch
            {
                SvgOrigin.BottomLeft => new Point2D(b.MinX, b.MinY),
                SvgOrigin.Center => b.Center,
                _ => new Point2D(0, 0),
            };
            double f = placement.Scale / 100.0;
            Point2D Map(Point2D p) => new Point2D((p.X - reference.X) * f + placement.OffsetX, (p.Y - reference.Y) * f + placement.OffsetY);
            var paths = drawing.Paths
                .Select(p => p with { Subpaths = p.Subpaths.Select(l => new Polyline(l.Points.Select(Map).ToList())).ToList() })
                .ToList();
            return new VectorDrawing(drawing.Name, paths);
        }

        /// <summary>Alle Füllungen und Linien zur Orientierung in der Vorschau.</summary>
        public static IReadOnlyList<Polyline> Context(VectorDrawing placed) =>
            placed.Paths.SelectMany(p => p.Subpaths).ToList();

        /// <param name="placed">Grafik in Maschinenkoordinaten, aus <see cref="Place"/>.</param>
        public static StepOutput Plan(VectorDrawing placed, SvgSettings settings, SvgOperation operation, IProgress<double> progress = null)
        {
            if (placed == null) throw new ArgumentNullException(nameof(placed));
            if (settings == null) throw new ArgumentNullException(nameof(settings));
            double material = settings.Placement.MaterialHeight;
            var context = Context(placed);
            switch (operation)
            {
                case SvgOperation.LaserFill:
                {
                    var s = settings.LaserFill;
                    if (s.LineWidth <= 0) throw new ArgumentOutOfRangeException(nameof(s.LineWidth), "Die Linienbreite muss größer als 0 sein.");
                    var paths = StepPlanner.FillArea(Fills(placed, s.Color), s.LineWidth, s.HatchAngle, s.HatchSpacing, s.ContourPasses, progress, s.HatchRest);
                    return Laser(Repeat(paths, s.Passes), context, s.LineWidth, s.Feed, s.Power, material);
                }
                case SvgOperation.LaserLines:
                {
                    var s = settings.LaserLines;
                    if (s.Side != CutSide.OnLine && s.Kerf <= 0) throw new ArgumentOutOfRangeException(nameof(s.Kerf), "Die Schnittbreite muss größer als 0 sein.");
                    var paths = Lines(placed, s.Color, s.Side, s.Kerf / 2);
                    return Laser(Repeat(paths, s.Passes), context, s.Side == CutSide.OnLine ? 0.1 : s.Kerf, s.Feed, s.Power, material);
                }
                case SvgOperation.MillEngrave:
                {
                    var s = settings.MillEngrave;
                    if (s.Depth <= 0) throw new ArgumentOutOfRangeException(nameof(s.Depth), "Die Tiefe muss größer als 0 sein.");
                    if (s.Depth > material) throw new ArgumentOutOfRangeException(nameof(s.Depth), "Die Tiefe ist größer als die Materialstärke.");
                    var paths = Lines(placed, s.Color, CutSide.OnLine, 0);
                    var mill = new MillSettings
                    {
                        MaterialHeight = material,
                        TravelHeight = s.TravelHeight,
                        DepthPerPass = s.DepthPerPass,
                        ExtraDepth = -(material - s.Depth),
                        Feed = s.Feed,
                        PlungeFeed = s.PlungeFeed,
                    };
                    return new StepOutput(Tool.Spindle, paths, Array.Empty<Drill>(), context, s.ToolDiameter, m => MillJob.Run(m, paths, mill));
                }
                case SvgOperation.MillPocket:
                {
                    var s = settings.MillPocket;
                    if (s.ToolDiameter <= 0) throw new ArgumentOutOfRangeException(nameof(s.ToolDiameter), "Der Fräserdurchmesser muss größer als 0 sein.");
                    if (s.Depth <= 0) throw new ArgumentOutOfRangeException(nameof(s.Depth), "Die Tiefe muss größer als 0 sein.");
                    if (s.Depth > material) throw new ArgumentOutOfRangeException(nameof(s.Depth), "Die Tiefe ist größer als die Materialstärke.");
                    var paths = StepPlanner.FillArea(Fills(placed, s.Color), s.ToolDiameter, s.HatchAngle, s.Stepover, s.ContourPasses, progress, hatchRest: true);
                    var mill = new MillSettings
                    {
                        MaterialHeight = material,
                        TravelHeight = s.TravelHeight,
                        DepthPerPass = s.DepthPerPass,
                        ExtraDepth = -(material - s.Depth),
                        Feed = s.Feed,
                        PlungeFeed = s.PlungeFeed,
                        LayerByLayer = true,
                    };
                    return new StepOutput(Tool.Spindle, paths, Array.Empty<Drill>(), context, s.ToolDiameter, m => MillJob.Run(m, paths, mill));
                }
                case SvgOperation.MillCut:
                    return Cut(placed, settings.MillCut, material, context);
                default:
                    throw new ArgumentOutOfRangeException(nameof(operation));
            }
        }

        private static StepOutput Cut(VectorDrawing placed, SvgCutSettings s, double material, IReadOnlyList<Polyline> context)
        {
            if (s.ToolDiameter <= 0) throw new ArgumentOutOfRangeException(nameof(s.ToolDiameter), "Der Fräserdurchmesser muss größer als 0 sein.");
            if (s.TabCount < 0) throw new ArgumentOutOfRangeException(nameof(s.TabCount), "Die Anzahl der Haltestege darf nicht negativ sein.");
            if (s.TabCount > 0 && s.TabWidth <= 0) throw new ArgumentOutOfRangeException(nameof(s.TabWidth), "Die Stegbreite muss größer als 0 sein.");
            if (s.TabCount > 0 && (s.TabHeight <= 0 || s.TabHeight > material))
                throw new ArgumentOutOfRangeException(nameof(s.TabHeight), "Die Stegstärke muss zwischen 0 und der Materialstärke liegen.");

            // Kleine Konturen zuerst, damit das Teil bis zuletzt hält.
            var contours = Shift(Areas(placed, s.Color), s.Side, s.ToolDiameter / 2)
                .OrderBy(p => Math.Abs(PolygonOperations.SignedArea(p)))
                .ToList();
            var paths = PolygonOperations.ToClosedPolylines(contours).ToList();
            // Stege nur an Außenkonturen: gleiche Umlaufrichtung wie die größte Kontur. Ausschnitte dürfen herausfallen.
            double tabLength = s.TabWidth + s.ToolDiameter;
            double outerSign = contours.Count == 0 ? 1 : Math.Sign(PolygonOperations.SignedArea(contours[^1]));
            var tabs = contours
                .Select((polygon, i) => Math.Sign(PolygonOperations.SignedArea(polygon)) == outerSign ? StepPlanner.TabCenters(paths[i], s.TabCount, tabLength) : Array.Empty<double>())
                .Select(t => (IReadOnlyList<double>)t)
                .ToList();
            // Offene Linien zuletzt, ohne Stege.
            paths.AddRange(OpenStrokes(placed, s.Color));
            var mill = new MillSettings
            {
                MaterialHeight = material,
                TravelHeight = s.TravelHeight,
                DepthPerPass = s.DepthPerPass,
                ExtraDepth = s.ExtraDepth,
                Feed = s.Feed,
                PlungeFeed = s.PlungeFeed,
                TabLength = tabLength,
                TabHeight = s.TabHeight,
            };
            var markers = paths.Take(tabs.Count)
                .SelectMany((p, i) => tabs[i].Select(c => StepPlanner.Section(p, c - s.TabWidth / 2, c + s.TabWidth / 2)))
                .ToList();
            return new StepOutput(Tool.Spindle, paths, Array.Empty<Drill>(), context, s.ToolDiameter, m => MillJob.Run(m, paths, mill, tabs))
            { Tabs = markers };
        }

        private static StepOutput Laser(IReadOnlyList<Polyline> paths, IReadOnlyList<Polyline> context, double lineWidth, int feed, double power, double materialHeight)
        {
            if (feed <= 0) throw new ArgumentOutOfRangeException(nameof(feed), "Der Vorschub muss größer als 0 sein.");
            double fraction = Math.Clamp(power, 0, 100) / 100.0;
            return new StepOutput(Tool.Laser, paths, Array.Empty<Drill>(), context, lineWidth,
                m => LaserJob.Run(m, paths, feed, materialHeight),
                profile => profile with { LaserPower = (int)Math.Round(profile.LaserPower * fraction, MidpointRounding.AwayFromZero) });
        }

        private static IReadOnlyList<Polyline> Repeat(IReadOnlyList<Polyline> paths, int passes)
        {
            if (passes < 1) throw new ArgumentOutOfRangeException(nameof(passes), "Es muss mindestens einen Durchgang geben.");
            return passes == 1 ? paths : Enumerable.Repeat(paths, passes).SelectMany(p => p).ToList();
        }

        private static bool Matches(DrawingPath path, string color) =>
            string.IsNullOrEmpty(color) || color == SvgSettings.AllColors || string.Equals(path.Color, color, StringComparison.OrdinalIgnoreCase);

        /// <summary>Gefüllte Flächen der Farbe, jede mit ihrer Füllregel, zusammen vereinigt.</summary>
        public static IReadOnlyList<Polygon> Fills(VectorDrawing drawing, string color) =>
            PolygonOperations.Union(drawing.Paths
                .Where(p => p.IsFill && Matches(p, color))
                .SelectMany(p => PolygonOperations.Union(ToPolygons(p.Subpaths), p.EvenOdd))
                .ToList());

        /// <summary>Füllungen und geschlossene Linien als Flächen: das, was ausgeschnitten wird.</summary>
        public static IReadOnlyList<Polygon> Areas(VectorDrawing drawing, string color)
        {
            // Geschlossene Linien eines Pfads wie „evenodd“: Ein Ring aus zwei Kreisen ist ein Ring.
            var strokes = drawing.Paths
                .Where(p => !p.IsFill && Matches(p, color))
                .SelectMany(p => PolygonOperations.Union(ToPolygons(p.Subpaths.Where(DrawingPath.IsClosed)), evenOdd: true));
            return PolygonOperations.Union(Fills(drawing, color).Concat(strokes).ToList());
        }

        private static IEnumerable<Polyline> OpenStrokes(VectorDrawing drawing, string color) =>
            drawing.Paths.Where(p => !p.IsFill && Matches(p, color)).SelectMany(p => p.Subpaths.Where(l => !DrawingPath.IsClosed(l)));

        /// <summary>
        /// Bahnen entlang der Grafik. Auf der Linie: jede Linie und jeder Flächenrand. Außen oder innen: die Ränder der Flächen
        /// um <paramref name="offset"/> versetzt; offene Linien bleiben auf der Linie.
        /// </summary>
        private static IReadOnlyList<Polyline> Lines(VectorDrawing drawing, string color, CutSide side, double offset)
        {
            if (side == CutSide.OnLine)
            {
                var strokes = drawing.Paths.Where(p => !p.IsFill && Matches(p, color)).SelectMany(p => p.Subpaths);
                return PolygonOperations.ToClosedPolylines(Fills(drawing, color)).Concat(strokes).ToList();
            }
            return PolygonOperations.ToClosedPolylines(Shift(Areas(drawing, color), side, offset)).Concat(OpenStrokes(drawing, color)).ToList();
        }

        private static IReadOnlyList<Polygon> Shift(IReadOnlyList<Polygon> areas, CutSide side, double offset) => side switch
        {
            CutSide.Outside => PolygonOperations.Offset(areas, offset, round: true),
            CutSide.Inside => PolygonOperations.Offset(areas, -offset, round: true),
            _ => areas,
        };

        private static IReadOnlyList<Polygon> ToPolygons(IEnumerable<Polyline> lines) =>
            lines.Where(l => l.Points.Count >= 3)
                .Select(l => new Polygon(DrawingPath.IsClosed(l) ? l.Points.Take(l.Points.Count - 1).ToList() : l.Points))
                .ToList();
    }
}
