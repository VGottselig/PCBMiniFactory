using PCBMiniFactory.Core;
using System;
using System.Collections.Generic;

namespace PCBMiniFactory.Machine
{
    /// <summary>
    /// How far a job started from the app has got, counted in the moves of the preview. The device reports the line it read
    /// last and is therefore ahead of the head; where the head really is shows in its position.
    /// </summary>
    public sealed class JobProgress
    {
        /// <summary>The head must be this close to a move for it to count as the current one, in mm.</summary>
        private const double Near = 1;

        /// <summary>The head is looked for this many moves before the line read.</summary>
        private const int LookBack = 500;

        private readonly int[] _lines;
        private readonly int _lineCount;
        private MachineStatus _seen;
        private int _line;
        private int _read;
        private int _idle;
        private bool _ran;

        /// <param name="file">The started file.</param>
        /// <param name="moves">The moves of the same job as shown in the preview.</param>
        public JobProgress(GCodeFile file, IReadOnlyList<SimulatedMove> moves)
        {
            Moves = moves ?? throw new ArgumentNullException(nameof(moves));
            _lineCount = file.Lines.Count;
            _lines = new int[moves.Count];
            // Rounding could drop individual moves; then assign them proportionally.
            for (int i = 0; i < _lines.Length; i++)
                _lines[i] = file.MoveLines.Count == 0 ? _lineCount
                    : file.MoveLines[(int)((long)i * file.MoveLines.Count / _lines.Length)];
        }

        public IReadOnlyList<SimulatedMove> Moves { get; }

        /// <summary>This many moves have been executed, including the current one.</summary>
        public int Done { get; private set; }

        /// <summary>The job is finished or was cancelled, or it never started.</summary>
        public bool Ended { get; private set; }

        /// <summary>Evaluates a new status. null (no connection right now) changes nothing.</summary>
        public void Update(MachineStatus status)
        {
            if (Ended || status == null || ReferenceEquals(status, _seen)) return;
            _seen = status;
            if (status.State is MachineState.Running or MachineState.Paused)
            {
                (_ran, _idle) = (true, 0);
                Advance(status);
                return;
            }
            if (status.State != MachineState.Idle) { _idle = 0; return; }
            // Right after the start the device still reports "idle" for a moment.
            if (++_idle < (_ran ? 2 : 20)) return;
            Ended = true;
            // Everything read: finished. Otherwise cancelled; then it stays at how far the head got.
            if (_read == _lines.Length || !_ran) Done = _lines.Length;
        }

        private void Advance(MachineStatus status)
        {
            if (status.CurrentLine is not int line || status.TotalLines is not int total) return;
            // If the device does not count the file header, the line shifts. A larger difference means it is another job.
            int shift = _lineCount - total;
            if (shift < -2 || shift > (_lines.Length > 0 ? _lines[0] : 0)) return;
            // It never goes backwards: the earlier report was still from the previous job.
            if (line < _line) Done = 0;
            _line = line;
            _read = CountUpTo(line + shift);
            Done = Math.Max(Done, status.Position is MachinePosition p ? AtHead(new Point2D(p.X, p.Y)) : _read);
        }

        /// <summary>Moves whose command is at or before this line.</summary>
        private int CountUpTo(int line)
        {
            int low = 0, high = _lines.Length;
            while (low < high)
            {
                int middle = (low + high) / 2;
                if (_lines[middle] <= line) low = middle + 1;
                else high = middle;
            }
            return low;
        }

        /// <summary>The read move the head is on; at equal distance the latest one.</summary>
        private int AtHead(Point2D head)
        {
            int found = _read;
            double nearest = Near;
            for (int i = _read - 1; i >= Math.Max(0, _read - LookBack); i--)
            {
                double distance = Distance(head, Moves[i].From, Moves[i].To);
                // Some tolerance for the rounded coordinates.
                if (distance >= nearest - 0.02) continue;
                nearest = distance;
                found = i + 1;
            }
            return found;
        }

        private static double Distance(Point2D p, Point2D a, Point2D b)
        {
            double dx = b.X - a.X, dy = b.Y - a.Y, length = dx * dx + dy * dy;
            double t = length > 0 ? Math.Clamp(((p.X - a.X) * dx + (p.Y - a.Y) * dy) / length, 0, 1) : 0;
            double x = p.X - a.X - t * dx, y = p.Y - a.Y - t * dy;
            return Math.Sqrt(x * x + y * y);
        }
    }
}
