using PCBMiniFactory.Core;
using PCBMiniFactory.Machine;
using PCBMiniFactory.Toolpath;
using System;
using System.Collections.Generic;
using System.Linq;

namespace PCBMiniFactory.Workflow
{
    /// <summary>Toolpaths with the settings they were made from.</summary>
    /// <param name="Objects">For the laser: numbers of the objects in the drawing.</param>
    public sealed record SvgSectionOutput(ISvgStepSettings Settings, StepOutput Output, IReadOnlyList<int> Objects = null);

    /// <summary>Calculates the toolpaths of an operation for an SVG drawing, with laser or cutter.</summary>
    public static class SvgPlanner
    {
        public static Tool ToolOf(SvgOperation operation) =>
            operation == SvgOperation.Laser ? Tool.Laser : Tool.Spindle;

        /// <summary>The drawing as it lies on the machine: reference point at the offset, scaled.</summary>
        public static VectorDrawing Place(VectorDrawing drawing, SvgPlacementSettings placement)
        {
            if (drawing == null) throw new ArgumentNullException(nameof(drawing));
            if (placement.Scale <= 0) throw new ArgumentOutOfRangeException(nameof(placement.Scale), "The size must be greater than 0 %.");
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

        /// <summary>All fills and lines for orientation in the preview.</summary>
        public static IReadOnlyList<Polyline> Context(VectorDrawing placed) =>
            placed.Paths.SelectMany(p => p.Subpaths).ToList();

        /// <summary>
        /// Feed rate, power (laser, in %) and plunge feed rate (cutter): for the laser from the selected material, for the
        /// cutter from the preset, otherwise the step's own values.
        /// </summary>
        public static (int Feed, double Power, int Plunge) Speeds(ISvgStepSettings own, SvgSettings settings)
        {
            if (own is ISvgLaserSection laser)
            {
                if (laser.OwnValues || settings.SelectedMaterial is not { } material) return (laser.Feed, laser.Power, 0);
                var (feed, power) = material.For(laser.Work);
                return (feed, power, 0);
            }
            (int Feed, double Power, int Plunge) values = own switch
            {
                SvgEngraveSettings s => (s.Feed, 0, s.PlungeFeed),
                SvgPocketSettings s => (s.Feed, 0, s.PlungeFeed),
                SvgCutSettings s => (s.Feed, 0, s.PlungeFeed),
                _ => throw new ArgumentOutOfRangeException(nameof(own)),
            };
            string name = ((ISvgMillSection)own).Preset;
            if (string.IsNullOrEmpty(name) || name == SvgPreset.Custom) return values;
            var preset = settings.FindPreset(name)
                ?? throw new InvalidOperationException("The preset “" + name + "” no longer exists. Please select another one.");
            return (preset.Feed, 0, preset.PlungeFeed);
        }

        /// <summary>Limits of the height offset in mm. Tight downwards so that the head does not hit the material or a clamp.</summary>
        public const double MinFocusOffset = -5, MaxFocusOffset = 20;

        /// <summary>Passes for the laser: from the selected material, otherwise the step's own.</summary>
        public static int Passes(ISvgLaserSection own, SvgSettings settings) =>
            !own.OwnValues && settings.SelectedMaterial is { } material ? material.PassesFor(own.Work) : own.Passes;

        /// <summary>
        /// The toolpaths of a step in their order: for the laser one per group of objects with the same values, first everything
        /// to engrave, then everything to cut, so that no cut-out part shifts before engraving.
        /// If there is nothing to do, the list is empty.
        /// </summary>
        /// <param name="placed">Drawing in machine coordinates, from <see cref="Place"/>.</param>
        /// <param name="settings">For the material thickness, the material and the presets.</param>
        /// <param name="profile">For the width of the laser spot.</param>
        /// <param name="source">The same drawing before placing; the objects are recognised by it. Without: <paramref name="placed"/>.</param>
        public static IReadOnlyList<SvgSectionOutput> Plan(VectorDrawing placed, SvgStep step, SvgSettings settings, MachineProfile profile, IProgress<double> progress = null, VectorDrawing source = null)
        {
            if (step == null) throw new ArgumentNullException(nameof(step));
            if (step.Operation != SvgOperation.Laser)
                return step.Sections.Select(s => new SvgSectionOutput(s, Plan(placed, s, settings, profile, progress))).Where(s => !s.Output.IsEmpty).ToList();
            var groups = SvgObjects.Groups(step, source ?? placed, settings);
            var outputs = new List<SvgSectionOutput>();
            foreach (var group in groups)
            {
                var output = PlanSection(Part(placed, group), group.Section, settings, profile, progress == null ? null : new PartProgress(progress, outputs.Count, groups.Count));
                output.Origin = OriginOf(settings.Placement, placed.Bounds);
                outputs.Add(new SvgSectionOutput(group.Section, output, group.Indices));
            }
            return outputs.Where(o => !o.Output.IsEmpty).ToList();
        }

        /// <summary>Only the objects of the group. For cutting, areas are included with their edges as lines.</summary>
        private static VectorDrawing Part(VectorDrawing placed, SvgObjectGroup group)
        {
            var part = new VectorDrawing(placed.Name, group.Indices.Select(i => placed.Paths[i]).ToList());
            if (group.Section.Work != SvgLaserWork.Cut || !part.Paths.Any(p => p.IsFill)) return part;
            var edges = PolygonOperations.ToClosedPolylines(Fills(part, SvgSettings.AllColors)).ToList();
            var lines = part.Paths.Where(p => !p.IsFill).ToList();
            if (edges.Count > 0) lines.Insert(0, new DrawingPath(false, part.Paths.First(p => p.IsFill).Color, edges));
            return new VectorDrawing(placed.Name, lines);
        }

        /// <summary>Progress of one of several groups, converted to the whole step.</summary>
        private sealed class PartProgress : IProgress<double>
        {
            private readonly IProgress<double> _whole;
            private readonly int _index, _count;

            public PartProgress(IProgress<double> whole, int index, int count) => (_whole, _index, _count) = (whole, index, count);

            public void Report(double value) => _whole.Report((_index + value) / _count);
        }

        /// <summary>The toolpaths of a single section, regardless of its switch.</summary>
        public static StepOutput Plan(VectorDrawing placed, ISvgStepSettings section, SvgSettings settings, MachineProfile profile, IProgress<double> progress = null)
        {
            var output = PlanSection(placed, section, settings, profile, progress);
            output.Origin = OriginOf(settings.Placement, placed.Bounds);
            return output;
        }

        /// <summary>
        /// Position of the origin for the file header as Luban knows it: "center" if the artwork lies around the origin,
        /// otherwise "bottom-left" (origin at the lower left, everything positive).
        /// </summary>
        public static string OriginOf(SvgPlacementSettings placement, Bounds2D placed)
        {
            if (placement.Origin == SvgOrigin.Center) return "center";
            return placed.IsEmpty || (placed.MinX >= -1e-6 && placed.MinY >= -1e-6) ? "bottom-left" : "center";
        }

        private static StepOutput PlanSection(VectorDrawing placed, ISvgStepSettings section, SvgSettings settings, MachineProfile profile, IProgress<double> progress)
        {
            if (placed == null) throw new ArgumentNullException(nameof(placed));
            if (section == null) throw new ArgumentNullException(nameof(section));
            if (settings == null) throw new ArgumentNullException(nameof(settings));
            if (profile == null) throw new ArgumentNullException(nameof(profile));
            double material = settings.Placement.MaterialHeight;
            var context = Context(placed);
            var speeds = Speeds(section, settings);
            if (speeds.Feed <= 0) throw new ArgumentOutOfRangeException(nameof(speeds), "The feed rate must be greater than 0.");
            if (section is ISvgLaserSection && !(speeds.Power > 0 && speeds.Power <= 100)) throw new ArgumentOutOfRangeException(nameof(speeds), "The power must be between 0 and 100 %.");
            if (section is not ISvgLaserSection && speeds.Plunge <= 0) throw new ArgumentOutOfRangeException(nameof(speeds), "The plunge feed rate must be greater than 0.");
            double offset = (section as ISvgLaserSection)?.FocusOffset ?? 0;
            if (!(offset >= MinFocusOffset && offset <= MaxFocusOffset))
                throw new ArgumentOutOfRangeException(nameof(section), "The height offset must be between " + MinFocusOffset + " and " + MaxFocusOffset + " mm.");
            IReadOnlyList<Polyline> Hatched(IReadOnlyList<Polygon> area, double spacing, int contours, bool rest) =>
                StepPlanner.FillArea(area, StepPlanner.SpotWidth(profile), profile.HatchAngle, spacing, contours, progress, rest);
            StepOutput Engrave(ISvgLaserSection s, IReadOnlyList<Polyline> paths)
            {
                var all = Repeat(paths, Passes(s, settings));
                return Laser(all, context, StepPlanner.SpotWidth(profile), speeds.Feed, speeds.Power, m => LaserJob.Run(m, all, speeds.Feed, material + offset, profile.EngraveConstantPower));
            }
            switch (section)
            {
                case ISvgLaserSection { Work: SvgLaserWork.Cut } s:
                {
                    var paths = s is SvgLaserFillSettings ? PolygonOperations.ToClosedPolylines(Fills(placed, s.Color)).ToList() : Strokes(placed, s.Color).ToList();
                    var passes = InnerFirstPasses(paths, Passes(s, settings), s.FocusThrough ? material : s.Thickness, material)
                        .Select(p => p with { MaterialHeight = Math.Round(p.MaterialHeight + offset, 4) }).ToList();
                    return Laser(passes.SelectMany(p => p.Paths).ToList(), context, StepPlanner.SpotWidth(profile), speeds.Feed, speeds.Power,
                        m => LaserJob.Run(m, passes, speeds.Feed, profile.CutConstantPower));
                }
                case SvgLaserFillSettings s:
                    return Engrave(s, Hatched(Fills(placed, s.Color), s.HatchSpacing, s.ContourPasses, s.HatchRest));
                case SvgLaserLineSettings s:
                    return Engrave(s, s.HatchRest
                        ? Hatched(ClosedStrokes(placed, s.Color), s.HatchSpacing, s.ContourPasses, true).Concat(OpenStrokes(placed, s.Color)).ToList()
                        : Strokes(placed, s.Color).ToList());
                case SvgEngraveSettings s:
                {
                    if (s.Depth <= 0) throw new ArgumentOutOfRangeException(nameof(s.Depth), "The depth must be greater than 0.");
                    if (s.Depth > material) throw new ArgumentOutOfRangeException(nameof(s.Depth), "The depth is greater than the material thickness.");
                    var paths = Lines(placed, s.Color);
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
                    if (s.ToolDiameter <= 0) throw new ArgumentOutOfRangeException(nameof(s.ToolDiameter), "The cutter diameter must be greater than 0.");
                    if (s.Depth <= 0) throw new ArgumentOutOfRangeException(nameof(s.Depth), "The depth must be greater than 0.");
                    if (s.Depth > material) throw new ArgumentOutOfRangeException(nameof(s.Depth), "The depth is greater than the material thickness.");
                    var paths = StepPlanner.FillArea(Fills(placed, s.Color), s.ToolDiameter, profile.HatchAngle, s.Stepover, s.ContourPasses, progress, hatchRest: true);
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
                    throw new ArgumentOutOfRangeException(nameof(section));
            }
        }

        /// <summary>
        /// Passes with their focal plane: the first at the surface, each further one deeper by thickness ÷ passes.
        /// </summary>
        public static IReadOnlyList<LaserPass> FocusPasses(IReadOnlyList<Polyline> paths, int passes, double thickness, double material)
        {
            if (passes < 1) throw new ArgumentOutOfRangeException(nameof(passes), "There must be at least one pass.");
            if (thickness < 0) throw new ArgumentOutOfRangeException(nameof(thickness), "The cutting thickness must not be negative.");
            if (passes > 1 && thickness > material + 1e-9)
                throw new ArgumentOutOfRangeException(nameof(thickness), "The cutting thickness is greater than the material thickness under “Artwork and placement”.");
            double step = passes > 1 ? thickness / passes : 0;
            return Enumerable.Range(0, passes).Select(i => new LaserPass(paths, Math.Round(material - i * step, 4))).ToList();
        }

        /// <summary>
        /// Like <see cref="FocusPasses"/>, but path by path: a path that has been started gets all its passes immediately,
        /// only then comes the next. The order goes from inside to outside: the innermost paths first, the
        /// outermost last. This way the part holds until its cut-outs are done.
        /// An open line counts towards the level in which its start lies.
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

        private static StepOutput Cut(VectorDrawing placed, SvgCutSettings s, (int Feed, double Power, int Plunge) speeds, double material, IReadOnlyList<Polyline> context)
        {
            if (s.ToolDiameter <= 0) throw new ArgumentOutOfRangeException(nameof(s.ToolDiameter), "The cutter diameter must be greater than 0.");
            if (s.TabCount < 0) throw new ArgumentOutOfRangeException(nameof(s.TabCount), "The number of tabs must not be negative.");
            if (s.TabCount > 0 && s.TabWidth <= 0) throw new ArgumentOutOfRangeException(nameof(s.TabWidth), "The tab width must be greater than 0.");
            if (s.TabCount > 0 && (s.TabHeight <= 0 || s.TabHeight > material))
                throw new ArgumentOutOfRangeException(nameof(s.TabHeight), "The tab thickness must be between 0 and the material thickness.");

            // Small contours first so that the part holds until the end.
            var contours = Shift(Areas(placed, s.Color), s.Side, s.ToolDiameter / 2)
                .OrderBy(p => Math.Abs(PolygonOperations.SignedArea(p)))
                .ToList();
            var paths = PolygonOperations.ToClosedPolylines(contours).ToList();
            // Tabs only on outer contours: same winding direction as the largest contour. Cut-outs may fall out.
            double tabLength = s.TabWidth + s.ToolDiameter;
            double outerSign = contours.Count == 0 ? 1 : Math.Sign(PolygonOperations.SignedArea(contours[^1]));
            var tabs = contours
                .Select((polygon, i) => Math.Sign(PolygonOperations.SignedArea(polygon)) == outerSign ? StepPlanner.TabCenters(paths[i], s.TabCount, tabLength) : Array.Empty<double>())
                .Select(t => (IReadOnlyList<double>)t)
                .ToList();
            // Open lines last, without tabs.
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
            if (feed <= 0) throw new ArgumentOutOfRangeException(nameof(feed), "The feed rate must be greater than 0.");
            double fraction = Math.Clamp(power, 0, 100) / 100.0;
            return new StepOutput(Tool.Laser, paths, Array.Empty<Drill>(), context, lineWidth, job,
                profile => profile with { LaserPower = (int)Math.Round(profile.LaserPower * fraction, MidpointRounding.AwayFromZero) });
        }

        private static IReadOnlyList<Polyline> Repeat(IReadOnlyList<Polyline> paths, int passes)
        {
            if (passes < 1) throw new ArgumentOutOfRangeException(nameof(passes), "There must be at least one pass.");
            return passes == 1 ? paths : Enumerable.Repeat(paths, passes).SelectMany(p => p).ToList();
        }

        private static bool Matches(DrawingPath path, string color) =>
            string.IsNullOrEmpty(color) || color == SvgSettings.AllColors || string.Equals(path.Color, color, StringComparison.OrdinalIgnoreCase);

        /// <summary>Filled areas of the colour, each with its fill rule, united.</summary>
        public static IReadOnlyList<Polygon> Fills(VectorDrawing drawing, string color) =>
            PolygonOperations.Union(drawing.Paths
                .Where(p => p.IsFill && Matches(p, color))
                .SelectMany(p => PolygonOperations.Union(ToPolygons(p.Subpaths), p.EvenOdd))
                .ToList());

        /// <summary>Fills and closed lines as areas: what is cut out.</summary>
        public static IReadOnlyList<Polygon> Areas(VectorDrawing drawing, string color)
        {
            // Closed lines of a path as "evenodd": a ring made of two circles is a ring.
            var strokes = drawing.Paths
                .Where(p => !p.IsFill && Matches(p, color))
                .SelectMany(p => PolygonOperations.Union(ToPolygons(p.Subpaths.Where(DrawingPath.IsClosed)), evenOdd: true));
            return PolygonOperations.Union(Fills(drawing, color).Concat(strokes).ToList());
        }

        private static IEnumerable<Polyline> OpenStrokes(VectorDrawing drawing, string color) =>
            drawing.Paths.Where(p => !p.IsFill && Matches(p, color)).SelectMany(p => p.Subpaths.Where(l => !DrawingPath.IsClosed(l)));

        /// <summary>All lines, closed or open, without the edges of filled areas.</summary>
        private static IEnumerable<Polyline> Strokes(VectorDrawing drawing, string color) =>
            drawing.Paths.Where(p => !p.IsFill && Matches(p, color)).SelectMany(p => p.Subpaths);

        /// <summary>The inside of closed lines. If one lies inside another, the inner one stays free, across paths as well.</summary>
        private static IReadOnlyList<Polygon> ClosedStrokes(VectorDrawing drawing, string color) =>
            PolygonOperations.Union(ToPolygons(Strokes(drawing, color).Where(DrawingPath.IsClosed)), evenOdd: true);

        /// <summary>Paths exactly on the drawing: every line and every edge of an area.</summary>
        private static IReadOnlyList<Polyline> Lines(VectorDrawing drawing, string color) =>
            PolygonOperations.ToClosedPolylines(Fills(drawing, color)).Concat(Strokes(drawing, color)).ToList();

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
