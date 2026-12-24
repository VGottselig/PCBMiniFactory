using PCBMiniFactory.Core;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace PCBMiniFactory.Machine
{
    // Verbindung zum Gerät, getrennt vom Erzeugen des G-Codes (IMachine). Jedes Gerät setzt nur die Schnittstellen um,
    // die es kann; die Oberfläche fragt mit „connection is IBedCamera camera“ danach.

    public enum ConnectionProblem
    {
        Failed,

        /// <summary>Das Gerät antwortet nicht.</summary>
        Unreachable,

        /// <summary>Eine andere Verbindung hält das Gerät; später erneut versuchen.</summary>
        Busy,

        /// <summary>Schlüssel oder Token fehlt oder wird abgelehnt.</summary>
        AccessDenied,

        /// <summary>Das Gerät ist verbunden, kann das aber gerade nicht: nicht referenziert, arbeitet, falscher Kopf.</summary>
        NotReady,
    }

    /// <summary>Fehler bei der Verbindung zu einem Gerät, mit einer Meldung für den Anwender.</summary>
    public class MachineConnectionException : Exception
    {
        public MachineConnectionException(string message, Exception inner = null) : base(message, inner) { }

        public ConnectionProblem Problem { get; init; }
    }

    public enum MachineState
    {
        /// <summary>Das Gerät meldet keinen Zustand (z. B. sm2uploader).</summary>
        Unknown,
        NotReady,
        Idle,
        Running,
        Paused,
    }

    public readonly record struct MachinePosition(double X, double Y, double Z);

    /// <param name="Name">z. B. „OctoPrint 1.10.2“ oder „Snapmaker 2.0 A350“.</param>
    public sealed record MachineInfo(string Name, Uri Address)
    {
        /// <summary>Arbeitsbereich in Maschinenkoordinaten; null, wenn er nicht bekannt ist.</summary>
        public Bounds2D? WorkArea { get; init; }
    }

    /// <summary>Momentaufnahme. Was ein Gerät nicht meldet, ist null.</summary>
    public sealed record MachineStatus(MachineState State, string Text)
    {
        /// <summary>Position in Werkstückkoordinaten, wie im G-Code.</summary>
        public MachinePosition? Position { get; init; }

        /// <summary>Position in Maschinenkoordinaten, unabhängig vom gesetzten Nullpunkt.</summary>
        public MachinePosition? MachinePosition { get; init; }

        public bool? Homed { get; init; }

        /// <summary>Zuletzt bearbeitete Zeile des laufenden Auftrags.</summary>
        public int? CurrentLine { get; init; }

        public int? TotalLines { get; init; }

        public TimeSpan? Remaining { get; init; }
    }

    /// <summary>Verbindung zu einem Gerät. Bleibt bestehen bis zum Trennen; Dispose trennt ebenfalls.</summary>
    public interface IMachineConnection : IAsyncDisposable
    {
        bool IsConnected { get; }

        Task<MachineInfo> ConnectAsync(CancellationToken cancel = default);

        /// <summary>Gibt das Gerät für andere frei. Ohne Verbindung passiert nichts.</summary>
        Task DisconnectAsync(CancellationToken cancel = default);

        Task<MachineStatus> GetStatusAsync(CancellationToken cancel = default);
    }

    public sealed record JobFile(string Name, string Content, Tool Tool);

    public enum UploadMode
    {
        /// <summary>Nur ablegen.</summary>
        Store,

        /// <summary>Ablegen und als nächsten Auftrag auswählen; danach startet <see cref="IJobControl.StartAsync"/>.</summary>
        Select,

        /// <summary>Ablegen, auswählen und sofort starten.</summary>
        Start,
    }

    /// <param name="Name">Der Name, unter dem das Gerät die Datei abgelegt hat.</param>
    /// <param name="NotOnPrinter">Die Datei liegt nur bei einem Zwischenserver (sm2uploader), nicht auf dem Gerät.</param>
    public sealed record JobUpload(string Name, bool NotOnPrinter);

    public interface IJobControl
    {
        Task<JobUpload> UploadAsync(JobFile file, UploadMode mode, CancellationToken cancel = default);

        /// <summary>Startet den ausgewählten Auftrag ohne Rückfrage am Gerät.</summary>
        Task StartAsync(CancellationToken cancel = default);

        Task PauseAsync(CancellationToken cancel = default);

        Task ResumeAsync(CancellationToken cancel = default);

        Task StopAsync(CancellationToken cancel = default);
    }

    /// <summary>Gerät, das seine kalibrierte Fokushöhe kennt.</summary>
    public interface IFocusSource
    {
        /// <summary>
        /// Maschinen-Z in mm, bei dem der Laser bei Materialstärke 0 scharf ist. Vor jedem Auftrag neu lesen, eine
        /// Kalibrierung ändert den Wert.
        /// </summary>
        Task<double> GetFocusAsync(CancellationToken cancel = default);

        /// <summary>
        /// Fährt auf Fokus + Materialstärke + Korrektur, unabhängig vom Z-Nullpunkt. Bewegt die Maschine.
        /// </summary>
        /// <returns>Das angefahrene Maschinen-Z in mm.</returns>
        Task<double> MoveToFocusAsync(double materialThickness, double correction = 0, CancellationToken cancel = default);
    }

    /// <summary>Gerät, das mit montierter Spindel Aufträge aus der App ausführt.</summary>
    public interface ISpindleHead
    {
        /// <summary>
        /// Prüft, dass die Spindel montiert und das Gerät bereit ist, lädt den am Gerät gesetzten Nullpunkt und wartet, bis
        /// er verlässlich gemeldet wird. Bewegt nichts.
        /// </summary>
        Task<MachineStatus> ReadSpindleOriginAsync(CancellationToken cancel = default);
    }

    /// <summary>Gerät, das die Materialstärke selbst misst.</summary>
    public interface IThicknessProbe
    {
        /// <summary>Misst an diesem Punkt (Maschinenkoordinaten). Bewegt die Maschine.</summary>
        /// <returns>Materialstärke in mm.</returns>
        Task<double> MeasureThicknessAsync(Point2D point, CancellationToken cancel = default);

        /// <summary>Hier kann gemessen werden, in Maschinenkoordinaten; null, solange das nicht bekannt ist.</summary>
        Bounds2D? ProbeArea { get; }
    }

    public sealed record EnclosureStatus(bool Light, bool Fan);

    /// <summary>Gerät mit Gehäuse, dessen Licht und Lüfter sich schalten lassen. Bewegt nichts.</summary>
    public interface IEnclosure
    {
        /// <summary>null, wenn kein Gehäuse angeschlossen ist.</summary>
        Task<EnclosureStatus> GetEnclosureAsync(CancellationToken cancel = default);

        Task SetLightAsync(bool on, CancellationToken cancel = default);

        Task SetFanAsync(bool on, CancellationToken cancel = default);
    }

    /// <param name="Mapping">Umrechnung zwischen Bildpunkten und Bett in Maschinenkoordinaten.</param>
    public sealed record BedPhoto(byte[] Jpeg, BedMapping Mapping);

    /// <summary>Gerät mit Kamera über dem Bett.</summary>
    public interface IBedCamera
    {
        /// <summary>Fährt zur Aufnahmeposition und macht ein Foto. Bewegt die Maschine.</summary>
        /// <param name="materialThickness">
        /// mm. Um so viel höher steht die Kamera, damit die Umrechnung an der Oberfläche des Materials stimmt statt am Bett.
        /// </param>
        Task<BedPhoto> TakePhotoAsync(double materialThickness = 0, CancellationToken cancel = default);
    }

    /// <summary>Gerät, dessen Kamera für mehr Details näher an eine Stelle heranfahren kann.</summary>
    public interface IDetailCamera
    {
        /// <summary>Fährt mit der Kamera dicht über den Punkt und macht ein Foto. Bewegt die Maschine.</summary>
        /// <param name="point">Bildmitte in Maschinenkoordinaten; am Rand des Betts rückt sie so weit wie nötig nach innen.</param>
        /// <param name="materialThickness">mm; gleicher Abstand zur Oberfläche bei jedem Material.</param>
        Task<BedPhoto> TakeDetailPhotoAsync(Point2D point, double materialThickness = 0, CancellationToken cancel = default);

        /// <summary>Wählbarer Bereich und Ausschnitt der Fotos. Liest nur, bewegt nichts.</summary>
        Task<DetailView> GetDetailViewAsync(CancellationToken cancel = default);
    }
}
