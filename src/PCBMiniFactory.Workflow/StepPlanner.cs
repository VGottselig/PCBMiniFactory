using PCBMiniFactory.Core;
using PCBMiniFactory.Machine;
using PCBMiniFactory.Toolpath;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace PCBMiniFactory.Workflow
{
    /// <summary>Berechnete Werkzeugwege eines Schritts in Maschinenkoordinaten.</summary>
    public sealed class StepOutput
    {
        private readonly Action<IMachine> _job;
        private readonly Func<MachineProfile, MachineProfile> _adjustProfile;

        internal StepOutput(ProcessStep step, IReadOnlyList<Polyline> paths, IReadOnlyList<Drill> holes,
            IReadOnlyList<Polyline> context, double lineWidth, Action<IMachine> job,
            Func<MachineProfile, MachineProfile> adjustProfile = null)
            : this(step.Tool, paths, holes, context, lineWidth, job, adjustProfile)
        {
            Step = step;
        }

        /// <summary>Werkzeugwege ohne Platinenschritt, z. B. für eine SVG-Grafik.</summary>
        internal StepOutput(Tool tool, IReadOnlyList<Polyline> paths, IReadOnlyList<Drill> holes,
            IReadOnlyList<Polyline> context, double lineWidth, Action<IMachine> job,
            Func<MachineProfile, MachineProfile> adjustProfile = null)
        {
            Tool = tool;
            Paths = paths;
            Holes = holes;
            Context = context;
            LineWidth = lineWidth;
            _job = job;
            _adjustProfile = adjustProfile ?? (p => p);
        }

        /// <summary>Null bei Werkzeugwegen ohne Platinenschritt.</summary>
        public ProcessStep Step { get; }

        /// <summary>Bahnen für Laser oder Fräser.</summary>
        public IReadOnlyList<Polyline> Paths { get; }

        /// <summary>Bohrungen in der Reihenfolge, in der sie gebohrt werden.</summary>
        public IReadOnlyList<Drill> Holes { get; }

        /// <summary>Kupfer und Kontur der Seite, die beim Schritt oben liegt, zur Orientierung in der Vorschau.</summary>
        public IReadOnlyList<Polyline> Context { get; }

        /// <summary>Werkzeug, mit dem der Schritt gefahren wird.</summary>
        public Tool Tool { get; internal init; }

        /// <summary>Haltestege beim Ausschneiden, als Stücke der Fräsbahn.</summary>
        public IReadOnlyList<Polyline> Tabs { get; internal init; } = Array.Empty<Polyline>();

        /// <summary>Wirksame Breite einer Bahn in mm: Laserlinie oder Fräser.</summary>
        public double LineWidth { get; }

        public bool IsEmpty => Paths.Count == 0 && Holes.Count == 0;

        public double PathLength => Paths.Sum(p =>
        {
            double length = 0;
            for (int i = 1; i < p.Points.Count; i++)
            {
                double dx = p.Points[i].X - p.Points[i - 1].X, dy = p.Points[i].Y - p.Points[i - 1].Y;
                length += Math.Sqrt(dx * dx + dy * dy);
            }
            return length;
        });

        public string Summary
        {
            get
            {
                var de = CultureInfo.GetCultureInfo("de-DE");
                if (Holes.Count > 0 && Holes.All(h => h.Diameter <= 0))
                    return Holes.Count + (Holes.Count == 1 ? " Loch" : " Löcher");
                if (Holes.Count > 0)
                {
                    var sizes = Holes.GroupBy(h => h.Diameter).OrderBy(g => g.Key)
                        .Select(g => g.Count() + " × " + g.Key.ToString("0.##", de) + " mm");
                    return Holes.Count + (Holes.Count == 1 ? " Loch" : " Löcher") + " (" + string.Join(", ", sizes) + ")";
                }
                if (Paths.Count == 0) return "nichts zu tun";
                return Paths.Count.ToString("N0", de) + (Paths.Count == 1 ? " Bahn" : " Bahnen") + ", " + (PathLength / 1000).ToString("0.0", de) + " m";
            }
        }

        /// <summary>Lage des Nullpunkts für den Dateikopf, wie bei Luban: center oder bottom-left.</summary>
        public string Origin { get; internal set; } = "center";

        public GCodeFile BuildGCode(MachineProfile profile) => GCodeFile.Build(_adjustProfile(profile), _job, Origin);

        /// <summary>Mehrere Schritte als ein Programm, in dieser Reihenfolge, jeder mit seiner Leistung.</summary>
        public static GCodeFile BuildGCode(IReadOnlyList<StepOutput> outputs, MachineProfile profile)
        {
            if (outputs == null || outputs.Count == 0) throw new ArgumentException("Es muss mindestens einen Schritt geben.", nameof(outputs));
            return JobSequence.Build(outputs.Select(o => (o._adjustProfile(profile), o._job)).ToList(), outputs[0].Origin);
        }

        /// <summary>
        /// Fährt den Schritt mit der simulierten Maschine ab, für die Wiedergabe in der Vorschau. Ohne Werkzeugversatz,
        /// damit die Bewegungen genau auf den gezeigten Bahnen liegen.
        /// </summary>
        public IReadOnlyList<SimulatedMove> Simulate(MachineProfile profile)
        {
            var machine = new SimulatedMachine(_adjustProfile(profile) with { LaserOffset = default, SpindleOffset = default });
            _job(machine);
            return machine.Moves;
        }

        /// <summary>Mehrere Schritte nacheinander auf einer simulierten Maschine, passend zu <see cref="BuildGCode(IReadOnlyList{StepOutput}, MachineProfile)"/>.</summary>
        public static IReadOnlyList<SimulatedMove> Simulate(IReadOnlyList<StepOutput> outputs, MachineProfile profile)
        {
            var machine = new SimulatedMachine(profile with { LaserOffset = default, SpindleOffset = default });
            JobSequence.Run(machine, outputs.Select(o => (o._adjustProfile(profile), o._job)).ToList());
            return machine.Moves;
        }
    }

    /// <summary>Berechnet für einen Schritt die Werkzeugwege und den G-Code-Job.</summary>
    public static class StepPlanner
    {
        public static StepOutput Plan(ProcessPlan plan, ProcessStep step, MachineProfile profile, IProgress<double> progress = null)
        {
            if (plan == null) throw new ArgumentNullException(nameof(plan));
            if (profile == null) throw new ArgumentNullException(nameof(profile));
            if (step == null) throw new ArgumentNullException(nameof(step));
            var placement = plan.Placement;
            var board = plan.Board;
            var settings = plan.Settings;
            BoardSide viewSide = step.Side == BoardSide.Bottom ? BoardSide.Bottom : BoardSide.Top;
            var context = Context(board, placement, viewSide);

            switch (step.Kind)
            {
                case StepKind.Copper:
                {
                    var s = settings.Copper;
                    double width = SpotWidth(profile);
                    var copper = board.Layer(LayerKind.Copper, step.Side);
                    IReadOnlyList<Polyline> paths = s.Mode switch
                    {
                        CopperMode.ClearAll => FillArea(PolygonOperations.Difference(BoardArea(board), copper), width, profile.HatchAngle, s.HatchSpacing, s.ContourPasses, progress, s.HatchRest),
                        _ => FillArea(copper, width, profile.HatchAngle, s.HatchSpacing, s.ContourPasses, progress, s.HatchRest),
                    };
                    return Laser(step, placement, paths, context, width, s.Feed, s.Power, settings.Job.MaterialHeight, profile.EngraveConstantPower);
                }
                case StepKind.SolderMask:
                {
                    var s = settings.Mask;
                    var openings = PolygonOperations.Offset(board.Layer(LayerKind.SolderMask, step.Side), s.OpeningGrow);
                    if (s.Mode == MaskMode.ScrapeOpenings)
                        return Scrape(step, placement, openings, context, s, settings.Job.MaterialHeight, profile, progress);
                    double width = SpotWidth(profile);
                    var area = s.Mode == MaskMode.AllButOpenings ? PolygonOperations.Difference(BoardArea(board), openings) : openings;
                    var paths = FillArea(area, width, profile.HatchAngle, s.HatchSpacing, s.ContourPasses, progress);
                    return Laser(step, placement, paths, context, width, s.Feed, s.Power, settings.Job.MaterialHeight, profile.EngraveConstantPower);
                }
                case StepKind.Silk:
                {
                    var s = settings.Silk;
                    double width = SpotWidth(profile);
                    var paths = FillArea(board.Layer(LayerKind.Silk, step.Side), width, profile.HatchAngle, s.HatchSpacing, s.ContourPasses, progress);
                    return Laser(step, placement, paths, context, width, s.Feed, s.Power, settings.Job.MaterialHeight, profile.EngraveConstantPower);
                }
                case StepKind.PasteStencil:
                {
                    var s = settings.Paste;
                    if (s.Passes < 1) throw new ArgumentOutOfRangeException(nameof(s.Passes), "Es muss mindestens einen Durchgang geben.");
                    if (s.Kerf < 0 || s.Shrink < 0) throw new ArgumentOutOfRangeException(nameof(s.Kerf), "Schnittbreite und Verkleinerung dürfen nicht negativ sein.");
                    // Die Schnittbahn liegt um die halbe Schnittbreite innen, damit die Öffnung ihr Maß behält.
                    var openings = PolygonOperations.Offset(board.Layer(LayerKind.Paste, step.Side), -(s.Shrink + s.Kerf / 2));
                    var cuts = placement.Map(PolygonOperations.ToClosedPolylines(openings), step.Side).ToList();
                    if (s.CutPinHoles && placement.Blank != null)
                    {
                        // Stiftlöcher in Maschinenkoordinaten; sie liegen auf der Achse und werden nicht gespiegelt.
                        double r = Math.Max(0.05, plan.Pins.Diameter / 2 - s.Kerf / 2);
                        foreach (double o in plan.Pins.OffsetsUnder(placement.Blank))
                            cuts.Add(Circle(new Point2D(plan.Pins.Center.X, plan.Pins.Center.Y + o), r));
                    }
                    var paths = Enumerable.Repeat(cuts, s.Passes).SelectMany(p => p).ToList();
                    return Laser(step, placement, paths, context, Math.Max(s.Kerf, 0.01), s.Feed, s.Power, s.FoilThickness, profile.CutConstantPower, alreadyMapped: true);
                }
                case StepKind.TableHoles:
                {
                    var pins = plan.Pins;
                    var holes = pins.Pins.Select(p => new Drill(p, pins.Diameter)).ToList();
                    var s = settings.TableHoles;
                    return Drilling(step, holes, Array.Empty<Polyline>(), s.MaterialHeight, s.TravelHeight, s.DrillDepth, s.PlungeFeed, s.TravelFeed);
                }
                case StepKind.BlankHoles:
                {
                    var pins = plan.Pins;
                    var s = settings.BlankHoles;
                    var blank = placement.Blank ?? throw new InvalidOperationException("Kein Rohling gewählt.");
                    var center = new Point2D(pins.Center.X + s.OffsetX, pins.Center.Y + s.OffsetY);
                    var area = placement.BlankAt(center);
                    if (pins.Pins.Any(p => p.X > area.MinX - pins.Diameter && p.X < area.MaxX + pins.Diameter && p.Y > area.MinY - pins.Diameter && p.Y < area.MaxY + pins.Diameter))
                        throw new InvalidOperationException("Der Rohling würde beim Vorbohren auf einem Passstift liegen. Die Lage zum Vorbohren ändern.");
                    var holes = pins.OffsetsUnder(blank).Select(o => new Drill(new Point2D(center.X, center.Y + o), pins.Diameter)).ToList();
                    var outline = PolygonOperations.ToClosedPolylines(new[] { PolygonOperations.Rectangle(area) });
                    return Drilling(step, holes, outline, settings.Job.MaterialHeight, s.TravelHeight, s.DrillDepth, s.PlungeFeed, s.TravelFeed);
                }
                case StepKind.Drill:
                {
                    var holes = SortByNearest(board.Drills.Where(d => ProcessStep.BitFor(d) == step.DrillDiameter).Select(d => d with { Center = placement.Map(d.Center, BoardSide.Top) }).ToList());
                    var s = settings.Drill;
                    return Drilling(step, holes, context, settings.Job.MaterialHeight, s.TravelHeight, s.DrillDepth, s.PlungeFeed, s.TravelFeed);
                }
                case StepKind.Outline:
                {
                    var s = settings.Outline;
                    if (s.ToolDiameter <= 0) throw new ArgumentOutOfRangeException(nameof(s.ToolDiameter), "Der Fräserdurchmesser muss größer als 0 sein.");
                    // Fräser außen an der Kontur, in Aussparungen innen. Kleine Konturen zuerst, damit die Platine bis zuletzt hält.
                    var cut = PolygonOperations.Offset(BoardArea(board), s.ToolDiameter / 2, round: true)
                        .OrderBy(p => Math.Abs(Area(p)))
                        .ToList();
                    var paths = placement.Map(PolygonOperations.ToClosedPolylines(cut), BoardSide.Top);
                    if (s.TabCount < 0) throw new ArgumentOutOfRangeException(nameof(s.TabCount), "Die Anzahl der Haltestege darf nicht negativ sein.");
                    if (s.TabCount > 0 && s.TabWidth <= 0) throw new ArgumentOutOfRangeException(nameof(s.TabWidth), "Die Stegbreite muss größer als 0 sein.");
                    if (s.TabCount > 0 && (s.TabHeight <= 0 || s.TabHeight > settings.Job.MaterialHeight))
                        throw new ArgumentOutOfRangeException(nameof(s.TabHeight), "Die Stegstärke muss zwischen 0 und der Materialstärke liegen.");
                    // Stege nur an Außenkonturen: gleiche Umlaufrichtung wie die größte Kontur. Ausschnitte dürfen herausfallen.
                    double tabLength = s.TabWidth + s.ToolDiameter;
                    double outerSign = cut.Count == 0 ? 1 : Math.Sign(Area(cut[^1]));
                    var tabs = cut.Select((polygon, i) => Math.Sign(Area(polygon)) == outerSign ? TabCenters(paths[i], s.TabCount, tabLength) : Array.Empty<double>())
                        .ToList();
                    var mill = new MillSettings
                    {
                        MaterialHeight = settings.Job.MaterialHeight,
                        TravelHeight = s.TravelHeight,
                        DepthPerPass = s.DepthPerPass,
                        ExtraDepth = s.ExtraDepth,
                        Feed = s.Feed,
                        PlungeFeed = s.PlungeFeed,
                        TravelFeed = s.TravelFeed,
                        TabLength = tabLength,
                        TabHeight = s.TabHeight,
                    };
                    var markers = paths.SelectMany((p, i) => tabs[i].Select(c => Section(p, c - s.TabWidth / 2, c + s.TabWidth / 2))).ToList();
                    return new StepOutput(step, paths, Array.Empty<Drill>(), context, s.ToolDiameter,
                        m => MillJob.Run(m, paths, mill, tabs.Select(t => (IReadOnlyList<double>)t).ToList()))
                    { Tabs = markers };
                }
                default:
                    throw new ArgumentOutOfRangeException(nameof(step));
            }
        }

        /// <summary>Breite einer Laserlinie; sie gehört zum Gerät und gilt für alle Schritte.</summary>
        internal static double SpotWidth(MachineProfile profile) => profile.LaserSpotWidth > 0
            ? profile.LaserSpotWidth
            : throw new InvalidOperationException("Die Breite des Laserpunkts im Maschinenprofil muss größer als 0 sein.");

        /// <summary>Füllt eine Fläche: Konturbahnen, innen wahlweise Schraffur.</summary>
        public static IReadOnlyList<Polyline> FillArea(IReadOnlyList<Polygon> area, double width, double hatchAngle, double hatchSpacingPercent,
            int contourPasses = 1, IProgress<double> progress = null, bool hatchRest = true) =>
            OffsetPolyLinesCalculator.Hatch(area, width, hatchAngle, hatchSpacingPercent / 100.0, contourPasses, progress, hatchRest).Passes;

        private static StepOutput Laser(ProcessStep step, Placement placement, IReadOnlyList<Polyline> paths,
            IReadOnlyList<Polyline> context, double lineWidth, int feed, double power, double materialHeight, bool constantPower, bool alreadyMapped = false)
        {
            if (feed <= 0) throw new ArgumentOutOfRangeException(nameof(feed), "Der Vorschub muss größer als 0 sein.");
            var mapped = alreadyMapped ? paths : placement.Map(paths, step.Side);
            double fraction = Math.Clamp(power, 0, 100) / 100.0;
            return new StepOutput(step, mapped, Array.Empty<Drill>(), context, lineWidth,
                m => LaserJob.Run(m, mapped, feed, materialHeight, constantPower),
                profile => profile with { LaserPower = (int)Math.Round(profile.LaserPower * fraction, MidpointRounding.AwayFromZero) });
        }

        /// <summary>
        /// Lack über den Pads mit einem Gravier- oder Kratzfräser abtragen: jede Öffnung von außen nach innen ausräumen,
        /// ein Durchgang knapp unter der Oberfläche.
        /// </summary>
        private static StepOutput Scrape(ProcessStep step, Placement placement, IReadOnlyList<Polygon> openings, IReadOnlyList<Polyline> context, MaskSettings s, double materialHeight, MachineProfile profile, IProgress<double> progress)
        {
            if (s.ToolDiameter <= 0) throw new ArgumentOutOfRangeException(nameof(s.ToolDiameter), "Der Fräserdurchmesser muss größer als 0 sein.");
            if (s.Depth <= 0 || s.Depth >= materialHeight) throw new ArgumentOutOfRangeException(nameof(s.Depth), "Die Abtragtiefe muss größer als 0 und kleiner als die Materialstärke sein.");
            if (s.MillFeed <= 0) throw new ArgumentOutOfRangeException(nameof(s.MillFeed), "Der Vorschub muss größer als 0 sein.");
            var paths = placement.Map(FillArea(openings, s.ToolDiameter, profile.HatchAngle, s.HatchSpacing, s.ContourPasses, progress), step.Side);
            var mill = new MillSettings
            {
                MaterialHeight = materialHeight,
                TravelHeight = s.TravelHeight,
                // Genau ein Durchgang: Tiefe gleich Zustellung, unterste Höhe ist die Oberfläche minus Abtragtiefe.
                DepthPerPass = s.Depth,
                ExtraDepth = -(materialHeight - s.Depth),
                Feed = s.MillFeed,
                PlungeFeed = s.PlungeFeed,
            };
            return new StepOutput(step, paths, Array.Empty<Drill>(), context, s.ToolDiameter, m => MillJob.Run(m, paths, mill)) { Tool = Tool.Spindle };
        }

        private static StepOutput Drilling(ProcessStep step, IReadOnlyList<Drill> holes, IReadOnlyList<Polyline> context,
            double materialHeight, double travelHeight, double drillDepth, int plungeFeed, int travelFeed)
        {
            var drill = new DrillSettings
            {
                MaterialHeight = materialHeight,
                TravelHeight = travelHeight,
                DrillDepth = drillDepth,
                PlungeFeed = plungeFeed,
                TravelFeed = travelFeed,
            };
            var centers = holes.Select(h => h.Center).ToList();
            return new StepOutput(step, Array.Empty<Polyline>(), holes, context, 0, m => DrillJob.Run(m, centers, drill));
        }

        /// <summary>Kontur der Platine; ohne Konturlage das umschließende Rechteck.</summary>
        private static IReadOnlyList<Polygon> BoardArea(BoardData board) =>
            board.HasOutline ? board.Outline : new[] { PolygonOperations.Rectangle(board.Bounds) };

        private static IReadOnlyList<Polyline> Context(BoardData board, Placement placement, BoardSide side)
        {
            var polygons = board.Layer(LayerKind.Copper, side).Concat(BoardArea(board));
            // Nur die Platine; den Rohling zeichnet die Oberfläche selbst, weil er beim Verschieben der Platine liegen bleibt.
            return placement.Map(PolygonOperations.ToClosedPolylines(polygons), side);
        }

        private static List<Drill> SortByNearest(List<Drill> holes)
        {
            var remaining = new List<Drill>(holes);
            var sorted = new List<Drill>(holes.Count);
            var position = new Point2D(0, 0);
            while (remaining.Count > 0)
            {
                int best = 0;
                double bestDistance = double.MaxValue;
                for (int i = 0; i < remaining.Count; i++)
                {
                    double dx = remaining[i].Center.X - position.X, dy = remaining[i].Center.Y - position.Y;
                    double d = dx * dx + dy * dy;
                    if (d < bestDistance) { bestDistance = d; best = i; }
                }
                position = remaining[best].Center;
                sorted.Add(remaining[best]);
                remaining.RemoveAt(best);
            }
            return sorted;
        }

        private static Polyline Circle(Point2D center, double radius)
        {
            const int segments = 48;
            return new Polyline(Enumerable.Range(0, segments + 1)
                .Select(i => i * 2 * Math.PI / segments)
                .Select(a => new Point2D(center.X + radius * Math.Cos(a), center.Y + radius * Math.Sin(a)))
                .ToList());
        }

        private static double Length(Polyline line)
        {
            double length = 0;
            for (int i = 1; i < line.Points.Count; i++)
                length += Distance(line.Points[i - 1], line.Points[i]);
            return length;
        }

        private static double Distance(Point2D a, Point2D b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

        /// <summary>Gleichmäßig verteilte Stegmitten, um eine halbe Teilung versetzt; keine, wenn die Kontur zu kurz ist.</summary>
        internal static double[] TabCenters(Polyline path, int count, double tabLength)
        {
            double length = Length(path);
            if (count <= 0 || length < count * tabLength * 2) return Array.Empty<double>();
            return Enumerable.Range(0, count).Select(k => (k + 0.5) * length / count).ToArray();
        }

        /// <summary>Teilstück eines Linienzugs zwischen zwei Weglängen.</summary>
        internal static Polyline Section(Polyline path, double from, double to)
        {
            var points = new List<Point2D>();
            double position = 0;
            for (int i = 1; i < path.Points.Count; i++)
            {
                Point2D a = path.Points[i - 1], b = path.Points[i];
                double length = Distance(a, b);
                if (length > 0)
                {
                    double s0 = Math.Max(from, position), s1 = Math.Min(to, position + length);
                    if (s1 > s0)
                    {
                        Point2D At(double s) => new Point2D(a.X + (b.X - a.X) * (s - position) / length, a.Y + (b.Y - a.Y) * (s - position) / length);
                        if (points.Count == 0) points.Add(At(s0));
                        points.Add(At(s1));
                    }
                }
                position += length;
            }
            return new Polyline(points);
        }

        private static double Area(Polygon p)
        {
            double a = 0;
            var v = p.Points;
            for (int i = 0, j = v.Count - 1; i < v.Count; j = i++)
                a += (v[j].X + v[i].X) * (v[j].Y - v[i].Y);
            return a / 2;
        }
    }
}
