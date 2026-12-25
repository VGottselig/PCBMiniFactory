using PCBMiniFactory.Core;
using System;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace PCBMiniFactory.Machine
{
    /// <summary>What the tool tip was touching when the Z origin was set.</summary>
    public enum SpindleZero
    {
        /// <summary>On the bed, as in saved files.</summary>
        Base,

        /// <summary>On top of the material.</summary>
        Surface,
    }

    /// <summary>What is shown before the start. Nothing moves while reading.</summary>
    /// <param name="Origin">Work origin in machine coordinates.</param>
    /// <param name="Area">Area of the job in machine coordinates.</param>
    /// <param name="OutsideBed">The job extends beyond the work area.</param>
    public sealed record CncStartCheck(MachinePosition Origin, Bounds2D Area, bool OutsideBed);

    /// <summary>
    /// Starts a drilling or milling job without choosing a file on the touchscreen. The user sets the origin on the device first,
    /// and Z again after every tool change: every tool sits at a different depth, and the app cannot measure that.
    /// </summary>
    public static class CncStart
    {
        /// <summary>During the air run the tool tip stays at least this high above the material, in mm.</summary>
        public const double AirClearance = 5;

        private const double Tolerance = 0.05;

        /// <summary>Checks whether the job can start and works out its position. Moves nothing.</summary>
        public static async Task<CncStartCheck> CheckAsync(IMachineConnection connection, GCodeStatistics job, Bounds2D? workArea = null,
            CancellationToken cancel = default)
        {
            if (double.IsNaN(job.MinX) || double.IsNaN(job.MinY) || double.IsNaN(job.MinZ)) throw LaserStart.NotReady("The job contains no toolpaths.");
            var status = await Capable(connection).ReadSpindleOriginAsync(cancel);
            LaserStart.RequireReady(status);
            var origin = OriginOf(status);
            // After homing, the device reports 0 everywhere if no origin is set. Z 0 is then below the bed.
            if (Math.Abs(origin.Z) < Tolerance)
                throw LaserStart.NotReady("No Z origin is set on the device. Please set it on the touchscreen with the tool mounted.");
            var area = new Bounds2D(job.MinX + origin.X, job.MinY + origin.Y, job.MaxX + origin.X, job.MaxY + origin.Y);
            const double e = 0.01;
            bool outside = workArea is Bounds2D bed
                && (area.MinX < bed.MinX - e || area.MinY < bed.MinY - e || area.MaxX > bed.MaxX + e || area.MaxY > bed.MaxY + e);
            return new CncStartCheck(origin, area, outside);
        }

        /// <summary>
        /// Profile for a job started by the app itself.
        /// </summary>
        /// <param name="thickness">Height of the material surface above the bed in mm.</param>
        /// <param name="job">Key figures of the unmodified job, Z measured from the bed.</param>
        /// <param name="airRun">Spindle off, and everything raised so far that nothing touches the material.</param>
        public static MachineProfile ProfileFor(MachineProfile profile, SpindleZero zero, double thickness, GCodeStatistics job, bool airRun)
        {
            if (!double.IsFinite(thickness) || thickness < 0) throw LaserStart.NotReady("The material thickness is missing. Please enter it on the right.");
            double shift = zero == SpindleZero.Surface ? -thickness : 0;
            if (airRun) shift += Math.Max(0, thickness - job.MinZ) + AirClearance;
            return profile with { SpindleZShift = shift, SpindleDisabled = airRun };
        }

        /// <summary>
        /// Uploads and starts. From here on the machine moves, and for the real job the spindle runs. If the
        /// origin has changed since it was read, nothing is started.
        /// </summary>
        public static async Task RunAsync(IMachineConnection connection, string name, GCodeFile file, CncStartCheck confirmed, bool airRun,
            Action<string> progress = null, CancellationToken cancel = default)
        {
            Capable(connection);
            var jobs = (IJobControl)connection;
            if (confirmed.OutsideBed) throw LaserStart.NotReady("The job extends beyond the bed. Nothing was started.");
            if (airRun && file.Lines.Any(TurnsSpindleOn))
                throw LaserStart.NotReady("The file switches the spindle on, so an air run is not possible. Please check the spindle start commands in the machine profile.");
            if (!(confirmed.Origin.Z + file.Statistics.MinZ > 0))
                throw LaserStart.NotReady("The job would go deeper than the machine can. Please check the Z origin. Nothing was started.");

            RequireOrigin(await connection.GetStatusAsync(cancel), confirmed);
            progress?.Invoke("Uploading " + name + " …");
            await jobs.UploadAsync(new JobFile(name, file.ToText(), Tool.Spindle), UploadMode.Select, cancel);
            // Someone might have done something on the device in the meantime.
            RequireOrigin(await connection.GetStatusAsync(cancel), confirmed);
            progress?.Invoke("Starting " + name + " …");
            await jobs.StartAsync(cancel);
        }

        /// <summary>Is the Z origin still the same as for the previous tool? Then it was probably not set again after the change.</summary>
        public static bool LooksUnmeasured(CncStartCheck check, string tool, double? lastZeroZ, string lastTool) =>
            lastZeroZ is double z && lastTool != tool && Math.Abs(z - check.Origin.Z) < 0.005;

        private static bool TurnsSpindleOn(string line) => Regex.IsMatch(line.Split(';')[0], @"(^|\s)M0*[34](\D|$)", RegexOptions.IgnoreCase);

        private static MachinePosition OriginOf(MachineStatus status) =>
            status.Position is MachinePosition work && status.MachinePosition is MachinePosition machine
                ? new MachinePosition(machine.X - work.X, machine.Y - work.Y, machine.Z - work.Z)
                : throw LaserStart.NotReady("The device does not report its position.");

        private static void RequireOrigin(MachineStatus status, CncStartCheck confirmed)
        {
            LaserStart.RequireReady(status);
            var (now, then) = (OriginOf(status), confirmed.Origin);
            if (Math.Abs(now.X - then.X) > Tolerance || Math.Abs(now.Y - then.Y) > Tolerance || Math.Abs(now.Z - then.Z) > Tolerance)
                throw LaserStart.NotReady("The origin has changed since it was read. Nothing was started, please start again.");
        }

        private static ISpindleHead Capable(IMachineConnection connection) =>
            connection is IJobControl && connection is ISpindleHead spindle
                ? spindle
                : throw LaserStart.NotReady("This device cannot be started directly from the app.");
    }
}
