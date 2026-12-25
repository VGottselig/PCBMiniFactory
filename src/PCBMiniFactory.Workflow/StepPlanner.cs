using PCBMiniFactory.Core;
using PCBMiniFactory.Machine;
using PCBMiniFactory.Toolpath;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace PCBMiniFactory.Workflow
{
    /// <summary>Calculated toolpaths of a step in machine coordinates.</summary>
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

        /// <summary>Toolpaths without a board step, e.g. for an SVG drawing.</summary>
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

        /// <summary>Null for toolpaths without a board step.</summary>
        public ProcessStep Step { get; }

        /// <summary>Paths for laser or cutter.</summary>
        public IReadOnlyList<Polyline> Paths { get; }

        /// <summary>Holes in the order in which they are drilled.</summary>
        public IReadOnlyList<Drill> Holes { get; }

        /// <summary>Copper and outline of the side facing up in this step, for orientation in the preview.</summary>
        public IReadOnlyList<Polyline> Context { get; }

        /// <summary>Tool the step is run with.</summary>
        public Tool Tool { get; internal init; }

        /// <summary>Tabs when cutting out, as pieces of the milling path.</summary>
        public IReadOnlyList<Polyline> Tabs { get; internal init; } = Array.Empty<Polyline>();

        /// <summary>Effective width of a path in mm: laser line or cutter.</summary>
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
                var inv = CultureInfo.InvariantCulture;
                if (Holes.Count > 0 && Holes.All(h => h.Diameter <= 0))
                    return Holes.Count + (Holes.Count == 1 ? " hole" : " holes");
                if (Holes.Count > 0)
                {
                    var sizes = Holes.GroupBy(h => h.Diameter).OrderBy(g => g.Key)
                        .Select(g => g.Count() + " × " + g.Key.ToString("0.##", inv) + " mm");
                    return Holes.Count + (Holes.Count == 1 ? " hole" : " holes") + " (" + string.Join(", ", sizes) + ")";
                }
                if (Paths.Count == 0) return "nothing to do";
                return Paths.Count.ToString("N0", inv) + (Paths.Count == 1 ? " path" : " paths") + ", " + (PathLength / 1000).ToString("0.0", inv) + " m";
            }
        }

        /// <summary>Position of the origin for the file header, as in Luban: center or bottom-left.</summary>
        public string Origin { get; internal set; } = "center";

        public GCodeFile BuildGCode(MachineProfile profile) => GCodeFile.Build(_adjustProfile(profile), _job, Origin);

        /// <summary>Several steps as one program, in this order, each with its own power.</summary>
        public static GCodeFile BuildGCode(IReadOnlyList<StepOutput> outputs, MachineProfile profile)
        {
            if (outputs == null || outputs.Count == 0) throw new ArgumentException("There must be at least one step.", nameof(outputs));
            return JobSequence.Build(outputs.Select(o => (o._adjustProfile(profile), o._job)).ToList(), outputs[0].Origin);
        }

        /// <summary>
        /// Runs the step on the simulated machine, for playback in the preview. Without tool offset,
        /// so that the moves lie exactly on the paths shown.
        /// </summary>
        public IReadOnlyList<SimulatedMove> Simulate(MachineProfile profile)
        {
            var machine = new SimulatedMachine(_adjustProfile(profile) with { LaserOffset = default, SpindleOffset = default });
            _job(machine);
            return machine.Moves;
        }

        /// <summary>Several steps in a row on a simulated machine, matching <see cref="BuildGCode(IReadOnlyList{StepOutput}, MachineProfile)"/>.</summary>
        public static IReadOnlyList<SimulatedMove> Simulate(IReadOnlyList<StepOutput> outputs, MachineProfile profile)
        {
            var machine = new SimulatedMachine(profile with { LaserOffset = default, SpindleOffset = default });
            JobSequence.Run(machine, outputs.Select(o => (o._adjustProfile(profile), o._job)).ToList());
            return machine.Moves;
        }
    }

    /// <summary>Calculates the toolpaths and the G-code job for a step.</summary>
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
                    if (s.Passes < 1) throw new ArgumentOutOfRangeException(nameof(s.Passes), "There must be at least one pass.");
                    if (s.Kerf < 0 || s.Shrink < 0) throw new ArgumentOutOfRangeException(nameof(s.Kerf), "Kerf width and shrinkage must not be negative.");
                    // The cutting path lies half the kerf width inside so that the opening keeps its size.
                    var openings = PolygonOperations.Offset(board.Layer(LayerKind.Paste, step.Side), -(s.Shrink + s.Kerf / 2));
                    var cuts = placement.Map(PolygonOperations.ToClosedPolylines(openings), step.Side).ToList();
                    if (s.CutPinHoles && placement.Blank != null)
                    {
                        // Pin holes in machine coordinates; they lie on the axis and are not mirrored.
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
                    var blank = placement.Blank ?? throw new InvalidOperationException("No blank selected.");
                    var center = new Point2D(pins.Center.X + s.OffsetX, pins.Center.Y + s.OffsetY);
                    var area = placement.BlankAt(center);
                    if (pins.Pins.Any(p => p.X > area.MinX - pins.Diameter && p.X < area.MaxX + pins.Diameter && p.Y > area.MinY - pins.Diameter && p.Y < area.MaxY + pins.Diameter))
                        throw new InvalidOperationException("The blank would lie on an alignment pin during pre-drilling. Change the position for pre-drilling.");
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
                    if (s.ToolDiameter <= 0) throw new ArgumentOutOfRangeException(nameof(s.ToolDiameter), "The cutter diameter must be greater than 0.");
                    // Cutter outside the outline, inside cut-outs. Small contours first so that the board holds until the end.
                    var cut = PolygonOperations.Offset(BoardArea(board), s.ToolDiameter / 2, round: true)
                        .OrderBy(p => Math.Abs(Area(p)))
                        .ToList();
                    var paths = placement.Map(PolygonOperations.ToClosedPolylines(cut), BoardSide.Top);
                    if (s.TabCount < 0) throw new ArgumentOutOfRangeException(nameof(s.TabCount), "The number of tabs must not be negative.");
                    if (s.TabCount > 0 && s.TabWidth <= 0) throw new ArgumentOutOfRangeException(nameof(s.TabWidth), "The tab width must be greater than 0.");
                    if (s.TabCount > 0 && (s.TabHeight <= 0 || s.TabHeight > settings.Job.MaterialHeight))
                        throw new ArgumentOutOfRangeException(nameof(s.TabHeight), "The tab thickness must be between 0 and the material thickness.");
                    // Tabs only on outer contours: same winding direction as the largest contour. Cut-outs may fall out.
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

        /// <summary>Width of a laser line; it belongs to the device and applies to all steps.</summary>
        internal static double SpotWidth(MachineProfile profile) => profile.LaserSpotWidth > 0
            ? profile.LaserSpotWidth
            : throw new InvalidOperationException("The width of the laser spot in the machine profile must be greater than 0.");

        /// <summary>Fills an area: contour paths, optionally hatch inside.</summary>
        public static IReadOnlyList<Polyline> FillArea(IReadOnlyList<Polygon> area, double width, double hatchAngle, double hatchSpacingPercent,
            int contourPasses = 1, IProgress<double> progress = null, bool hatchRest = true) =>
            OffsetPolyLinesCalculator.Hatch(area, width, hatchAngle, hatchSpacingPercent / 100.0, contourPasses, progress, hatchRest).Passes;

        private static StepOutput Laser(ProcessStep step, Placement placement, IReadOnlyList<Polyline> paths,
            IReadOnlyList<Polyline> context, double lineWidth, int feed, double power, double materialHeight, bool constantPower, bool alreadyMapped = false)
        {
            if (feed <= 0) throw new ArgumentOutOfRangeException(nameof(feed), "The feed rate must be greater than 0.");
            var mapped = alreadyMapped ? paths : placement.Map(paths, step.Side);
            double fraction = Math.Clamp(power, 0, 100) / 100.0;
            return new StepOutput(step, mapped, Array.Empty<Drill>(), context, lineWidth,
                m => LaserJob.Run(m, mapped, feed, materialHeight, constantPower),
                profile => profile with { LaserPower = (int)Math.Round(profile.LaserPower * fraction, MidpointRounding.AwayFromZero) });
        }

        /// <summary>
        /// Remove the lacquer over the pads with an engraving or scraping bit: clear each opening from outside to inside,
        /// one pass just below the surface.
        /// </summary>
        private static StepOutput Scrape(ProcessStep step, Placement placement, IReadOnlyList<Polygon> openings, IReadOnlyList<Polyline> context, MaskSettings s, double materialHeight, MachineProfile profile, IProgress<double> progress)
        {
            if (s.ToolDiameter <= 0) throw new ArgumentOutOfRangeException(nameof(s.ToolDiameter), "The cutter diameter must be greater than 0.");
            if (s.Depth <= 0 || s.Depth >= materialHeight) throw new ArgumentOutOfRangeException(nameof(s.Depth), "The removal depth must be greater than 0 and smaller than the material thickness.");
            if (s.MillFeed <= 0) throw new ArgumentOutOfRangeException(nameof(s.MillFeed), "The feed rate must be greater than 0.");
            var paths = placement.Map(FillArea(openings, s.ToolDiameter, profile.HatchAngle, s.HatchSpacing, s.ContourPasses, progress), step.Side);
            var mill = new MillSettings
            {
                MaterialHeight = materialHeight,
                TravelHeight = s.TravelHeight,
                // Exactly one pass: depth equals depth per pass, the lowest height is the surface minus the removal depth.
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

        /// <summary>Outline of the board; without an outline layer the bounding rectangle.</summary>
        private static IReadOnlyList<Polygon> BoardArea(BoardData board) =>
            board.HasOutline ? board.Outline : new[] { PolygonOperations.Rectangle(board.Bounds) };

        private static IReadOnlyList<Polyline> Context(BoardData board, Placement placement, BoardSide side)
        {
            var polygons = board.Layer(LayerKind.Copper, side).Concat(BoardArea(board));
            // Only the board; the user interface draws the blank itself because it stays put when the board is moved.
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

        /// <summary>Evenly spaced tab centres, shifted by half a spacing; none if the contour is too short.</summary>
        internal static double[] TabCenters(Polyline path, int count, double tabLength)
        {
            double length = Length(path);
            if (count <= 0 || length < count * tabLength * 2) return Array.Empty<double>();
            return Enumerable.Range(0, count).Select(k => (k + 0.5) * length / count).ToArray();
        }

        /// <summary>Part of a polyline between two distances along it.</summary>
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
