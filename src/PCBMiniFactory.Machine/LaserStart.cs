using PCBMiniFactory.Core;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace PCBMiniFactory.Machine
{
    /// <summary>What is shown before the start. Nothing moves while reading.</summary>
    /// <param name="Focus">Focus at material thickness 0, read from the device.</param>
    /// <param name="TargetZ">Machine Z the head moves to before the start.</param>
    /// <param name="Area">Area of the job in machine coordinates.</param>
    /// <param name="OutsideBed">The job extends beyond the work area.</param>
    public sealed record LaserStartCheck(double Focus, double TargetZ, Bounds2D Area, bool OutsideBed);

    /// <summary>
    /// Starts a laser job with a known material thickness without the touchscreen procedure: move to focus, check the
    /// height, upload, start. The G-code for it is made with <see cref="MachineProfile.ForDirectStart"/>.
    /// </summary>
    public static class LaserStart
    {
        /// <summary>The reported height may deviate from the target by this much, in mm.</summary>
        public const double ZTolerance = 0.1;

        /// <summary>Checks whether the job can start and works out height and position. Moves nothing.</summary>
        public static async Task<LaserStartCheck> CheckAsync(IMachineConnection connection, GCodeStatistics job, double materialThickness,
            double correction, Bounds2D? workArea = null, CancellationToken cancel = default)
        {
            RequireThickness(materialThickness);
            var focusSource = Capable(connection);
            var status = await connection.GetStatusAsync(cancel);
            RequireReady(status);
            double focus = await focusSource.GetFocusAsync(cancel);
            if (status.Position is not MachinePosition work || status.MachinePosition is not MachinePosition machine)
                throw NotReady("The device does not report its position.");
            if (double.IsNaN(job.MinX) || double.IsNaN(job.MinY)) throw NotReady("The job contains no toolpaths.");
            double dx = machine.X - work.X, dy = machine.Y - work.Y;
            var area = new Bounds2D(job.MinX + dx, job.MinY + dy, job.MaxX + dx, job.MaxY + dy);
            const double e = 0.01;
            bool outside = workArea is Bounds2D bed
                && (area.MinX < bed.MinX - e || area.MinY < bed.MinY - e || area.MaxX > bed.MaxX + e || area.MaxY > bed.MaxY + e);
            return new LaserStartCheck(focus, focus + materialThickness + correction, area, outside);
        }

        /// <summary>
        /// Moves the machine and switches the laser on. If the head does not reach the focus height, nothing is
        /// uploaded or started.
        /// </summary>
        /// <param name="poll">Interval of the status queries, otherwise 0.5 s.</param>
        /// <param name="timeout">Longest wait for the height, otherwise 40 s.</param>
        public static async Task RunAsync(IMachineConnection connection, JobFile file, double materialThickness, double correction,
            Action<string> progress = null, TimeSpan? poll = null, TimeSpan? timeout = null, CancellationToken cancel = default)
        {
            if (file.Tool != Tool.Laser) throw new ArgumentException("Starting directly only works with the laser.", nameof(file));
            RequireThickness(materialThickness);
            var focusSource = Capable(connection);
            var jobs = (IJobControl)connection;

            progress?.Invoke("Moving to focus height …");
            double z = await focusSource.MoveToFocusAsync(materialThickness, correction, cancel);
            await WaitForHeight(connection, z, poll ?? TimeSpan.FromSeconds(0.5), timeout ?? TimeSpan.FromSeconds(40), cancel);

            progress?.Invoke("Uploading " + file.Name + " …");
            await jobs.UploadAsync(file, UploadMode.Select, cancel);
            // Someone might have done something on the device in the meantime.
            var status = await connection.GetStatusAsync(cancel);
            RequireReady(status);
            RequireHeight(status, z);

            progress?.Invoke("Starting " + file.Name + " …");
            await jobs.StartAsync(cancel);
        }

        /// <summary>
        /// Waits for the end of a started job. Short connection drops do not matter.
        /// </summary>
        /// <returns>false if it was cancelled before.</returns>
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
                // Right after the start the device still reports "idle" for a moment.
                if (++idle < (ran ? 2 : 20)) continue;
                return ran && !(last.CurrentLine < last.TotalLines);
            }
        }

        /// <summary>
        /// Waits until the device reports the height twice in a row. Right after G53/G54, position and origin in the
        /// status can disagree for up to 3 s; a single match could be a coincidence.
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
                if (watch.Elapsed > timeout) throw NotReady("After moving to the focus height the device is not ready (" + status.Text + "). Nothing was started.");
            }
        }

        private static bool AtHeight(MachineStatus status, double z) =>
            status.MachinePosition is MachinePosition p && Math.Abs(p.Z - z) <= ZTolerance;

        private static void RequireHeight(MachineStatus status, double z)
        {
            if (AtHeight(status, z)) return;
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            throw NotReady("The head is not at the focus height: target " + z.ToString("0.0#", inv) + " mm, reported "
                + (status.MachinePosition is MachinePosition p ? p.Z.ToString("0.0#", inv) + " mm" : "nothing") + ". Nothing was started.");
        }

        internal static void RequireReady(MachineStatus status)
        {
            if (status.State != MachineState.Idle) throw NotReady("The device is not ready (" + status.Text + ").");
            if (status.Homed != true) throw NotReady("The device is not homed. Please run Home first.");
        }

        private static void RequireThickness(double thickness)
        {
            if (!double.IsFinite(thickness) || thickness <= 0)
                throw NotReady("The material thickness is missing. Please enter it on the right.");
        }

        private static IFocusSource Capable(IMachineConnection connection) =>
            connection is IJobControl && connection is IFocusSource focus
                ? focus
                : throw NotReady("This device cannot be started directly from the app.");

        internal static MachineConnectionException NotReady(string message) => new MachineConnectionException(message) { Problem = ConnectionProblem.NotReady };
    }
}
