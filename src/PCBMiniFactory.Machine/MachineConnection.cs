using PCBMiniFactory.Core;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace PCBMiniFactory.Machine
{
    // Connection to the device, separate from generating the G-code (IMachine). Each device implements only the interfaces
    // it supports; the user interface asks with "connection is IBedCamera camera".

    public enum ConnectionProblem
    {
        Failed,

        /// <summary>The device does not answer.</summary>
        Unreachable,

        /// <summary>Another connection holds the device; try again later.</summary>
        Busy,

        /// <summary>Key or token is missing or rejected.</summary>
        AccessDenied,

        /// <summary>The device is connected but cannot do this right now: not homed, busy, wrong head.</summary>
        NotReady,
    }

    /// <summary>Error in the connection to a device, with a message for the user.</summary>
    public class MachineConnectionException : Exception
    {
        public MachineConnectionException(string message, Exception inner = null) : base(message, inner) { }

        public ConnectionProblem Problem { get; init; }
    }

    public enum MachineState
    {
        /// <summary>The device reports no state (e.g. sm2uploader).</summary>
        Unknown,
        NotReady,
        Idle,
        Running,
        Paused,
    }

    public readonly record struct MachinePosition(double X, double Y, double Z);

    /// <param name="Name">e.g. "OctoPrint 1.10.2" or "Snapmaker 2.0 A350".</param>
    public sealed record MachineInfo(string Name, Uri Address)
    {
        /// <summary>Work area in machine coordinates; null if unknown.</summary>
        public Bounds2D? WorkArea { get; init; }
    }

    /// <summary>Snapshot. Whatever a device does not report is null.</summary>
    public sealed record MachineStatus(MachineState State, string Text)
    {
        /// <summary>Position in work coordinates, as in the G-code.</summary>
        public MachinePosition? Position { get; init; }

        /// <summary>Position in machine coordinates, independent of the origin set.</summary>
        public MachinePosition? MachinePosition { get; init; }

        public bool? Homed { get; init; }

        /// <summary>Last processed line of the running job.</summary>
        public int? CurrentLine { get; init; }

        public int? TotalLines { get; init; }

        public TimeSpan? Remaining { get; init; }
    }

    /// <summary>Connection to a device. Lasts until disconnected; Dispose disconnects as well.</summary>
    public interface IMachineConnection : IAsyncDisposable
    {
        bool IsConnected { get; }

        Task<MachineInfo> ConnectAsync(CancellationToken cancel = default);

        /// <summary>Releases the device for others. Does nothing without a connection.</summary>
        Task DisconnectAsync(CancellationToken cancel = default);

        Task<MachineStatus> GetStatusAsync(CancellationToken cancel = default);
    }

    /// <summary>The device may ask on its own screen whether the app is allowed to connect.</summary>
    public interface IAccessRequest
    {
        /// <summary>
        /// true: <see cref="IMachineConnection.ConnectAsync"/> now waits for the user to confirm on the device. false: no longer.
        /// Not raised on the UI thread.
        /// </summary>
        event Action<bool> AwaitingConfirmation;
    }

    public sealed record JobFile(string Name, string Content, Tool Tool);

    public enum UploadMode
    {
        /// <summary>Only store the file.</summary>
        Store,

        /// <summary>Store and select as the next job; <see cref="IJobControl.StartAsync"/> starts it afterwards.</summary>
        Select,

        /// <summary>Store, select and start immediately.</summary>
        Start,
    }

    /// <param name="Name">The name under which the device stored the file.</param>
    /// <param name="NotOnPrinter">The file is only on an intermediate server (sm2uploader), not on the device.</param>
    public sealed record JobUpload(string Name, bool NotOnPrinter);

    public interface IJobControl
    {
        Task<JobUpload> UploadAsync(JobFile file, UploadMode mode, CancellationToken cancel = default);

        /// <summary>Starts the selected job without confirmation on the device.</summary>
        Task StartAsync(CancellationToken cancel = default);

        Task PauseAsync(CancellationToken cancel = default);

        Task ResumeAsync(CancellationToken cancel = default);

        Task StopAsync(CancellationToken cancel = default);
    }

    /// <summary>Device that knows its calibrated focus height.</summary>
    public interface IFocusSource
    {
        /// <summary>
        /// Machine Z in mm at which the laser is focused for material thickness 0. Read again before every job;
        /// a calibration changes the value.
        /// </summary>
        Task<double> GetFocusAsync(CancellationToken cancel = default);

        /// <summary>
        /// Moves to focus + material thickness + correction, independent of the Z origin. Moves the machine.
        /// </summary>
        /// <returns>The machine Z moved to, in mm.</returns>
        Task<double> MoveToFocusAsync(double materialThickness, double correction = 0, CancellationToken cancel = default);
    }

    /// <summary>Device that runs jobs from the app with the spindle mounted.</summary>
    public interface ISpindleHead
    {
        /// <summary>
        /// Checks that the spindle is mounted and the device is ready, loads the origin set on the device and waits until
        /// it is reported reliably. Moves nothing.
        /// </summary>
        Task<MachineStatus> ReadSpindleOriginAsync(CancellationToken cancel = default);
    }

    /// <summary>Device that measures the material thickness itself.</summary>
    public interface IThicknessProbe
    {
        /// <summary>Measures at this point (machine coordinates). Moves the machine.</summary>
        /// <returns>Material thickness in mm.</returns>
        Task<double> MeasureThicknessAsync(Point2D point, CancellationToken cancel = default);

        /// <summary>Where measuring is possible, in machine coordinates; null while unknown.</summary>
        Bounds2D? ProbeArea { get; }
    }

    public sealed record EnclosureStatus(bool Light, bool Fan);

    /// <summary>Device with an enclosure whose light and fan can be switched. Moves nothing.</summary>
    public interface IEnclosure
    {
        /// <summary>null if no enclosure is connected.</summary>
        Task<EnclosureStatus> GetEnclosureAsync(CancellationToken cancel = default);

        Task SetLightAsync(bool on, CancellationToken cancel = default);

        Task SetFanAsync(bool on, CancellationToken cancel = default);
    }

    /// <param name="Mapping">Mapping between image points and bed in machine coordinates.</param>
    public sealed record BedPhoto(byte[] Jpeg, BedMapping Mapping);

    /// <summary>Device with a camera above the bed.</summary>
    public interface IBedCamera
    {
        /// <summary>Moves to the photo position and takes a photo. Moves the machine.</summary>
        /// <param name="materialThickness">
        /// mm. The camera is raised by this much so that the mapping is right at the surface of the material instead of the bed.
        /// </param>
        Task<BedPhoto> TakePhotoAsync(double materialThickness = 0, CancellationToken cancel = default);
    }

    /// <summary>Device whose camera can move closer to a point for more detail.</summary>
    public interface IDetailCamera
    {
        /// <summary>Moves the camera close above the point and takes a photo. Moves the machine.</summary>
        /// <param name="point">Image centre in machine coordinates; at the edge of the bed it moves inwards as far as necessary.</param>
        /// <param name="materialThickness">mm; same distance to the surface for every material.</param>
        Task<BedPhoto> TakeDetailPhotoAsync(Point2D point, double materialThickness = 0, CancellationToken cancel = default);

        /// <summary>Selectable area and field of view of the photos. Only reads, moves nothing.</summary>
        Task<DetailView> GetDetailViewAsync(CancellationToken cancel = default);
    }
}
