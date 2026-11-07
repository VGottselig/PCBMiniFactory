using PCBMiniFactory.Core;
using System;
using System.Globalization;

namespace PCBMiniFactory.Machine
{
    /// <summary>Übersetzt Maschinenbefehle in G-Code für Marlin.</summary>
    public sealed class MarlinMachine : IMachine
    {
        private readonly IGCodeSink _sink;
        private readonly MarlinMotion _motion;

        public MarlinMachine(MachineProfile profile, IGCodeSink sink)
        {
            Profile = profile ?? throw new ArgumentNullException(nameof(profile));
            _sink = sink ?? throw new ArgumentNullException(nameof(sink));
            _motion = new MarlinMotion(this);
            Laser = new MarlinLaser(this);
            Spindle = new MarlinSpindle(this);
        }

        public MachineProfile Profile { get; }

        public IMotion Motion => _motion;

        public ILaser Laser { get; }

        public ISpindle Spindle { get; }

        public Tool ActiveTool { get; private set; }

        public void SelectTool(Tool tool) => ActiveTool = tool;

        private void Write(string line) => _sink.Write(line);

        private static string Format(double value) => value.ToString(CultureInfo.InvariantCulture);

        private sealed class MarlinMotion : IMotion
        {
            private readonly MarlinMachine _machine;

            public MarlinMotion(MarlinMachine machine)
            {
                _machine = machine;
            }

            public Point2D Position { get; private set; }

            public double Z { get; private set; }

            public void Initialize()
            {
                _machine.Write("G90 ;Set to Absolute Positioning");
                _machine.Write("G21 ;Units to mm");
            }

            public void SetFeed(int mmPerMinute) => _machine.Write("G1 F" + mmPerMinute + " ;Set feedrate to mm/min");

            public void MoveTo(Point2D target)
            {
                var rounded = new Point2D(Math.Round(target.X, 6), Math.Round(target.Y, 6));
                if (rounded == Position) return;
                Point2D offset = _machine.Profile.OffsetFor(_machine.ActiveTool);
                double x = Math.Round(rounded.X + offset.X, 6);
                double y = Math.Round(rounded.Y + offset.Y, 6);
                _machine.Write("G1 X" + Format(x) + " Y" + Format(y));
                Position = rounded;
            }

            public void MoveZ(double z)
            {
                _machine.Write("G1 Z" + Format(z) + " ;Set Z");
                WaitForMoves();
                Z = z;
            }

            public void HomeXY()
            {
                _machine.Write("G28 X0 Y0 ;Home the X and Y axes");
                Position = default;
            }

            public void HomeZ()
            {
                if (Z < _machine.Profile.SafeZ)
                    MoveZ(_machine.Profile.SafeZ);
                _machine.Write("G28 Z0 ;Home Z");
                Z = 0;
            }

            public void Dwell(int milliseconds) => _machine.Write("G4 P" + milliseconds + " ;Pause");

            public void WaitForMoves() => _machine.Write("M400 ;Wait for current moves to finish");

            public void DisableMotors() => _machine.Write("M18 ;Disable all stepper motors");
        }

        private sealed class MarlinLaser : ILaser
        {
            private readonly MarlinMachine _machine;

            public MarlinLaser(MarlinMachine machine)
            {
                _machine = machine;
            }

            public void On()
            {
                _machine.Motion.WaitForMoves();
                _machine.Write(_machine.Profile.LaserOnCommand + " ;Laser ON");
                _machine.Motion.Dwell(_machine.Profile.LaserOnDelayMs);
            }

            public void Off()
            {
                _machine.Motion.WaitForMoves();
                _machine.Write(_machine.Profile.LaserOffCommand + " ;Laser OFF");
                _machine.Motion.Dwell(_machine.Profile.LaserOffDelayMs);
            }
        }

        private sealed class MarlinSpindle : ISpindle
        {
            private readonly MarlinMachine _machine;

            public MarlinSpindle(MarlinMachine machine)
            {
                _machine = machine;
            }

            public void Start()
            {
                if (_machine.Profile.SpindleOnCommand == null) return;
                _machine.Motion.WaitForMoves();
                _machine.Write(_machine.Profile.SpindleOnCommand + " ;Spindle ON");
                if (_machine.Profile.SpindleSpinUpMs > 0)
                    _machine.Motion.Dwell(_machine.Profile.SpindleSpinUpMs);
            }

            public void Stop()
            {
                if (_machine.Profile.SpindleOffCommand == null) return;
                _machine.Motion.WaitForMoves();
                _machine.Write(_machine.Profile.SpindleOffCommand + " ;Spindle OFF");
            }
        }
    }
}
