using PCBMiniFactory.Core;
using System;
using System.Collections.Generic;
using System.Linq;

namespace PCBMiniFactory.Machine
{
    /// <summary>Bahnen, die auf derselben Höhe gelasert werden.</summary>
    /// <param name="MaterialHeight">Höhe der Fokusebene über der Unterlage: die Oberfläche oder tiefer im Material.</param>
    public sealed record LaserPass(IReadOnlyList<Polyline> Paths, double MaterialHeight);

    /// <summary>Fährt Laserbahnen ab: Leerfahrt zum Start, Laser an, Bahn abfahren, Laser aus.</summary>
    public static class LaserJob
    {
        /// <param name="materialHeight">Höhe der Oberfläche über der Unterlage. Mit <see cref="MachineProfile.LaserFocusHeight"/>
        /// fährt der Laser vor dem ersten Brennen so hoch, dass er auf die Oberfläche scharf ist.</param>
        public static void Run(IMachine machine, IEnumerable<Polyline> passes, int feed, double materialHeight = 0, bool constantPower = false) =>
            Run(machine, new[] { new LaserPass(passes.ToList(), materialHeight) }, feed, constantPower);

        /// <summary>
        /// Mehrere Durchgänge, jeder auf seiner Höhe. Mit <see cref="MachineProfile.LaserFocusHeight"/> fährt der Laser vor
        /// jedem Durchgang, dessen Höhe sich ändert, so hoch, dass er auf diese Ebene scharf ist; ohne bleibt Z unberührt.
        /// </summary>
        /// <param name="constantPower">Konstante Leistung (M3); sonst folgt sie der Geschwindigkeit (M4), wenn die Maschine das kann.</param>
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
            // Beim Start aus der App steht der Kopf schon auf der Oberfläche scharf.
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
                // Zurück auf die Starthöhe: Der nächste Job im selben Programm rechnet wieder ab dort.
                motion.SetFeed(machine.Profile.TravelFeed);
                motion.MoveZ(0);
            }
            if (machine.Profile.LaserEndAtCenter)
            {
                // Wie Luban: zum Schluss über die Mitte des Motivs.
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
