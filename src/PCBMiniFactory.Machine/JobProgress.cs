using PCBMiniFactory.Core;
using System;
using System.Collections.Generic;

namespace PCBMiniFactory.Machine
{
    /// <summary>
    /// Wie weit ein aus der App gestarteter Auftrag ist, gezählt in den Bewegungen der Vorschau. Das Gerät meldet die zuletzt
    /// gelesene Zeile und eilt damit dem Kopf voraus; wo er wirklich ist, zeigt seine Position.
    /// </summary>
    public sealed class JobProgress
    {
        /// <summary>So nah muss der Kopf an einer Bewegung stehen, damit sie als die laufende gilt, in mm.</summary>
        private const double Near = 1;

        /// <summary>So viele Bewegungen vor der gelesenen Zeile wird der Kopf gesucht.</summary>
        private const int LookBack = 500;

        private readonly int[] _lines;
        private readonly int _lineCount;
        private MachineStatus _seen;
        private int _line;
        private int _read;
        private int _idle;
        private bool _ran;

        /// <param name="file">Die gestartete Datei.</param>
        /// <param name="moves">Die Bewegungen desselben Jobs, wie die Vorschau sie zeigt.</param>
        public JobProgress(GCodeFile file, IReadOnlyList<SimulatedMove> moves)
        {
            Moves = moves ?? throw new ArgumentNullException(nameof(moves));
            _lineCount = file.Lines.Count;
            _lines = new int[moves.Count];
            // Durch Rundung könnten einzelne Bewegungen fehlen; dann anteilig zuordnen.
            for (int i = 0; i < _lines.Length; i++)
                _lines[i] = file.MoveLines.Count == 0 ? _lineCount
                    : file.MoveLines[(int)((long)i * file.MoveLines.Count / _lines.Length)];
        }

        public IReadOnlyList<SimulatedMove> Moves { get; }

        /// <summary>So viele Bewegungen sind ausgeführt, die laufende eingeschlossen.</summary>
        public int Done { get; private set; }

        /// <summary>Der Auftrag ist fertig oder abgebrochen, oder er ist nie angelaufen.</summary>
        public bool Ended { get; private set; }

        /// <summary>Wertet einen neuen Status aus. null (gerade keine Verbindung) ändert nichts.</summary>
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
            // Direkt nach dem Start meldet das Gerät noch kurz „bereit“.
            if (++_idle < (_ran ? 2 : 20)) return;
            Ended = true;
            // Alles gelesen: fertig. Sonst abgebrochen, dann bleibt stehen, wie weit der Kopf kam.
            if (_read == _lines.Length || !_ran) Done = _lines.Length;
        }

        private void Advance(MachineStatus status)
        {
            if (status.CurrentLine is not int line || status.TotalLines is not int total) return;
            // Zählt das Gerät den Dateikopf nicht mit, verschiebt sich die Zeile. Mehr Unterschied: Das ist ein anderer Auftrag.
            int shift = _lineCount - total;
            if (shift < -2 || shift > (_lines.Length > 0 ? _lines[0] : 0)) return;
            // Rückwärts geht es nie: Die Meldung davor stammte noch vom vorigen Auftrag.
            if (line < _line) Done = 0;
            _line = line;
            _read = CountUpTo(line + shift);
            Done = Math.Max(Done, status.Position is MachinePosition p ? AtHead(new Point2D(p.X, p.Y)) : _read);
        }

        /// <summary>Bewegungen, deren Befehl bis zu dieser Zeile steht.</summary>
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

        /// <summary>Die gelesene Bewegung, auf der der Kopf steht; bei gleichem Abstand die späteste.</summary>
        private int AtHead(Point2D head)
        {
            int found = _read;
            double nearest = Near;
            for (int i = _read - 1; i >= Math.Max(0, _read - LookBack); i--)
            {
                double distance = Distance(head, Moves[i].From, Moves[i].To);
                // Etwas Spiel für die gerundeten Koordinaten.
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
