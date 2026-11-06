using System;
using System.Collections.Generic;
using System.Linq;

namespace GCodeGenerator
{
    public class GCodeGeneratorLaser : AGCodeGenerator
    {
        private const int TravelSpeed = 2000;
        private const string LaserOnCommand = "M106";
        private const string LaserOffCommand = "M107";

        public GCodeGeneratorLaser(int mmProMin)
            : base(mmProMin)
        {
            LaserOff();
        }

        public void WriteLines(List<Line> lines)
        {
            bool laserOn = false;
            SetSpeed(TravelSpeed);
            MoveTo(lines.First().X1, lines.First().Y1);
            SetSpeed(Speed);
            foreach (Line line in lines)
            {
                if (Distance(XPos - line.X1, YPos - line.Y1) < Distance(XPos - line.X2, YPos - line.Y2))
                {
                    MoveTo(line.X1, line.Y1);
                    if (!laserOn)
                    {
                        LaserOn();
                        laserOn = true;
                    }
                    MoveTo(line.X2, line.Y2);
                }
                else
                {
                    MoveTo(line.X2, line.Y2);
                    if (!laserOn)
                    {
                        LaserOn();
                        laserOn = true;
                    }
                    MoveTo(line.X1, line.Y1);
                }
            }
            LaserOff();
        }

        private static double Distance(double dx, double dy) => Math.Sqrt(dx * dx + dy * dy);

        private void LaserOff()
        {
            WaitMoveFinish();
            Add(LaserOffCommand + " S0 ;Laser OFF");
            Pause(150);
        }

        private void LaserOn()
        {
            WaitMoveFinish();
            Add(LaserOnCommand + " S255 ;Laser ON");
            Pause(100);
        }
    }
}
