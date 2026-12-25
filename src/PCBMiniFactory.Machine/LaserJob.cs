using PCBMiniFactory.Core;
using System;
using System.Collections.Generic;
using System.Linq;

namespace PCBMiniFactory.Machine
{
    /// <summary>Toolpaths lasered at the same height.</summary>
    /// <param name="MaterialHeight">Height of the focal plane above the bed: the surface or deeper in the material.</param>
    public sealed record LaserPass(IReadOnlyList<Polyline> Paths, double MaterialHeight);

    /// <summary>Follows laser toolpaths: travel to the start, laser on, follow the path, laser off.</summary>
    public static class LaserJob
    {
        /// <param name="materialHeight">Height of the surface above the bed. With <see cref="MachineProfile.LaserFocusHeight"/>
        /// the laser moves, before burning for the first time, to the height at which it is focused on the surface.</param>
        public static void Run(IMachine machine, IEnumerable<Polyline> passes, int feed, double materialHeight = 0, bool constantPower = false) =>
            Run(machine, new[] { new LaserPass(passes.ToList(), materialHeight) }, feed, constantPower);

        /// <summary>
        /// Several passes, each at its own height. With <see cref="MachineProfile.LaserFocusHeight"/> the laser moves, before
        /// each pass whose height changes, to where it is focused on that plane; without it Z is left alone.
        /// </summary>
        /// <param name="constantPower">Constant power (M3); otherwise it follows the speed (M4) if the machine can do that.</param>
        public static void Run(IMachine machine, IReadOnlyList<LaserPass> passes, int feed, bool constantPower = false)
        {
            IMotion motion = machine.Motion;
            motion.Initialize();
            motion.SetFeed(feed);
            motion.Dwell(0);
            machine.SelectTool(Tool.Laser);
            machine.Laser.Begin(constantPower);
            machine.Laser.Off();
            motion.HomeXY();
            // When started from the app the head is already focused on the surface.
            double? z = machine.Profile.LaserZFromStart ? 0 : null;
            foreach (var pass in passes)
            {
                if (machine.Profile.LaserFocusHeight is double focus && z != Math.Round(focus + pass.MaterialHeight, 4))
                {
                    z = Math.Round(focus + pass.MaterialHeight, 4);
                    motion.SetFeed(machine.Profile.TravelFeed);
                    motion.MoveZ(z.Value);
                    motion.SetFeed(feed);
                }
                foreach (var path in pass.Paths)
                {
                    if (path.Points.Count < 2) continue;
                    RunPass(machine, path, feed);
                }
            }
            if (machine.Profile.LaserZFromStart && z != 0)
            {
                // Back to the starting height: the next job in the same program counts from there again.
                motion.SetFeed(machine.Profile.TravelFeed);
                motion.MoveZ(0);
            }
            if (machine.Profile.LaserEndAtCenter)
            {
                // Like Luban: finally move over the centre of the artwork.
                var bounds = Bounds2D.Of(passes.SelectMany(p => p.Paths).Where(p => p.Points.Count >= 2).SelectMany(p => p.Points));
                if (!bounds.IsEmpty)
                {
                    motion.SetFeed(machine.Profile.TravelFeed);
                    motion.RapidTo(bounds.Center);
                }
            }
            machine.Laser.End();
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
                // Each segment is run from the end that is closer to the current position.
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
