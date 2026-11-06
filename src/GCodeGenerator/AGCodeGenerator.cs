using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace GCodeGenerator
{
    public abstract class AGCodeGenerator
    {
        protected double XPos;
        protected double YPos;
        protected double ZPos;

        public int Speed { get; }

        public List<string> GCode { get; } = new List<string>();

        protected AGCodeGenerator(int speed)
        {
            Speed = speed;
            Add("G90 ;Set to Absolute Positioning");
            Add("G21 ;Units to mm");
            SetSpeed(Speed);
            Pause();
        }

        public void MoveTo(double x, double y)
        {
            x = Math.Round(x, 6);
            y = Math.Round(y, 6);
            if (XPos == x && YPos == y)
                return;
            Add("G1 X" + x.ToString(CultureInfo.InvariantCulture) + " Y" + y.ToString(CultureInfo.InvariantCulture));
            XPos = x;
            YPos = y;
        }

        public void HomeXY()
        {
            Add("G28 X0 Y0 ;Home the X and Y axes");
            XPos = 0.0;
            YPos = 0.0;
        }

        public void HomeZ()
        {
            const double safeHeight = 14.0;
            if (ZPos < safeHeight)
                SetZ(safeHeight);
            Add("G28 Z0 ;Home Z");
            ZPos = 0.0;
        }

        public void SetZ(double z)
        {
            Add("G1 Z" + z.ToString(CultureInfo.InvariantCulture) + " ;Set Z");
            WaitMoveFinish();
            ZPos = z;
        }

        public void End()
        {
            Add("M18 ;Disable all stepper motors");
        }

        public void WaitMoveFinish() => Add("M400 ;Wait for current moves to finish");

        public void Pause(int milliSeconds = 0) => Add("G4 P" + milliSeconds + " ;Pause");

        public void SetSpeed(int mmPerMinute) => Add("G1 F" + mmPerMinute + " ;Set feedrate to mm/min");

        public void Add(string line) => GCode.Add(line);

        public void Save(string path) => File.WriteAllLines(path, GCode);
    }
}
