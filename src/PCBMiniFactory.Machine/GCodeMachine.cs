using PCBMiniFactory.Core;
using System;
using System.Collections.Generic;
using System.Globalization;

namespace PCBMiniFactory.Machine
{
    /// <summary>Erzeugt G-Code aus den Befehlsvorlagen eines <see cref="MachineProfile"/>.</summary>
    public sealed class GCodeMachine : IMachine
    {
        private const int DefaultDecimals = 6;

        private readonly IGCodeSink _sink;
        private readonly GCodeMotion _motion;

        public GCodeMachine(MachineProfile profile, IGCodeSink sink)
        {
            Profile = profile ?? throw new ArgumentNullException(nameof(profile));
            _sink = sink ?? throw new ArgumentNullException(nameof(sink));
            _motion = new GCodeMotion(this);
            Laser = new GCodeLaser(this);
            Spindle = new GCodeSpindle(this);
        }

        public MachineProfile Profile { get; }

        public IMotion Motion => _motion;

        public ILaser Laser { get; }

        public ISpindle Spindle { get; }

        public Tool ActiveTool { get; private set; }

        public void SelectTool(Tool tool)
        {
            if (tool == ActiveTool) return;
            ActiveTool = tool;
            if (tool != Tool.None && !string.IsNullOrWhiteSpace(Profile.ToolChangeCommand))
            {
                _motion.WaitForMoves();
                Emit(Profile.ToolChangeCommand, ("tool", ToolName(tool)));
            }
        }

        /// <summary>Setzt die Platzhalter ein und gibt jede nicht leere Zeile aus.</summary>
        private void Emit(string template, params (string Name, string Value)[] values)
        {
            if (string.IsNullOrEmpty(template)) return;
            foreach (var rawLine in template.Split('\n'))
            {
                string line = rawLine.TrimEnd('\r');
                foreach (var (name, value) in values)
                    line = line.Replace("{" + name + "}", value);
                if (line.Trim().Length > 0)
                    _sink.Write(line);
            }
        }

        private int Decimals => Profile.CoordinateDecimals ?? DefaultDecimals;

        private string Number(double value) =>
            Math.Round(value, Decimals).ToString(CultureInfo.InvariantCulture);

        private static string Integer(int value) => value.ToString(CultureInfo.InvariantCulture);

        private static string ToolName(Tool tool) => tool switch
        {
            Tool.Laser => "Laser",
            Tool.Spindle => "Spindel",
            _ => tool.ToString(),
        };

        private sealed class GCodeMotion : IMotion
        {
            private readonly GCodeMachine _machine;

            public GCodeMotion(GCodeMachine machine)
            {
                _machine = machine;
            }

            public Point2D Position { get; private set; }

            public double Z { get; private set; }

            public void Initialize() => _machine.Emit(_machine.Profile.StartCommands);

            public void SetFeed(int mmPerMinute) => _machine.Emit(_machine.Profile.FeedCommand, ("f", Integer(mmPerMinute)));

            public void MoveTo(Point2D target)
            {
                int decimals = _machine.Decimals;
                var rounded = new Point2D(Math.Round(target.X, decimals), Math.Round(target.Y, decimals));
                if (rounded == Position) return;
                Point2D offset = _machine.Profile.OffsetFor(_machine.ActiveTool);
                _machine.Emit(_machine.Profile.MoveCommand,
                    ("x", _machine.Number(rounded.X + offset.X)),
                    ("y", _machine.Number(rounded.Y + offset.Y)));
                Position = rounded;
            }

            public void MoveZ(double z)
            {
                _machine.Emit(_machine.Profile.MoveZCommand, ("z", z.ToString(CultureInfo.InvariantCulture)));
                WaitForMoves();
                Z = z;
            }

            public void HomeXY()
            {
                _machine.Emit(_machine.Profile.HomeXYCommand);
                Position = default;
            }

            public void HomeZ()
            {
                if (Z < _machine.Profile.SafeZ)
                    MoveZ(_machine.Profile.SafeZ);
                _machine.Emit(_machine.Profile.HomeZCommand);
                Z = 0;
            }

            public void Dwell(int milliseconds) => _machine.Emit(_machine.Profile.DwellCommand, ("ms", Integer(milliseconds)));

            public void WaitForMoves() => _machine.Emit(_machine.Profile.WaitForMovesCommand);

            public void DisableMotors() => _machine.Emit(_machine.Profile.EndCommands);
        }

        private sealed class GCodeLaser : ILaser
        {
            private readonly GCodeMachine _machine;

            public GCodeLaser(GCodeMachine machine)
            {
                _machine = machine;
            }

            public void On()
            {
                _machine.Motion.WaitForMoves();
                _machine.Emit(_machine.Profile.LaserOnCommand, ("s", Integer(_machine.Profile.LaserPower)));
                _machine.Motion.Dwell(_machine.Profile.LaserOnDelayMs);
            }

            public void Off()
            {
                _machine.Motion.WaitForMoves();
                _machine.Emit(_machine.Profile.LaserOffCommand);
                _machine.Motion.Dwell(_machine.Profile.LaserOffDelayMs);
            }
        }

        private sealed class GCodeSpindle : ISpindle
        {
            private readonly GCodeMachine _machine;

            public GCodeSpindle(GCodeMachine machine)
            {
                _machine = machine;
            }

            public void Start()
            {
                if (string.IsNullOrWhiteSpace(_machine.Profile.SpindleOnCommand)) return;
                _machine.Motion.WaitForMoves();
                _machine.Emit(_machine.Profile.SpindleOnCommand);
                if (_machine.Profile.SpindleSpinUpMs > 0)
                    _machine.Motion.Dwell(_machine.Profile.SpindleSpinUpMs);
            }

            public void Stop()
            {
                if (string.IsNullOrWhiteSpace(_machine.Profile.SpindleOffCommand)) return;
                _machine.Motion.WaitForMoves();
                _machine.Emit(_machine.Profile.SpindleOffCommand);
            }
        }
    }
}
