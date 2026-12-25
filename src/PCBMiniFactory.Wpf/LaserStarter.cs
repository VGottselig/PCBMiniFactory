using PCBMiniFactory.Machine;
using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows;

namespace PCBMiniFactory.Wpf
{
    /// <summary>
    /// "Start laser" for both apps: read the focus from the device, ask, move there, upload, start. Needs an
    /// open connection so that pause and stop are available during the job.
    /// </summary>
    public static class LaserStarter
    {
        public const string Caption = "Start laser";

        /// <param name="name">File name without extension.</param>
        /// <param name="thickness">Thickness of what lies below the laser, in mm.</param>
        /// <param name="build">Generates the G-code; runs in the background, a second time for the dry run.</param>
        /// <param name="note">What has to be on the bed for this step, or null.</param>
        /// <returns>The started file, or null if nothing was started.</returns>
        public static async Task<GCodeFile> RunAsync(Window owner, ConnectionBar connectionBar, BedPhotoBar photos, MachineProfile profile, string name,
            double thickness, Func<MachineProfile, GCodeFile> build, Action<string> setStatus, string note = null)
        {
            if (photos.IsBusy) return null;
            if (connectionBar.Connection is not IMachineConnection connection)
            {
                MessageBox.Show(owner, "Please connect at the top right first. The connection stays open during the job so that pause and stop are available.",
                    Caption, MessageBoxButton.OK, MessageBoxImage.Information);
                return null;
            }
            photos.CancelPick();
            double correction = profile.LaserFocusCorrection;
            string extension = profile.FileExtensionFor(Tool.Laser);
            photos.SetBusy(true);
            setStatus("Checking the Snapmaker …");
            try
            {
                var file = await Task.Run(() => build(profile.ForDirectStart(thickness)));
                var check = await LaserStart.CheckAsync(connection, file.Statistics, thickness, correction, connectionBar.Info?.WorkArea);
                double depth = double.IsNaN(file.Statistics.MinZ) ? 0 : Math.Max(0, -file.Statistics.MinZ);
                var dialog = new LaserStartWindow(name + extension, check, thickness, correction, depth, BedPhotoBar.Duration(file.Statistics.EstimatedSeconds),
                    profile.DryRunPercent(), note) { Owner = owner };
                if (dialog.ShowDialog() != true)
                {
                    setStatus("Start cancelled, nothing was moved.");
                    return null;
                }
                if (dialog.DryRun)
                {
                    file = await Task.Run(() => build(profile.ForDirectStart(thickness, dryRun: true)));
                    name += "_DryRun";
                }
                await LaserStart.RunAsync(connection, new JobFile(name + extension, file.ToText(), Tool.Laser), thickness, correction, setStatus);
                setStatus((dialog.DryRun ? "Dry run started: " : "Started: ") + name + extension + " – pause and stop at the top right");
                return file;
            }
            catch (Exception ex) when (ex is MachineConnectionException || ex is ArgumentException || ex is InvalidOperationException || ex is IOException)
            {
                setStatus("Snapmaker: " + ex.Message);
                MessageBox.Show(owner, ex.Message, Caption, MessageBoxButton.OK, MessageBoxImage.Warning);
                return null;
            }
            finally
            {
                photos.SetBusy(false);
            }
        }
    }
}
