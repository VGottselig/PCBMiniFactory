using PCBMiniFactory.Core;
using System.Collections.Generic;

namespace PCBMiniFactory.Machine
{
    /// <summary>Eine Bewegung der simulierten Maschine, in Maschinenkoordinaten mit Werkzeugversatz.</summary>
    public sealed record SimulatedMove(Point2D From, Point2D To, double Z, bool LaserOn, bool SpindleOn, Tool Tool, int Feed, bool Rapid = false);

    /// <summary>Zeichnet alle Bewegungen und Schaltzustände auf, ohne G-Code zu erzeugen. Für Tests und Vorschau.</summary>
    public sealed class SimulatedMachine : IMachine
    {
        private readonly List<SimulatedMove> _moves = new List<SimulatedMove>();
        private readonly SimMotion _motion;
        private readonly SimLaser _laser;
        private readonly SimSpindle _spindle;

        public SimulatedMachine(MachineProfile profile = null)
        {
            Profile = profile ?? MachineProfile.Default;
            _motion = new SimMotion(this);
            _laser = new SimLaser();
            _spindle = new SimSpindle();
        }

        public MachineProfile Profile { get; }

        public IMotion Motion => _motion;

        public ILaser Laser => _laser;

        public ISpindle Spindle => _spindle;

        public Tool ActiveTool { get; private set; }

        public IReadOnlyList<SimulatedMove> Moves => _moves;

        public bool LaserIsOn => _laser.IsOn;

        public bool SpindleIsOn => _spindle.IsOn;

        public bool MotorsDisabled => _motion.Disabled;

        public void SelectTool(Tool tool) => ActiveTool = tool;

        private sealed class SimMotion : IMotion
        {
            private readonly SimulatedMachine _machine;
            private int _feed;

            public SimMotion(SimulatedMachine machine)
            {
                _machine = machine;
            }

            public Point2D Position { get; private set; }

            public double Z { get; private set; }

            public bool Disabled { get; private set; }

            public void Initialize() => Disabled = false;

            public void SetFeed(int mmPerMinute) => _feed = mmPerMinute;

            public void MoveTo(Point2D target) => Record(target, false);

            public void RapidTo(Point2D target) => Record(target, true);

            private void Record(Point2D target, bool rapid)
            {
                if (target == Position) return;
                Point2D offset = _machine.Profile.OffsetFor(_machine.ActiveTool);
                var from = new Point2D(Position.X + offset.X, Position.Y + offset.Y);
                var to = new Point2D(target.X + offset.X, target.Y + offset.Y);
                _machine._moves.Add(new SimulatedMove(from, to, Z, _machine.LaserIsOn, _machine.SpindleIsOn, _machine.ActiveTool, _feed, rapid));
                Position = target;
            }

            public void MoveZ(double z) => Z = z;

            public void HomeXY() => Position = default;

            public void HomeZ() => Z = 0;

            public void Dwell(int milliseconds) { }

            public void WaitForMoves() { }

            public void DisableMotors() => Disabled = true;
        }

        private sealed class SimLaser : ILaser
        {
            public bool IsOn { get; private set; }

            public void Begin(bool constantPower) => IsOn = false;

            public void End() => IsOn = false;

            public void On() => IsOn = true;

            public void Off() => IsOn = false;
        }

        private sealed class SimSpindle : ISpindle
        {
            public bool IsOn { get; private set; }

            public void Start() => IsOn = true;

            public void Stop() => IsOn = false;
        }
    }
}
