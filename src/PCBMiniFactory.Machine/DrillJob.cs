using PCBMiniFactory.Core;
using System.Collections.Generic;

namespace PCBMiniFactory.Machine
{
    public sealed record DrillSettings
    {
        /// <summary>Work origin in X and Y.</summary>
        public Point2D Origin { get; init; }

        /// <summary>Z height of the bed.</summary>
        public double ZeroZ { get; init; }

        public double MaterialHeight { get; init; } = 1.6;

        /// <summary>Clearance above the material for travel moves.</summary>
        public double TravelHeight { get; init; } = 2.0;

        /// <summary>How deep below the bed surface to drill.</summary>
        public double DrillDepth { get; init; } = 1.0;

        public int TravelFeed { get; init; } = 900;

        public int PlungeFeed { get; init; } = 50;
    }

    /// <summary>Drills holes at absolute work positions.</summary>
    public static class DrillJob
    {
        public static void Run(IMachine machine, IEnumerable<Point2D> holes, DrillSettings settings)
        {
            IMotion motion = machine.Motion;
            double travelZ = settings.ZeroZ + settings.MaterialHeight + settings.TravelHeight;
            double drillZ = settings.ZeroZ - settings.DrillDepth;

            motion.Initialize();
            motion.SetFeed(settings.TravelFeed);
            motion.Dwell(0);
            machine.SelectTool(Tool.Spindle);
            motion.HomeXY();
            motion.MoveZ(travelZ + 3.0);
            machine.Spindle.Start();
            foreach (var hole in holes)
            {
                if (motion.Z < travelZ)
                    motion.MoveZ(travelZ);
                motion.RapidTo(new Point2D(hole.X + settings.Origin.X, hole.Y + settings.Origin.Y));
                motion.SetFeed(settings.PlungeFeed);
                motion.MoveZ(drillZ);
                motion.SetFeed(settings.TravelFeed);
                motion.MoveZ(travelZ);
            }
            machine.Spindle.Stop();
        }
    }
}
