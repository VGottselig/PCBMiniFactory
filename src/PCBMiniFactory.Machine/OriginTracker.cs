using PCBMiniFactory.Core;
using System;

namespace PCBMiniFactory.Machine
{
    /// <summary>
    /// Remembers where the X/Y work origin lies on the bed. Right after G53/G54, position and origin in the
    /// status can disagree for up to 3 s; a new value therefore only counts once it has been repeated several times.
    /// </summary>
    public sealed class OriginTracker
    {
        /// <summary>The same value has to come this many times in a row; with one query per second that is a good 4 s.</summary>
        public const int Repeats = 5;

        private const double Tolerance = 0.02;
        private Point2D _candidate;
        private int _count;

        /// <summary>Work origin in machine coordinates; null while it is not known for certain.</summary>
        public Point2D? Origin { get; private set; }

        public void Update(MachineStatus status)
        {
            if (status is not { Homed: not false, Position: MachinePosition work, MachinePosition: MachinePosition machine })
            {
                _count = 0;
                return;
            }
            var origin = new Point2D(machine.X - work.X, machine.Y - work.Y);
            bool same = _count > 0 && Math.Abs(origin.X - _candidate.X) <= Tolerance && Math.Abs(origin.Y - _candidate.Y) <= Tolerance;
            if (!same) _candidate = origin;
            _count = same ? _count + 1 : 1;
            if (_count >= Repeats) Origin = _candidate;
        }

        /// <summary>Forgets the value, e.g. after a move in machine coordinates.</summary>
        public void Reset()
        {
            Origin = null;
            _count = 0;
        }
    }
}