using PCBMiniFactory.Core;
using System;
using System.Globalization;
using System.Linq;

namespace PCBMiniFactory.Machine
{
    /// <summary>Key figures of a generated program, in machine coordinates with tool offset.</summary>
    public sealed class GCodeStatistics
    {
        public double MinX { get; internal set; } = double.NaN;
        public double MaxX { get; internal set; } = double.NaN;
        public double MinY { get; internal set; } = double.NaN;
        public double MaxY { get; internal set; } = double.NaN;
        public double MinZ { get; internal set; } = double.NaN;
        public double MaxZ { get; internal set; } = double.NaN;

        /// <summary>Highest feed rate of working moves.</summary>
        public int WorkFeed { get; internal set; }

        /// <summary>Highest feed rate of travel moves.</summary>
        public int JogFeed { get; internal set; }

        /// <summary>Rough duration from distance, feed rate and dwell times, without acceleration.</summary>
        public double EstimatedSeconds { get; internal set; }

        internal void AddXY(Point2D p)
        {
            MinX = double.IsNaN(MinX) ? p.X : Math.Min(MinX, p.X);
            MaxX = double.IsNaN(MaxX) ? p.X : Math.Max(MaxX, p.X);
            MinY = double.IsNaN(MinY) ? p.Y : Math.Min(MinY, p.Y);
            MaxY = double.IsNaN(MaxY) ? p.Y : Math.Max(MaxY, p.Y);
        }

        internal void AddZ(double z)
        {
            MinZ = double.IsNaN(MinZ) ? z : Math.Min(MinZ, z);
            MaxZ = double.IsNaN(MaxZ) ? z : Math.Max(MaxZ, z);
        }
    }

    /// <summary>Generates G-code from the command templates of a <see cref="MachineProfile"/>.</summary>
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

        public MachineProfile Profile { get; private set; }

        /// <summary>
        /// From now on the commands and values of this profile apply, e.g. a different laser power for the next job
        /// in a combined program. Position, tool and statistics are kept.
        /// </summary>
        public void ChangeProfile(MachineProfile profile) =>
            Profile = profile ?? throw new ArgumentNullException(nameof(profile));

        public IMotion Motion => _motion;

        public ILaser Laser { get; }

        public ISpindle Spindle { get; }

        public Tool ActiveTool { get; private set; }

        private bool _laserOn;

        // Set while the exhaust fan is running because of this program.
        private string _exhaustOff = "";

        /// <summary>
        /// Switches the exhaust fan off once all moves are done, but only if this program switched it on.
        /// Laser jobs do that before the end commands; for drilling and milling <see cref="GCodeFile"/> calls it at the end.
        /// </summary>
        internal void SwitchExhaustOff()
        {
            if (_exhaustOff.Length == 0) return;
            _motion.WaitForMoves();
            Emit(_exhaustOff);
            _exhaustOff = "";
        }

        public GCodeStatistics Statistics { get; } = new GCodeStatistics();

        /// <summary>For each move the number of lines up to and including its command, only when collecting in a <see cref="GCodeBuffer"/>.</summary>
        internal System.Collections.Generic.List<int> MoveLines { get; } = new System.Collections.Generic.List<int>();

        /// <summary>Laser power in percent of 255, for the placeholder {pct}.</summary>
        public int LaserPowerPercent => (int)Math.Round(Profile.EffectiveLaserPower() * 100.0 / 255.0, MidpointRounding.AwayFromZero);

        public void SelectTool(Tool tool)
        {
            if (tool == ActiveTool) return;
            if (tool == Tool.Spindle && !Profile.HasSpindle)
                throw new InvalidOperationException("The machine “" + Profile.Name + "” has no spindle. Drill and mill on another machine or by hand.");
            ActiveTool = tool;
            if (tool == Tool.None) return;
            if (!string.IsNullOrWhiteSpace(Profile.ToolChangeCommand))
            {
                _motion.WaitForMoves();
                Emit(Profile.ToolChangeCommand, ("tool", ToolName(tool)));
            }
            Emit(Profile.StartCommandsFor(tool));
        }

