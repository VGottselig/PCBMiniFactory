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

        /// <summary>Werkzeug eines Schritts.</summary>
        public static Tool ToolOf(SvgStep step) => ToolOf(step.Operation);

        /// <summary>
        /// Vorschub, Leistung (Laser, in %) und Eintauchvorschub (Fräser): aus der Vorlage des Schritts, oder die eigenen Werte.
        /// </summary>
        public static (int Feed, double Power, int Plunge) Speeds(SvgStep step, SvgSettings settings)
        {
            var own = step.Settings;
            (int Feed, double Power, int Plunge) values = own switch
            {
                SvgLaserFillSettings s => (s.Feed, s.Power, 0),
                SvgLaserLineSettings s => (s.Feed, s.Power, 0),
                SvgEngraveSettings s => (s.Feed, 0, s.PlungeFeed),
                SvgPocketSettings s => (s.Feed, 0, s.PlungeFeed),
                SvgCutSettings s => (s.Feed, 0, s.PlungeFeed),
                _ => throw new ArgumentOutOfRangeException(nameof(step)),
            };
            if (string.IsNullOrEmpty(own.Preset) || own.Preset == SvgPreset.Custom) return values;
            var preset = settings.FindPreset(own.Preset, step.Tool)
                ?? throw new InvalidOperationException("Die Vorlage „" + own.Preset + "“ gibt es nicht mehr. Bitte eine andere wählen.");
            return step.Tool == SvgPresetTool.Laser ? (preset.Feed, preset.Power, 0) : (preset.Feed, 0, preset.PlungeFeed);
        }

        /// <param name="placed">Grafik in Maschinenkoordinaten, aus <see cref="Place"/>.</param>
        /// <param name="settings">Für die Materialstärke und die Vorlagen.</param>
        public static StepOutput Plan(VectorDrawing placed, SvgStep step, SvgSettings settings, IProgress<double> progress = null)
        {
            var output = PlanStep(placed, step, settings, progress);
            output.Origin = OriginOf(settings.Placement, placed.Bounds);
            return output;
        }

        /// <summary>
        /// Lage des Nullpunkts für den Dateikopf, wie Luban sie kennt: „center“, wenn das Motiv um den Nullpunkt liegt,
        /// sonst „bottom-left“ (Nullpunkt links unten, alles im Positiven).
        /// </summary>
        public static string OriginOf(SvgPlacementSettings placement, Bounds2D placed)
        {
            if (placement.Origin == SvgOrigin.Center) return "center";
            return placed.IsEmpty || (placed.MinX >= -1e-6 && placed.MinY >= -1e-6) ? "bottom-left" : "center";
        }

        private static StepOutput PlanStep(VectorDrawing placed, SvgStep step, SvgSettings settings, IProgress<double> progress)
        {
            if (placed == null) throw new ArgumentNullException(nameof(placed));
            if (step == null) throw new ArgumentNullException(nameof(step));
            if (settings == null) throw new ArgumentNullException(nameof(settings));
            double material = settings.Placement.MaterialHeight;
            var context = Context(placed);
            var speeds = Speeds(step, settings);
            if (speeds.Feed <= 0) throw new ArgumentOutOfRangeException(nameof(speeds), "Der Vorschub muss größer als 0 sein.");
            if (step.Tool == SvgPresetTool.Mill && speeds.Plunge <= 0) throw new ArgumentOutOfRangeException(nameof(speeds), "Der Eintauchvorschub muss größer als 0 sein.");
            switch (step.Settings)
            {
                case SvgLaserFillSettings s:
                {
                    if (s.LineWidth <= 0) throw new ArgumentOutOfRangeException(nameof(s.LineWidth), "Die Linienbreite muss größer als 0 sein.");
                    var paths = StepPlanner.FillArea(Fills(placed, s.Color), s.LineWidth, s.HatchAngle, s.HatchSpacing, s.ContourPasses, progress, s.HatchRest);
                    var all = Repeat(paths, s.Passes);
                    return Laser(all, context, s.LineWidth, speeds.Feed, speeds.Power, m => LaserJob.Run(m, all, speeds.Feed, material, s.ConstantPower));
                }
                case SvgLaserLineSettings s:
                {
                    if (s.Side != CutSide.OnLine && s.Kerf <= 0) throw new ArgumentOutOfRangeException(nameof(s.Kerf), "Die Schnittbreite muss größer als 0 sein.");
                    var paths = Lines(placed, s.Color, s.Side, s.Kerf / 2);
                    var passes = InnerFirstPasses(paths, s.Passes, s.Thickness, material);
                    return Laser(passes.SelectMany(p => p.Paths).ToList(), context, s.Side == CutSide.OnLine ? 0.1 : s.Kerf, speeds.Feed, speeds.Power,
                        m => LaserJob.Run(m, passes, speeds.Feed, s.ConstantPower));
                }
                case SvgEngraveSettings s:
                {
                    if (s.Depth <= 0) throw new ArgumentOutOfRangeException(nameof(s.Depth), "Die Tiefe muss größer als 0 sein.");
                    if (s.Depth > material) throw new ArgumentOutOfRangeException(nameof(s.Depth), "Die Tiefe ist größer als die Materialstärke.");
                    var paths = Lines(placed, s.Color, CutSide.OnLine, 0);
                    var mill = new MillSettings
                    {
                        MaterialHeight = material,
                        TravelHeight = s.TravelHeight,
                        DepthPerPass = s.DepthPerPass,
                        ExtraDepth = -(material - s.Depth),
                        Feed = speeds.Feed,
                        PlungeFeed = speeds.Plunge,
                    };
                    return new StepOutput(Tool.Spindle, paths, Array.Empty<Drill>(), context, s.ToolDiameter, m => MillJob.Run(m, paths, mill));
                }
                case SvgPocketSettings s:
                {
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
                        Feed = speeds.Feed,
                        PlungeFeed = speeds.Plunge,
                        LayerByLayer = true,
                    };
                    return new StepOutput(Tool.Spindle, paths, Array.Empty<Drill>(), context, s.ToolDiameter, m => MillJob.Run(m, paths, mill));
                }
                case SvgCutSettings s:
                    return Cut(placed, s, speeds, material, context);
                default:
                    throw new ArgumentOutOfRangeException(nameof(step));
            }
        }

        /// <summary>
        /// Durchgänge mit ihrer Fokusebene: der erste auf der Oberfläche, jeder weitere um Dicke ÷ Durchgänge tiefer.
        /// </summary>
        public static IReadOnlyList<LaserPass> FocusPasses(IReadOnlyList<Polyline> paths, int passes, double thickness, double material)
        {
            if (passes < 1) throw new ArgumentOutOfRangeException(nameof(passes), "Es muss mindestens einen Durchgang geben.");
            if (thickness < 0) throw new ArgumentOutOfRangeException(nameof(thickness), "Die Materialdicke darf nicht negativ sein.");
            if (passes > 1 && thickness > material + 1e-9)
                throw new ArgumentOutOfRangeException(nameof(thickness), "Die Materialdicke ist größer als die Materialstärke unter „Motiv und Lage“.");
            double step = passes > 1 ? thickness / passes : 0;
            return Enumerable.Range(0, passes).Select(i => new LaserPass(paths, Math.Round(material - i * step, 4))).ToList();
        }

        /// <summary>
        /// Wie <see cref="FocusPasses"/>, aber Bahn für Bahn: Eine angefangene Bahn bekommt sofort alle ihre Durchgänge,
        /// erst dann kommt die nächste. Die Reihenfolge geht von innen nach außen: die innersten Bahnen zuerst, die
        /// äußersten zuletzt. So hält das Teil, bis seine Ausschnitte fertig sind.
        /// Eine offene Linie zählt zu der Ebene, in der ihr Anfang liegt.
        /// </summary>
        public static IReadOnlyList<LaserPass> InnerFirstPasses(IReadOnlyList<Polyline> paths, int passes, double thickness, double material)
        {
            var closed = paths.Where(p => p.Points.Count >= 3 && DrawingPath.IsClosed(p)).ToList();
            var areas = closed.Select(p => Math.Abs(Area(p.Points))).ToList();
            int Depth(Polyline path)
            {
                double area = closed.Contains(path) ? Math.Abs(Area(path.Points)) : 0;
                var probe = path.Points[0];
                return closed.Where((c, i) => !ReferenceEquals(c, path) && areas[i] > area && Inside(probe, c.Points)).Count();
            }
            var ordered = paths.Where(p => p.Points.Count >= 2)
                .Select((p, i) => (Path: p, Depth: Depth(p), Index: i))
                .OrderByDescending(x => x.Depth).ThenBy(x => x.Index)
                .Select(x => x.Path)
                .ToList();
            if (ordered.Count == 0) return FocusPasses(paths, passes, thickness, material);
            return ordered.SelectMany(p => FocusPasses(new[] { p }, passes, thickness, material)).ToList();
        }

        private static double Area(IReadOnlyList<Point2D> points)
        {
            double sum = 0;
            for (int i = 0, j = points.Count - 1; i < points.Count; j = i++)
                sum += points[j].X * points[i].Y - points[i].X * points[j].Y;
            return sum / 2;
        }

        private static bool Inside(Point2D p, IReadOnlyList<Point2D> polygon)
        {
            bool inside = false;
            for (int i = 0, j = polygon.Count - 1; i < polygon.Count; j = i++)
            {
                Point2D a = polygon[i], b = polygon[j];
                if ((a.Y > p.Y) != (b.Y > p.Y) && p.X < (b.X - a.X) * (p.Y - a.Y) / (b.Y - a.Y) + a.X)
                    inside = !inside;
            }
            return inside;
        }

        /// <summary>
        /// Teilt die Schritte auf Programme auf: aufeinanderfolgende Schritte mit demselben Werkzeug kommen in eine Datei.
        /// Bei einem Werkzeugwechsel beginnt eine neue, außer das Profil hat einen Befehl für den Wechsel im Programm.
        /// </summary>
        /// <returns>Je Programm die Indizes der Schritte.</returns>
        public static IReadOnlyList<IReadOnlyList<int>> Programs(IReadOnlyList<Tool> tools, MachineProfile profile)
        {
            var programs = new List<List<int>>();
            bool canChange = !string.IsNullOrWhiteSpace(profile.ToolChangeCommand);
            for (int i = 0; i < tools.Count; i++)
            {
                if (programs.Count == 0 || (!canChange && tools[programs[^1][^1]] != tools[i]))
                    programs.Add(new List<int>());
                programs[^1].Add(i);
            }
            return programs;
        }

        private static StepOutput Cut(VectorDrawing placed, SvgCutSettings s, (int Feed, double Power, int Plunge) speeds, double material, IReadOnlyList<Polyline> context)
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
                Feed = speeds.Feed,
                PlungeFeed = speeds.Plunge,
                TabLength = tabLength,
                TabHeight = s.TabHeight,
            };
            var markers = paths.Take(tabs.Count)
                .SelectMany((p, i) => tabs[i].Select(c => StepPlanner.Section(p, c - s.TabWidth / 2, c + s.TabWidth / 2)))
                .ToList();
            return new StepOutput(Tool.Spindle, paths, Array.Empty<Drill>(), context, s.ToolDiameter, m => MillJob.Run(m, paths, mill, tabs))
            { Tabs = markers };
        }

        internal static StepOutput Laser(IReadOnlyList<Polyline> paths, IReadOnlyList<Polyline> context, double lineWidth, int feed, double power, Action<IMachine> job)
        {
            if (feed <= 0) throw new ArgumentOutOfRangeException(nameof(feed), "Der Vorschub muss größer als 0 sein.");
            double fraction = Math.Clamp(power, 0, 100) / 100.0;
            return new StepOutput(Tool.Laser, paths, Array.Empty<Drill>(), context, lineWidth, job,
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
