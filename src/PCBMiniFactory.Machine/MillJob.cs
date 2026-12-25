using PCBMiniFactory.Core;
using System;
using System.Collections.Generic;
using System.Linq;

namespace PCBMiniFactory.Machine
{
    public sealed record MillSettings
    {
        /// <summary>Z height of the bed.</summary>
        public double ZeroZ { get; init; }

        public double MaterialHeight { get; init; } = 1.6;

        /// <summary>Clearance above the material for travel moves.</summary>
        public double TravelHeight { get; init; } = 2.0;

        /// <summary>Depth per pass.</summary>
        public double DepthPerPass { get; init; } = 0.4;

        /// <summary>How deep below the underside of the material to mill.</summary>
        public double ExtraDepth { get; init; } = 0.2;

        public int Feed { get; init; } = 120;

        public int PlungeFeed { get; init; } = 50;

        public int TravelFeed { get; init; } = 900;

        /// <summary>Length of a tab along the milling path, including the cutter diameter.</summary>
        public double TabLength { get; init; }

        /// <summary>Material thickness left standing under a tab.</summary>
        public double TabHeight { get; init; } = 0.5;

        /// <summary>
        /// Layer by layer: first all polylines at the first depth, then all at the next. For pockets whose paths lie
        /// side by side; otherwise each polyline is milled to its final depth before the next one follows.
        /// </summary>
        public bool LayerByLayer { get; init; }
    }

    /// <summary>
    /// Mills polylines in several passes down to below the material. At tabs, the cutter rises to the tab height in the
    /// deep passes so that the board stays attached in the blank and can be broken out.
    /// </summary>
    public static class MillJob
    {
        /// <param name="tabs">For each polyline the centres of the tabs as distance from the start in mm; null or empty: no tabs.</param>
        public static void Run(IMachine machine, IEnumerable<Polyline> paths, MillSettings settings, IReadOnlyList<IReadOnlyList<double>> tabs = null)
        {
            if (settings.DepthPerPass <= 0) throw new ArgumentOutOfRangeException(nameof(settings), "The depth per pass must be greater than 0.");
            IMotion motion = machine.Motion;
            double top = settings.ZeroZ + settings.MaterialHeight;
            double travelZ = top + settings.TravelHeight;
            double bottom = settings.ZeroZ - settings.ExtraDepth;
            double tabTop = settings.ZeroZ + settings.TabHeight;

            motion.Initialize();
            motion.SetFeed(settings.TravelFeed);
            motion.Dwell(0);
            machine.SelectTool(Tool.Spindle);
            motion.HomeXY();
            motion.MoveZ(travelZ + 3.0);
            machine.Spindle.Start();
            var list = paths.ToList();
            if (settings.LayerByLayer)
            {
                RunLayers(motion, list, settings, top, travelZ, bottom);
                machine.Spindle.Stop();
                return;
            }
            for (int index = 0; index < list.Count; index++)
            {
                var path = list[index];
                if (path.Points.Count < 2) continue;
                var intervals = settings.TabLength > 0 && tabs != null && index < tabs.Count && tabs[index] != null
                    ? tabs[index].Select(c => (Start: c - settings.TabLength / 2, End: c + settings.TabLength / 2)).ToList()
                    : new List<(double Start, double End)>();

                motion.SetFeed(settings.TravelFeed);
                motion.MoveZ(travelZ);
                motion.RapidTo(path.Points[0]);
                for (double z = top - settings.DepthPerPass; ; z -= settings.DepthPerPass)
                {
                    double depth = Math.Max(z, bottom);
                    motion.SetFeed(settings.PlungeFeed);
                    motion.MoveZ(depth);
                    motion.SetFeed(settings.Feed);
                    if (intervals.Count > 0 && depth < tabTop - 1e-9)
                        CutWithTabs(motion, path, intervals, depth, tabTop, settings);
                    else
                        foreach (var p in path.Points.Skip(1))
                            motion.MoveTo(p);
                    if (depth <= bottom) break;
                    // Open polylines return to the start, closed ones are already there.
                    if (path.Points[^1] != path.Points[0])
                    {
                        motion.SetFeed(settings.TravelFeed);
                        motion.MoveZ(travelZ);
                        motion.RapidTo(path.Points[0]);
                    }
                }
            }
            motion.SetFeed(settings.TravelFeed);
            motion.MoveZ(travelZ);
            machine.Spindle.Stop();
        }

        private static void RunLayers(IMotion motion, List<Polyline> paths, MillSettings settings, double top, double travelZ, double bottom)
        {
            for (double z = top - settings.DepthPerPass; ; z -= settings.DepthPerPass)
            {
                double depth = Math.Max(z, bottom);
                foreach (var path in paths)
                {
                    if (path.Points.Count < 2) continue;
                    motion.SetFeed(settings.TravelFeed);
                    motion.MoveZ(travelZ);
                    motion.RapidTo(path.Points[0]);
                    motion.SetFeed(settings.PlungeFeed);
                    motion.MoveZ(depth);
                    motion.SetFeed(settings.Feed);
                    foreach (var p in path.Points.Skip(1))
                        motion.MoveTo(p);
                }
                if (depth <= bottom) break;
            }
            motion.SetFeed(settings.TravelFeed);
            motion.MoveZ(travelZ);
        }

        private static void CutWithTabs(IMotion motion, Polyline path, List<(double Start, double End)> tabs, double depth, double tabTop, MillSettings settings)
        {
            bool InTab(double s) => tabs.Any(t => s > t.Start && s < t.End);
            bool raised = false;
            double position = 0;
            for (int i = 1; i < path.Points.Count; i++)
            {
                Point2D a = path.Points[i - 1], b = path.Points[i];
                double length = Math.Sqrt((b.X - a.X) * (b.X - a.X) + (b.Y - a.Y) * (b.Y - a.Y));
                if (length <= 0) continue;
                // Split the segment at the tab edges.
                var cuts = tabs.SelectMany(t => new[] { t.Start, t.End })
                    .Where(s => s > position && s < position + length)
                    .OrderBy(s => s)
                    .Append(position + length)
                    .ToList();
                double from = position;
                foreach (double to in cuts)
                {
                    bool tab = InTab((from + to) / 2);
                    if (tab != raised)
                    {
                        motion.SetFeed(settings.PlungeFeed);
                        motion.MoveZ(tab ? tabTop : depth);
                        motion.SetFeed(settings.Feed);
                        raised = tab;
                    }
                    double f = (to - position) / length;
                    motion.MoveTo(new Point2D(a.X + (b.X - a.X) * f, a.Y + (b.Y - a.Y) * f));
                    from = to;
                }
                position += length;
            }
            if (raised)
            {
                motion.SetFeed(settings.PlungeFeed);
                motion.MoveZ(depth);
                motion.SetFeed(settings.Feed);
            }
        }
    }
}
