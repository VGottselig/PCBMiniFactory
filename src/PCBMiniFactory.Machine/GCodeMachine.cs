using PCBMiniFactory.Core;
using System;
using System.Globalization;
using System.Linq;

namespace PCBMiniFactory.Machine
{
    /// <summary>Kennzahlen eines erzeugten Programms, in Maschinenkoordinaten mit Werkzeugversatz.</summary>
    public sealed class GCodeStatistics
    {
        public double MinX { get; internal set; } = double.NaN;
        public double MaxX { get; internal set; } = double.NaN;
        public double MinY { get; internal set; } = double.NaN;
        public double MaxY { get; internal set; } = double.NaN;
        public double MinZ { get; internal set; } = double.NaN;
        public double MaxZ { get; internal set; } = double.NaN;

        /// <summary>Höchster Vorschub bei Arbeitsbewegungen.</summary>
        public int WorkFeed { get; internal set; }

        /// <summary>Höchster Vorschub bei Leerfahrten.</summary>
        public int JogFeed { get; internal set; }

        /// <summary>Grobe Laufzeit aus Weg, Vorschub und Wartezeiten, ohne Beschleunigung.</summary>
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

        public MachineProfile Profile { get; private set; }

        /// <summary>
        /// Ab jetzt gelten die Befehle und Werte dieses Profils, z. B. eine andere Laserleistung für den nächsten Job
        /// in einem gemeinsamen Programm. Position, Werkzeug und Statistik bleiben.
        /// </summary>
        public void ChangeProfile(MachineProfile profile) =>
            Profile = profile ?? throw new ArgumentNullException(nameof(profile));

        public IMotion Motion => _motion;

        public ILaser Laser { get; }

        public ISpindle Spindle { get; }

        public Tool ActiveTool { get; private set; }

        private bool _laserOn;

        // Gesetzt, solange der Abzug durch dieses Programm läuft.
        private string _exhaustOff = "";

        /// <summary>
        /// Schaltet den Abzug aus, sobald alle Bewegungen fertig sind, aber nur, wenn dieses Programm ihn eingeschaltet hat.
        /// Laserjobs tun das vor den Endbefehlen, für Bohren und Fräsen ruft es <see cref="GCodeFile"/> am Ende auf.
        /// </summary>
        internal void SwitchExhaustOff()
        {
            if (_exhaustOff.Length == 0) return;
            _motion.WaitForMoves();
            Emit(_exhaustOff);
            _exhaustOff = "";
        }

        public GCodeStatistics Statistics { get; } = new GCodeStatistics();

        /// <summary>Je Bewegung die Zahl der Zeilen bis einschließlich ihres Befehls, nur beim Sammeln in einem <see cref="GCodeBuffer"/>.</summary>
        internal System.Collections.Generic.List<int> MoveLines { get; } = new System.Collections.Generic.List<int>();

        /// <summary>Laserleistung in Prozent von 255, für den Platzhalter {pct}.</summary>
        public int LaserPowerPercent => (int)Math.Round(Profile.EffectiveLaserPower() * 100.0 / 255.0, MidpointRounding.AwayFromZero);

        public void SelectTool(Tool tool)
        {
            if (tool == ActiveTool) return;
            if (tool == Tool.Spindle && !Profile.HasSpindle)
                throw new InvalidOperationException("Die Maschine „" + Profile.Name + "“ hat keine Spindel. Bohren und Fräsen auf einer anderen Maschine oder von Hand.");
            ActiveTool = tool;
            if (tool == Tool.None) return;
            if (!string.IsNullOrWhiteSpace(Profile.ToolChangeCommand))
            {
                _motion.WaitForMoves();
                Emit(Profile.ToolChangeCommand, ("tool", ToolName(tool)));
            }
            Emit(Profile.StartCommandsFor(tool));
        }

        /// <summary>Setzt die Platzhalter ein und gibt jede nicht leere Zeile aus.</summary>
        private void Emit(string template, params (string Name, string Value)[] values)
        {
            foreach (var line in Render(template, values))
                _sink.Write(line);
        }

        /// <summary>Setzt Platzhalter in eine Vorlage ein. Leere Zeilen entfallen.</summary>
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

        // Knappe Schreibweise wie Luban: feste Nachkommastellen, z. B. 44.00.
        private string Number(double value)
        {
            if (!(Profile.CompactMoves && Profile.CoordinateDecimals is int fixedDecimals))
                return Math.Round(value, Decimals).ToString(CultureInfo.InvariantCulture);
            double rounded = Math.Round(value, fixedDecimals);
            if (rounded == 0) rounded = 0; // kein „-0.00“
            return rounded.ToString("F" + fixedDecimals.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
        }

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
            private int _feed;

            // Nur mit eigenem Vorschub für Leerfahrten: zuletzt ausgegebene Vorschübe, null = noch keiner.
            private int? _emittedWorkFeed;
            private int? _emittedRapidFeed;

            // Nur in knapper Schreibweise: zuletzt ausgegebene Werte, null = unbekannt, wird sicher ausgegeben.
            private string _emittedX;
            private string _emittedY;
            private string _emittedS;

            // Ungerundetes letztes Ziel, damit MoveLines dieselben Bewegungen zählt wie SimulatedMachine.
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
                // Gehäuse: leerer Befehl = die Maschine kann es nicht.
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
                // Mit eigenem Vorschub für G0 erst bei der nächsten Bewegung, dann steht fest, ob G0 oder G1.
                if (!SeparateRapidFeed)
                    _machine.Emit(_machine.Profile.FeedCommand, ("f", Integer(mmPerMinute)));
            }

            /// <summary>Gibt den gewählten Vorschub vor einer Bewegung aus, wenn er sich für diese Bewegungsart geändert hat.</summary>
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
                // Leistung an den Fahrbefehlen: Jede Arbeitsbewegung des Lasers trägt ihre Leistung, ohne Brennen 0.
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
            /// Knappe Schreibweise: X, Y und S entfallen, wenn sie dem zuletzt ausgegebenen Wert gleichen. Nach einer Leerfahrt
            /// wird die Leistung wieder ausgegeben, wie bei Luban.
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

            /// <summary>Entfernt ein Wort wie „X{x}“ samt Leerzeichen davor aus einer Vorlage.</summary>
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
            /// Relativ zur jetzigen Höhe, mit G0: Eine G1-Bewegung würde mit der zuletzt gesetzten Laserleistung einen Punkt
            /// einbrennen. Gerechnet wird mit gerundeten Höhen, damit sich keine Rundungsfehler summieren.
            /// </summary>
            private void MoveZFromStart(double z)
            {
                z = Math.Round(z, 2);
                double step = Math.Round(z - Z, 2);
                if (step == 0) return;
                EmitPendingFeed(rapid: true);
                _machine.Emit("G91\nG0 Z{z}\nG90", ("z", step.ToString("0.00", CultureInfo.InvariantCulture)));
                WaitForMoves();
                // Wie nach jeder Leerfahrt: Leistung in der nächsten Arbeitsbewegung wieder angeben.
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