        /// <summary>Fills in the placeholders and emits every non-empty line.</summary>
        private void Emit(string template, params (string Name, string Value)[] values)
        {
            foreach (var line in Render(template, values))
                _sink.Write(line);
        }

        /// <summary>Fills placeholders into a template. Empty lines are dropped.</summary>
        public static System.Collections.Generic.List<string> Render(string template, params (string Name, string Value)[] values)
        {
            var lines = new System.Collections.Generic.List<string>();
            if (string.IsNullOrEmpty(template)) return lines;
            foreach (var rawLine in template.Split('\n'))
            {
                string line = rawLine.TrimEnd('\r');
                foreach (var (name, value) in values)
                    line = line.Replace("{" + name + "}", value);
                if (line.Trim().Length > 0)
                    lines.Add(line);
            }
            return lines;
        }

        private int Decimals => Profile.CoordinateDecimals ?? DefaultDecimals;

        // Compact notation like Luban: fixed number of decimals, e.g. 44.00.
        private string Number(double value)
        {
            if (!(Profile.CompactMoves && Profile.CoordinateDecimals is int fixedDecimals))
                return Math.Round(value, Decimals).ToString(CultureInfo.InvariantCulture);
            double rounded = Math.Round(value, fixedDecimals);
            if (rounded == 0) rounded = 0; // no "-0.00"
            return rounded.ToString("F" + fixedDecimals.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
        }

        private static string Integer(int value) => value.ToString(CultureInfo.InvariantCulture);

        private static string ToolName(Tool tool) => tool switch
        {
            Tool.Laser => "Laser",
            Tool.Spindle => "Spindle",
            _ => tool.ToString(),
        };

        private sealed class GCodeMotion : IMotion
        {
            private readonly GCodeMachine _machine;
            private int _feed;

            // Only with a separate feed rate for travel moves: feed rates emitted last, null = none yet.
            private int? _emittedWorkFeed;
            private int? _emittedRapidFeed;

            // Only in compact notation: values emitted last, null = unknown, will be emitted to be safe.
            private string _emittedX;
            private string _emittedY;
            private string _emittedS;

            // Unrounded last target, so that MoveLines counts the same moves as SimulatedMachine.
            private Point2D _requested;

            public GCodeMotion(GCodeMachine machine)
            {
                _machine = machine;
            }

            public Point2D Position { get; private set; }

            public double Z { get; private set; }

            private bool SeparateRapidFeed => !string.IsNullOrWhiteSpace(_machine.Profile.RapidFeedCommand);

            private bool Compact => _machine.Profile.CompactMoves;

            public void Initialize()
            {
                _emittedWorkFeed = _emittedRapidFeed = null;
                _emittedX = _emittedY = _emittedS = null;
                var profile = _machine.Profile;
                _machine.Emit(profile.StartCommands);
                // Enclosure: empty command = the machine cannot do it.
                if (profile.LightOnAtStart) _machine.Emit(profile.LightOnCommand);
                if (profile.ExhaustOnAtStart)
                {
                    _machine.Emit(profile.ExhaustOnCommand);
                    _machine._exhaustOff = profile.ExhaustOffCommand();
                }
            }

            public void SetFeed(int mmPerMinute)
            {
                _feed = mmPerMinute;
                // With a separate feed rate for G0 only at the next move; then it is clear whether it is G0 or G1.
                if (!SeparateRapidFeed)
                    _machine.Emit(_machine.Profile.FeedCommand, ("f", Integer(mmPerMinute)));
            }

            /// <summary>Emits the chosen feed rate before a move if it has changed for this kind of move.</summary>
            private void EmitPendingFeed(bool rapid)
            {
                if (!SeparateRapidFeed) return;
                if (rapid)
                {
                    if (_emittedRapidFeed == _feed) return;
                    _machine.Emit(_machine.Profile.RapidFeedCommand, ("f", Integer(_feed)));
                    _emittedRapidFeed = _feed;
                }
                else
                {
                    if (_emittedWorkFeed == _feed) return;
                    _machine.Emit(_machine.Profile.FeedCommand, ("f", Integer(_feed)));
                    _emittedWorkFeed = _feed;
                }
            }

            public void MoveTo(Point2D target)
            {
                // Power on the move commands: every working move of the laser carries its power, 0 without burning.
                if (_machine.ActiveTool == Tool.Laser && _machine.Profile.LaserPowerOnMoves && !string.IsNullOrWhiteSpace(_machine.Profile.LaserMoveCommand))
                    Move(target, _machine.Profile.LaserMoveCommand, false, ("s", Integer(_machine._laserOn ? _machine.Profile.EffectiveLaserPower() : 0)));
                else
                    Move(target, _machine.Profile.MoveCommand, false);
            }

            public void RapidTo(Point2D target)
            {
                string template = string.IsNullOrWhiteSpace(_machine.Profile.RapidMoveCommand)
                    ? _machine.Profile.MoveCommand
                    : _machine.Profile.RapidMoveCommand;
                Move(target, template, true);
            }

            private void Move(Point2D target, string template, bool rapid, params (string Name, string Value)[] extra)
            {
                bool counts = target != _requested;
                _requested = target;
                Write(target, template, rapid, extra);
                if (counts && _machine._sink is GCodeBuffer buffer) _machine.MoveLines.Add(buffer.Lines.Count);
            }

            private void Write(Point2D target, string template, bool rapid, (string Name, string Value)[] extra)
            {
                int decimals = _machine.Decimals;
                var rounded = new Point2D(Math.Round(target.X, decimals), Math.Round(target.Y, decimals));
                if (rounded == Position) return;
                Point2D offset = _machine.Profile.OffsetFor(_machine.ActiveTool);
                var machineTarget = new Point2D(rounded.X + offset.X, rounded.Y + offset.Y);
                var values = new[] { ("x", _machine.Number(machineTarget.X)), ("y", _machine.Number(machineTarget.Y)) }.Concat(extra).ToArray();
                EmitPendingFeed(rapid);
                if (Compact) template = OmitUnchanged(template, values, rapid);
                _machine.Emit(template, values);
                Track(Position, rounded, machineTarget, rapid);
                Position = rounded;
            }

            /// <summary>
            /// Compact notation: X, Y and S are dropped if they equal the value emitted last. After a travel move
            /// the power is emitted again, as Luban does.
            /// </summary>
            private string OmitUnchanged(string template, (string Name, string Value)[] values, bool rapid)
            {
                string Value(string name) => values.FirstOrDefault(v => v.Name == name).Value;
                string x = Value("x"), y = Value("y"), s = Value("s");
                string result = template;
                if (x != null && x == _emittedX) result = Strip(result, "x");
                if (y != null && y == _emittedY) result = Strip(result, "y");
                if (s != null && s == _emittedS) result = Strip(result, "s");
                if (x != null) _emittedX = x;
                if (y != null) _emittedY = y;
                _emittedS = rapid ? null : s ?? _emittedS;
                return result;
            }

            /// <summary>Removes a word like "X{x}" including the space before it from a template.</summary>
            private static string Strip(string template, string name) =>
                System.Text.RegularExpressions.Regex.Replace(template, @"[ \t]*[A-Za-z]\{" + name + @"\}", "");

            private void Track(Point2D from, Point2D to, Point2D machineTarget, bool rapid)
            {
                var stats = _machine.Statistics;
                stats.AddXY(machineTarget);
                if (rapid) stats.JogFeed = Math.Max(stats.JogFeed, _feed);
                else stats.WorkFeed = Math.Max(stats.WorkFeed, _feed);
                if (_feed > 0)
                {
                    double dx = to.X - from.X;
                    double dy = to.Y - from.Y;
                    stats.EstimatedSeconds += Math.Sqrt(dx * dx + dy * dy) / _feed * 60.0;
                }
            }

            public void MoveZ(double z)
            {
                if (_machine.ActiveTool == Tool.Laser && _machine.Profile.LaserZFromStart)
                {
                    MoveZFromStart(z);
                    return;
                }
                EmitPendingFeed(rapid: false);
                double shift = _machine.ActiveTool == Tool.Spindle ? _machine.Profile.SpindleZShift : 0;
                double output = shift == 0 ? z : Math.Round(z + shift, 4);
                _machine.Emit(_machine.Profile.MoveZCommand, ("z", output.ToString(CultureInfo.InvariantCulture)));
                WaitForMoves();
                if (_feed > 0) _machine.Statistics.EstimatedSeconds += Math.Abs(z - Z) / _feed * 60.0;
                _machine.Statistics.AddZ(output);
                Z = z;
            }

            /// <summary>
            /// Relative to the current height, with G0: a G1 move would burn a dot with the laser power set last.
            /// Calculated with rounded heights so that rounding errors do not add up.
            /// </summary>
            private void MoveZFromStart(double z)
            {
                z = Math.Round(z, 2);
                double step = Math.Round(z - Z, 2);
                if (step == 0) return;
                EmitPendingFeed(rapid: true);
                _machine.Emit("G91\nG0 Z{z}\nG90", ("z", step.ToString("0.00", CultureInfo.InvariantCulture)));
                WaitForMoves();
                // As after every travel move: state the power again in the next working move.
                _emittedS = null;
                if (_feed > 0) _machine.Statistics.EstimatedSeconds += Math.Abs(step) / _feed * 60.0;
                _machine.Statistics.AddZ(z);
                Z = z;
            }

            public void HomeXY()
            {
                _machine.Emit(_machine.Profile.HomeXYCommand);
                Position = _requested = default;
                _emittedX = _emittedY = null;
            }

            public void HomeZ()
            {
                if (Z < _machine.Profile.SafeZ)
                    MoveZ(_machine.Profile.SafeZ);
                _machine.Emit(_machine.Profile.HomeZCommand);
                Z = 0;
            }

            public void Dwell(int milliseconds)
            {
                if (Compact && milliseconds <= 0) return;
                _machine.Emit(_machine.Profile.DwellCommand, ("ms", Integer(milliseconds)),
                    ("sec", (milliseconds / 1000.0).ToString("0.###", CultureInfo.InvariantCulture)));
                _machine.Statistics.EstimatedSeconds += milliseconds / 1000.0;
            }

            public void WaitForMoves() => _machine.Emit(_machine.Profile.WaitForMovesCommand);

            public void DisableMotors()
            {
                _machine.SwitchExhaustOff();
                _machine.Emit(_machine.Profile.EndCommands);
            }
        }

        private sealed class GCodeLaser : ILaser
        {
            private readonly GCodeMachine _machine;

            public GCodeLaser(GCodeMachine machine)
            {
                _machine = machine;
            }

            public void Begin(bool constantPower)
            {
                _machine._laserOn = false;
                var p = _machine.Profile;
                _machine.Emit(constantPower ? p.LaserConstantModeCommand : p.LaserDynamicModeCommand);
            }

            public void End()
            {
                if (_machine.Profile.LaserPowerOnMoves) _machine.Emit(_machine.Profile.LaserOffCommand);
                _machine._laserOn = false;
            }

            public void On()
            {
                _machine._laserOn = true;
                if (_machine.Profile.LaserPowerOnMoves) return;
                _machine.Motion.WaitForMoves();
                _machine.Emit(_machine.Profile.LaserOnCommand,
                    ("s", Integer(_machine.Profile.EffectiveLaserPower())),
                    ("pct", Integer(_machine.LaserPowerPercent)));
                if (_machine.Profile.LaserOnDelayMs > 0)
                    _machine.Motion.Dwell(_machine.Profile.LaserOnDelayMs);
            }

            public void Off()
            {
                _machine._laserOn = false;
                if (_machine.Profile.LaserPowerOnMoves) return;
                _machine.Motion.WaitForMoves();
                _machine.Emit(_machine.Profile.LaserOffCommand);
                if (_machine.Profile.LaserOffDelayMs > 0)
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
                if (_machine.Profile.SpindleDisabled || string.IsNullOrWhiteSpace(_machine.Profile.SpindleOnCommand)) return;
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
