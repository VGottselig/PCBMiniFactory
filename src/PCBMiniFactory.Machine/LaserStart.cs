using PCBMiniFactory.Core;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace PCBMiniFactory.Machine
{
    /// <summary>Was vor dem Start angezeigt wird. Beim Lesen bewegt sich nichts.</summary>
    /// <param name="Focus">Fokus bei Materialstärke 0, vom Gerät gelesen.</param>
    /// <param name="TargetZ">Maschinen-Z, auf das der Kopf vor dem Start fährt.</param>
    /// <param name="Area">Fläche des Auftrags in Maschinenkoordinaten.</param>
    /// <param name="OutsideBed">Der Auftrag ragt über den Arbeitsbereich hinaus.</param>
    public sealed record LaserStartCheck(double Focus, double TargetZ, Bounds2D Area, bool OutsideBed);

    /// <summary>
    /// Startet einen Laserauftrag bei bekannter Materialstärke ohne den Ablauf am Touchscreen: Fokus anfahren, Höhe
    /// prüfen, hochladen, starten. Der G-Code dazu entsteht mit <see cref="MachineProfile.ForDirectStart"/>.
    /// </summary>
    public static class LaserStart
    {
        /// <summary>So weit darf die gemeldete Höhe vom Ziel abweichen, in mm.</summary>
        public const double ZTolerance = 0.1;

        /// <summary>Prüft, ob gestartet werden kann, und rechnet Höhe und Lage aus. Bewegt nichts.</summary>
        public static async Task<LaserStartCheck> CheckAsync(IMachineConnection connection, GCodeStatistics job, double materialThickness,
            double correction, Bounds2D? workArea = null, CancellationToken cancel = default)
        {
            RequireThickness(materialThickness);
            var focusSource = Capable(connection);
            var status = await connection.GetStatusAsync(cancel);
            RequireReady(status);
            double focus = await focusSource.GetFocusAsync(cancel);
            if (status.Position is not MachinePosition work || status.MachinePosition is not MachinePosition machine)
                throw NotReady("Das Gerät meldet seine Position nicht.");
            if (double.IsNaN(job.MinX) || double.IsNaN(job.MinY)) throw NotReady("Der Auftrag enthält keine Bahnen.");
            double dx = machine.X - work.X, dy = machine.Y - work.Y;
            var area = new Bounds2D(job.MinX + dx, job.MinY + dy, job.MaxX + dx, job.MaxY + dy);
            const double e = 0.01;
            bool outside = workArea is Bounds2D bed
                && (area.MinX < bed.MinX - e || area.MinY < bed.MinY - e || area.MaxX > bed.MaxX + e || area.MaxY > bed.MaxY + e);
            return new LaserStartCheck(focus, focus + materialThickness + correction, area, outside);
        }

        /// <summary>
        /// Bewegt die Maschine und schaltet den Laser ein. Erreicht der Kopf die Fokushöhe nicht, wird weder hochgeladen
        /// noch gestartet.
        /// </summary>
        /// <param name="poll">Abstand der Statusabfragen, sonst 0,5 s.</param>
        /// <param name="timeout">Längste Wartezeit auf die Höhe, sonst 40 s.</param>
        public static async Task RunAsync(IMachineConnection connection, JobFile file, double materialThickness, double correction,
            Action<string> progress = null, TimeSpan? poll = null, TimeSpan? timeout = null, CancellationToken cancel = default)
        {
            if (file.Tool != Tool.Laser) throw new ArgumentException("Direkt starten geht nur mit dem Laser.", nameof(file));
            RequireThickness(materialThickness);
            var focusSource = Capable(connection);
            var jobs = (IJobControl)connection;

            progress?.Invoke("Fahre auf Fokushöhe …");
            double z = await focusSource.MoveToFocusAsync(materialThickness, correction, cancel);
            await WaitForHeight(connection, z, poll ?? TimeSpan.FromSeconds(0.5), timeout ?? TimeSpan.FromSeconds(40), cancel);

            progress?.Invoke("Lade " + file.Name + " hoch …");
            await jobs.UploadAsync(file, UploadMode.Select, cancel);
            // In der Zwischenzeit könnte jemand am Gerät etwas getan haben.
            var status = await connection.GetStatusAsync(cancel);
            RequireReady(status);
            RequireHeight(status, z);

            progress?.Invoke("Starte " + file.Name + " …");
            await jobs.StartAsync(cancel);
        }

        /// <summary>
        /// Wartet auf das Ende eines gestarteten Auftrags. Kurze Aussetzer der Verbindung stören nicht.
        /// </summary>
        /// <returns>false, wenn er vorher abgebrochen wurde.</returns>
        public static async Task<bool> WaitUntilDoneAsync(IMachineConnection connection, Action<MachineStatus> progress = null, TimeSpan? poll = null,
            CancellationToken cancel = default)
        {
            bool ran = false;
            MachineStatus last = null;
            for (int idle = 0, failures = 0; ;)
            {
                await Task.Delay(poll ?? TimeSpan.FromSeconds(1), cancel);
                MachineStatus status;
                try
                {
                    status = await connection.GetStatusAsync(cancel);
                    failures = 0;
                }
                catch (MachineConnectionException) when (++failures < 15)
                {
                    continue;
                }
                if (status.State is MachineState.Running or MachineState.Paused)
                {
                    (ran, last, idle) = (true, status, 0);
                    progress?.Invoke(status);
                    continue;
                }
                if (status.State != MachineState.Idle) { idle = 0; continue; }
                // Direkt nach dem Start meldet das Gerät noch kurz „bereit“.
                if (++idle < (ran ? 2 : 20)) continue;
                return ran && !(last.CurrentLine < last.TotalLines);
            }
        }

        /// <summary>
        /// Wartet, bis das Gerät die Höhe zweimal nacheinander meldet. Direkt nach G53/G54 passen Position und Nullpunkt im
        /// Status bis zu 3 s nicht zusammen, ein einzelner Treffer könnte Zufall sein.
        /// </summary>
        private static async Task WaitForHeight(IMachineConnection connection, double z, TimeSpan poll, TimeSpan timeout, CancellationToken cancel)
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            for (int hits = 0; ;)
            {
                await Task.Delay(poll, cancel);
                var status = await connection.GetStatusAsync(cancel);
                hits = status.State == MachineState.Idle && AtHeight(status, z) ? hits + 1 : 0;
                if (hits >= 2) return;
                if (watch.Elapsed > timeout) RequireHeight(status, z);
                if (watch.Elapsed > timeout) throw NotReady("Das Gerät ist nach der Fahrt auf Fokushöhe nicht bereit (" + status.Text + "). Es wurde nichts gestartet.");
            }
        }

        private static bool AtHeight(MachineStatus status, double z) =>
            status.MachinePosition is MachinePosition p && Math.Abs(p.Z - z) <= ZTolerance;

        private static void RequireHeight(MachineStatus status, double z)
        {
            if (AtHeight(status, z)) return;
            var de = System.Globalization.CultureInfo.GetCultureInfo("de-DE");
            throw NotReady("Der Kopf steht nicht auf der Fokushöhe: Soll " + z.ToString("0.0#", de) + " mm, gemeldet "
                + (status.MachinePosition is MachinePosition p ? p.Z.ToString("0.0#", de) + " mm" : "nichts") + ". Es wurde nichts gestartet.");
        }

        private static void RequireReady(MachineStatus status)
        {
            if (status.State != MachineState.Idle) throw NotReady("Das Gerät ist nicht bereit (" + status.Text + ").");
            if (status.Homed != true) throw NotReady("Das Gerät ist nicht referenziert. Bitte zuerst Home ausführen.");
        }

        private static void RequireThickness(double thickness)
        {
            if (!double.IsFinite(thickness) || thickness <= 0)
                throw NotReady("Die Materialstärke fehlt. Bitte unter „Motiv und Lage“ eintragen.");
        }

        private static IFocusSource Capable(IMachineConnection connection) =>
            connection is IJobControl && connection is IFocusSource focus
                ? focus
                : throw NotReady("Dieses Gerät lässt sich nicht direkt aus der App starten.");

        private static MachineConnectionException NotReady(string message) => new MachineConnectionException(message) { Problem = ConnectionProblem.NotReady };
    }
}
