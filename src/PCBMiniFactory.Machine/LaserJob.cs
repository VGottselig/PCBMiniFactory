using PCBMiniFactory.Core;
using System;
using System.Collections.Generic;

namespace PCBMiniFactory.Machine
{
    /// <summary>Fährt Laserbahnen ab: Leerfahrt zum Start, Laser an, Bahn abfahren, Laser aus.</summary>
    public static class LaserJob
    {
        /// <param name="materialHeight">Höhe der Oberfläche über der Unterlage. Mit <see cref="MachineProfile.LaserFocusHeight"/>
        /// fährt der Laser vor dem ersten Brennen so hoch, dass er auf die Oberfläche scharf ist.</param>
        public static void Run(IMachine machine, IEnumerable<Polyline> passes, int feed, double materialHeight = 0)
        {
            IMotion motion = machine.Motion;
            motion.Initialize();
            motion.SetFeed(feed);
            motion.Dwell(0);
            machine.SelectTool(Tool.Laser);
            machine.Laser.Off();
            motion.HomeXY();
            if (machine.Profile.LaserFocusHeight is double focus)
            {
                motion.SetFeed(machine.Profile.TravelFeed);
                motion.MoveZ(focus + materialHeight);
                motion.SetFeed(feed);
            }
            foreach (var pass in passes)
            {
                if (pass.Points.Count < 2) continue;
                RunPass(machine, pass, feed);
            }
            motion.DisableMotors();
        }

        private static void RunPass(IMachine machine, Polyline pass, int feed)
        {
            IMotion motion = machine.Motion;
            bool laserOn = false;
            motion.SetFeed(machine.Profile.TravelFeed);
            motion.RapidTo(pass.Points[0]);
            motion.SetFeed(feed);
            for (int i = 1; i < pass.Points.Count; i++)
            {
                Point2D a = pass.Points[i - 1];
                Point2D b = pass.Points[i];
                // Jedes Segment wird von dem Ende her gefahren, das näher an der aktuellen Position liegt.
                bool forward = Distance(motion.Position, a) < Distance(motion.Position, b);
                Point2D start = forward ? a : b;
                Point2D end = forward ? b : a;
                motion.MoveTo(start);
                if (!laserOn)
                {
                    machine.Laser.On();
                    laserOn = true;
                }
                motion.MoveTo(end);
            }
            machine.Laser.Off();
        }

        private static double Distance(Point2D p, Point2D q)
        {
            double dx = p.X - q.X;
            double dy = p.Y - q.Y;
            return Math.Sqrt(dx * dx + dy * dy);
        }
    }
}
