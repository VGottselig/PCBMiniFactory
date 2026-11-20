using PCBMiniFactory.Core;
using System;
using System.Collections.Generic;
using System.Linq;

namespace PCBMiniFactory.Machine
{
    public sealed record MillSettings
    {
        /// <summary>Z-Höhe der Unterlage.</summary>
        public double ZeroZ { get; init; }

        public double MaterialHeight { get; init; } = 1.6;

        /// <summary>Abstand über dem Material für Leerfahrten.</summary>
        public double TravelHeight { get; init; } = 2.0;

        /// <summary>Zustellung pro Durchgang.</summary>
        public double DepthPerPass { get; init; } = 0.4;

        /// <summary>Wie tief unter die Unterseite des Materials gefräst wird.</summary>
        public double ExtraDepth { get; init; } = 0.2;

        public int Feed { get; init; } = 120;

        public int PlungeFeed { get; init; } = 50;

        public int TravelFeed { get; init; } = 900;

        /// <summary>Länge eines Haltestegs entlang der Fräsbahn, einschließlich Fräserdurchmesser.</summary>
        public double TabLength { get; init; }

        /// <summary>Materialstärke, die unter einem Haltesteg stehen bleibt.</summary>
        public double TabHeight { get; init; } = 0.5;

        /// <summary>
        /// Lage für Lage: erst alle Linienzüge auf der ersten Tiefe, dann alle auf der nächsten. Für Taschen, deren Bahnen
        /// nebeneinander liegen; sonst wird jeder Linienzug bis zur Endtiefe gefräst, bevor der nächste kommt.
        /// </summary>
        public bool LayerByLayer { get; init; }
    }

    /// <summary>
    /// Fräst Linienzüge in mehreren Durchgängen bis unter das Material. An Haltestegen hebt der Fräser in den
    /// tiefen Durchgängen auf die Steghöhe an, damit die Platine als Sollbruchstelle im Rohling hängen bleibt.
    /// </summary>
    public static class MillJob
    {
        /// <param name="tabs">Je Linienzug die Mitten der Haltestege als Weglänge ab Anfang in mm; null oder leer: keine Stege.</param>
        public static void Run(IMachine machine, IEnumerable<Polyline> paths, MillSettings settings, IReadOnlyList<IReadOnlyList<double>> tabs = null)
        {
            if (settings.DepthPerPass <= 0) throw new ArgumentOutOfRangeException(nameof(settings), "Die Zustellung muss größer als 0 sein.");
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
                    // Offene Linienzüge zurück zum Anfang, geschlossene stehen schon dort.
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
                // Das Segment an den Stegkanten teilen.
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
