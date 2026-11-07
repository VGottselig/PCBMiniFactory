using PCBMiniFactory.Core;
using System.Collections.Generic;

namespace PCBMiniFactory.Machine
{
    public sealed record DrillSettings
    {
        /// <summary>Werkstücknullpunkt in X und Y.</summary>
        public Point2D Origin { get; init; }

        /// <summary>Z-Höhe der Unterlage.</summary>
        public double ZeroZ { get; init; }

        public double MaterialHeight { get; init; } = 1.6;

        /// <summary>Abstand über dem Material für Leerfahrten.</summary>
        public double TravelHeight { get; init; } = 2.0;

        /// <summary>Wie tief unter die Unterlage gebohrt wird.</summary>
        public double DrillDepth { get; init; } = 1.0;

        public int TravelFeed { get; init; } = 900;

        public int PlungeFeed { get; init; } = 50;
    }

    /// <summary>Bohrt Löcher an absoluten Werkstückpositionen.</summary>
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
