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
        {
            Step = step;
            Paths = paths;
            Holes = holes;
            Context = context;
            LineWidth = lineWidth;
            _job = job;
            _adjustProfile = adjustProfile ?? (p => p);
        }

        public ProcessStep Step { get; }

        /// <summary>Bahnen für Laser oder Fräser.</summary>
        public IReadOnlyList<Polyline> Paths { get; }

        /// <summary>Bohrungen in der Reihenfolge, in der sie gebohrt werden.</summary>
        public IReadOnlyList<Drill> Holes { get; }

        /// <summary>Kupfer und Kontur der Seite, die beim Schritt oben liegt, zur Orientierung in der Vorschau.</summary>
        public IReadOnlyList<Polyline> Context { get; }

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

        public GCodeFile BuildGCode(MachineProfile profile) => GCodeFile.Build(_adjustProfile(profile), _job);
    }

    /// <summary>Berechnet für einen Schritt die Werkzeugwege und den G-Code-Job.</summary>
    public static class StepPlanner
    {
        public static StepOutput Plan(ProcessPlan plan, ProcessStep step)
        {
            if (plan == null) throw new ArgumentNullException(nameof(plan));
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
                    var copper = board.Layer(LayerKind.Copper, step.Side);
                    IReadOnlyList<Polyline> paths = s.Mode switch
                    {
                        CopperMode.Isolation => OffsetPolyLinesCalculator.Negative(copper, (float)s.LineWidth, ShellCount(s.IsolationWidth, s.LineWidth)).Passes,
                        CopperMode.ClearAll => OffsetPolyLinesCalculator.Fill(PolygonOperations.Difference(BoardArea(board), copper), s.LineWidth).Passes,
                        _ => OffsetPolyLinesCalculator.Fill(copper, s.LineWidth).Passes,
                    };
                    return Laser(step, placement, paths, context, s.LineWidth, s.Feed, s.Power);
                }
                case StepKind.SolderMask:
                {
                    var s = settings.Mask;
                    var openings = PolygonOperations.Offset(board.Layer(LayerKind.SolderMask, step.Side), s.OpeningGrow);
                    var area = s.Mode == MaskMode.AllButOpenings ? PolygonOperations.Difference(BoardArea(board), openings) : openings;
                    var paths = OffsetPolyLinesCalculator.Fill(area, s.LineWidth).Passes;
                    return Laser(step, placement, paths, context, s.LineWidth, s.Feed, s.Power);
                }
                case StepKind.Silk:
                {
                    var s = settings.Silk;
                    var paths = OffsetPolyLinesCalculator.Fill(board.Layer(LayerKind.Silk, step.Side), s.LineWidth).Passes;
                    return Laser(step, placement, paths, context, s.LineWidth, s.Feed, s.Power);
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
                    return Drilling(step, holes, outline, s.MaterialHeight, s.TravelHeight, s.DrillDepth, s.PlungeFeed, s.TravelFeed);
                }
                case StepKind.Drill:
                {
                    var holes = SortByNearest(board.Drills.Select(d => d with { Center = placement.Map(d.Center, BoardSide.Top) }).ToList());
                    var s = settings.Drill;
                    return Drilling(step, holes, context, s.MaterialHeight, s.TravelHeight, s.DrillDepth, s.PlungeFeed, s.TravelFeed);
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
                    if (s.TabCount > 0 && (s.TabHeight <= 0 || s.TabHeight > s.MaterialHeight))
                        throw new ArgumentOutOfRangeException(nameof(s.TabHeight), "Die Stegstärke muss zwischen 0 und der Materialstärke liegen.");
                    // Stege nur an Außenkonturen: gleiche Umlaufrichtung wie die größte Kontur. Ausschnitte dürfen herausfallen.
                    double tabLength = s.TabWidth + s.ToolDiameter;
                    double outerSign = cut.Count == 0 ? 1 : Math.Sign(Area(cut[^1]));
                    var tabs = cut.Select((polygon, i) => Math.Sign(Area(polygon)) == outerSign ? TabCenters(paths[i], s.TabCount, tabLength) : Array.Empty<double>())
                        .ToList();
                    var mill = new MillSettings
                    {
                        MaterialHeight = s.MaterialHeight,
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

        /// <summary>Anzahl der Isolationsbahnen, damit die Isolationsbreite erreicht wird.</summary>
        public static int ShellCount(double isolationWidth, double lineWidth)
        {
            if (lineWidth <= 0) throw new ArgumentOutOfRangeException(nameof(lineWidth), "Die Linienbreite muss größer als 0 sein.");
            return Math.Max(1, (int)Math.Ceiling(isolationWidth / lineWidth - 1e-6));
        }

        private static StepOutput Laser(ProcessStep step, Placement placement, IReadOnlyList<Polyline> paths,
            IReadOnlyList<Polyline> context, double lineWidth, int feed, double power)
        {
            if (feed <= 0) throw new ArgumentOutOfRangeException(nameof(feed), "Der Vorschub muss größer als 0 sein.");
            var mapped = placement.Map(paths, step.Side);
            double fraction = Math.Clamp(power, 0, 100) / 100.0;
            return new StepOutput(step, mapped, Array.Empty<Drill>(), context, lineWidth,
                m => LaserJob.Run(m, mapped, feed),
                profile => profile with { LaserPower = (int)Math.Round(profile.LaserPower * fraction, MidpointRounding.AwayFromZero) });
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
            var lines = placement.Map(PolygonOperations.ToClosedPolylines(polygons), side).ToList();
            // Der Rohling liegt symmetrisch auf den Stiften und wird deshalb nicht gespiegelt.
            if (!placement.BlankBounds.IsEmpty)
                lines.AddRange(PolygonOperations.ToClosedPolylines(new[] { PolygonOperations.Rectangle(placement.BlankBounds) }));
            return lines;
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

        private static double Length(Polyline line)
        {
            double length = 0;
            for (int i = 1; i < line.Points.Count; i++)
                length += Distance(line.Points[i - 1], line.Points[i]);
            return length;
        }

        private static double Distance(Point2D a, Point2D b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

        /// <summary>Gleichmäßig verteilte Stegmitten, um eine halbe Teilung versetzt; keine, wenn die Kontur zu kurz ist.</summary>
        private static double[] TabCenters(Polyline path, int count, double tabLength)
        {
            double length = Length(path);
            if (count <= 0 || length < count * tabLength * 2) return Array.Empty<double>();
            return Enumerable.Range(0, count).Select(k => (k + 0.5) * length / count).ToArray();
        }

        /// <summary>Teilstück eines Linienzugs zwischen zwei Weglängen.</summary>
        private static Polyline Section(Polyline path, double from, double to)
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
