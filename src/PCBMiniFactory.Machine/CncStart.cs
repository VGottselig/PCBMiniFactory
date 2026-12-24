using PCBMiniFactory.Core;
using System;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace PCBMiniFactory.Machine
{
    /// <summary>Worauf die Werkzeugspitze stand, als der Z-Nullpunkt gesetzt wurde.</summary>
    public enum SpindleZero
    {
        /// <summary>Auf der Unterlage, wie in gespeicherten Dateien.</summary>
        Base,

        /// <summary>Oben auf dem Material.</summary>
        Surface,
    }

    /// <summary>Was vor dem Start angezeigt wird. Beim Lesen bewegt sich nichts.</summary>
    /// <param name="Origin">Nullpunkt des Werkstücks in Maschinenkoordinaten.</param>
    /// <param name="Area">Fläche des Auftrags in Maschinenkoordinaten.</param>
    /// <param name="OutsideBed">Der Auftrag ragt über den Arbeitsbereich hinaus.</param>
    public sealed record CncStartCheck(MachinePosition Origin, Bounds2D Area, bool OutsideBed);

    /// <summary>
    /// Startet einen Bohr- oder Fräsauftrag ohne Dateiauswahl am Touchscreen. Den Nullpunkt setzt der Nutzer vorher am Gerät,
    /// Z nach jedem Werkzeugwechsel neu: Jedes Werkzeug steckt anders tief, die App kann das nicht messen.
    /// </summary>
    public static class CncStart
    {
        /// <summary>So hoch bleibt die Werkzeugspitze beim Luftlauf mindestens über dem Material, in mm.</summary>
        public const double AirClearance = 5;

        private const double Tolerance = 0.05;

        /// <summary>Prüft, ob gestartet werden kann, und rechnet die Lage aus. Bewegt nichts.</summary>
        public static async Task<CncStartCheck> CheckAsync(IMachineConnection connection, GCodeStatistics job, Bounds2D? workArea = null,
            CancellationToken cancel = default)
        {
            if (double.IsNaN(job.MinX) || double.IsNaN(job.MinY) || double.IsNaN(job.MinZ)) throw LaserStart.NotReady("Der Auftrag enthält keine Bahnen.");
            var status = await Capable(connection).ReadSpindleOriginAsync(cancel);
            LaserStart.RequireReady(status);
            var origin = OriginOf(status);
            // Nach Home meldet das Gerät ohne gesetzten Nullpunkt überall 0. Z 0 liegt dann unter der Auflage.
            if (Math.Abs(origin.Z) < Tolerance)
                throw LaserStart.NotReady("Am Gerät ist kein Z-Nullpunkt gesetzt. Bitte am Touchscreen mit dem montierten Werkzeug einmessen.");
            var area = new Bounds2D(job.MinX + origin.X, job.MinY + origin.Y, job.MaxX + origin.X, job.MaxY + origin.Y);
            const double e = 0.01;
            bool outside = workArea is Bounds2D bed
                && (area.MinX < bed.MinX - e || area.MinY < bed.MinY - e || area.MaxX > bed.MaxX + e || area.MaxY > bed.MaxY + e);
            return new CncStartCheck(origin, area, outside);
        }

        /// <summary>
        /// Profil für einen Auftrag, den die App selbst startet.
        /// </summary>
        /// <param name="thickness">Höhe der Materialoberfläche über der Unterlage in mm.</param>
        /// <param name="job">Kennzahlen des unveränderten Auftrags, Z ab der Unterlage.</param>
        /// <param name="airRun">Spindel aus, und alles so weit höher, dass nichts das Material berührt.</param>
        public static MachineProfile ProfileFor(MachineProfile profile, SpindleZero zero, double thickness, GCodeStatistics job, bool airRun)
        {
            if (!double.IsFinite(thickness) || thickness < 0) throw LaserStart.NotReady("Die Materialstärke fehlt. Bitte rechts eintragen.");
            double shift = zero == SpindleZero.Surface ? -thickness : 0;
            if (airRun) shift += Math.Max(0, thickness - job.MinZ) + AirClearance;
            return profile with { SpindleZShift = shift, SpindleDisabled = airRun };
        }

        /// <summary>
        /// Lädt hoch und startet. Ab hier bewegt sich die Maschine, beim echten Auftrag läuft die Spindel. Hat sich der
        /// Nullpunkt seit der Abfrage geändert, wird nicht gestartet.
        /// </summary>
        public static async Task RunAsync(IMachineConnection connection, string name, GCodeFile file, CncStartCheck confirmed, bool airRun,
            Action<string> progress = null, CancellationToken cancel = default)
        {
            Capable(connection);
            var jobs = (IJobControl)connection;
            if (confirmed.OutsideBed) throw LaserStart.NotReady("Der Auftrag ragt über das Bett hinaus. Es wurde nichts gestartet.");
            if (airRun && file.Lines.Any(TurnsSpindleOn))
                throw LaserStart.NotReady("Die Datei schaltet die Spindel ein, ein Luftlauf ist damit nicht möglich. Bitte die Startbefehle der Spindel im Maschinenprofil prüfen.");
            if (!(confirmed.Origin.Z + file.Statistics.MinZ > 0))
                throw LaserStart.NotReady("Der Auftrag würde tiefer fahren, als die Maschine kann. Bitte den Z-Nullpunkt prüfen. Es wurde nichts gestartet.");

            RequireOrigin(await connection.GetStatusAsync(cancel), confirmed);
            progress?.Invoke("Lade " + name + " hoch …");
            await jobs.UploadAsync(new JobFile(name, file.ToText(), Tool.Spindle), UploadMode.Select, cancel);
            // In der Zwischenzeit könnte jemand am Gerät etwas getan haben.
            RequireOrigin(await connection.GetStatusAsync(cancel), confirmed);
            progress?.Invoke("Starte " + name + " …");
            await jobs.StartAsync(cancel);
        }

        /// <summary>Steht der Z-Nullpunkt noch wie beim vorigen Werkzeug? Dann wurde nach dem Wechsel wohl nicht eingemessen.</summary>
        public static bool LooksUnmeasured(CncStartCheck check, string tool, double? lastZeroZ, string lastTool) =>
            lastZeroZ is double z && lastTool != tool && Math.Abs(z - check.Origin.Z) < 0.005;

        private static bool TurnsSpindleOn(string line) => Regex.IsMatch(line.Split(';')[0], @"(^|\s)M0*[34](\D|$)", RegexOptions.IgnoreCase);

        private static MachinePosition OriginOf(MachineStatus status) =>
            status.Position is MachinePosition work && status.MachinePosition is MachinePosition machine
                ? new MachinePosition(machine.X - work.X, machine.Y - work.Y, machine.Z - work.Z)
                : throw LaserStart.NotReady("Das Gerät meldet seine Position nicht.");

        private static void RequireOrigin(MachineStatus status, CncStartCheck confirmed)
        {
            LaserStart.RequireReady(status);
            var (now, then) = (OriginOf(status), confirmed.Origin);
            if (Math.Abs(now.X - then.X) > Tolerance || Math.Abs(now.Y - then.Y) > Tolerance || Math.Abs(now.Z - then.Z) > Tolerance)
                throw LaserStart.NotReady("Der Nullpunkt hat sich seit der Abfrage geändert. Es wurde nichts gestartet, bitte noch einmal starten.");
        }

        private static ISpindleHead Capable(IMachineConnection connection) =>
            connection is IJobControl && connection is ISpindleHead spindle
                ? spindle
                : throw LaserStart.NotReady("Dieses Gerät lässt sich nicht direkt aus der App starten.");
    }
}
