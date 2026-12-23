using PCBMiniFactory.Core;
using System;

namespace PCBMiniFactory.Machine
{
    /// <summary>
    /// Merkt sich, wo der X/Y-Nullpunkt des Werkstücks auf dem Bett liegt. Direkt nach G53/G54 passen Position und
    /// Nullpunkt im Status bis zu 3 s nicht zusammen; ein neuer Wert gilt deshalb erst, wenn er sich mehrmals wiederholt.
    /// </summary>
    public sealed class OriginTracker
    {
        /// <summary>So oft nacheinander muss derselbe Wert kommen, bei einer Abfrage je Sekunde also über gut 4 s.</summary>
        public const int Repeats = 5;

        private const double Tolerance = 0.02;
        private Point2D _candidate;
        private int _count;

        /// <summary>Nullpunkt des Werkstücks in Maschinenkoordinaten; null, solange er nicht sicher bekannt ist.</summary>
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

        /// <summary>Vergisst den Wert, z. B. nach einer Fahrt in Maschinenkoordinaten.</summary>
        public void Reset()
        {
            Origin = null;
            _count = 0;
        }
    }
}