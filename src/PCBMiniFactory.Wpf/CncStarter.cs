using PCBMiniFactory.Machine;
using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows;

namespace PCBMiniFactory.Wpf
{
    /// <summary>"Start CNC" for both apps: read the origin from the device, ask, upload, start.</summary>
    public static class CncStarter
    {
        public const string Caption = "Start CNC";

        // Last start in this session, to notice when zeroing was forgotten after a tool change.
        private static (string Tool, double ZeroZ)? _last;

        /// <param name="name">File name without extension.</param>
        /// <param name="tool">Mounted tool, e.g. "0.8 mm drill bit".</param>
        /// <param name="thickness">Height of the material surface above the bed in mm.</param>
        /// <param name="build">Generates the G-code with Z measured from the bed; runs in the background.</param>
        /// <param name="note">What has to be on the bed for this step, or null.</param>
        public static async Task RunAsync(Window owner, ConnectionBar connectionBar, BedPhotoBar photos, MachineProfile profile, string name,
            string tool, double thickness, Func<MachineProfile, GCodeFile> build, Action<string> setStatus, string note = null)
        {
            if (photos.IsBusy) return;
            if (connectionBar.Connection is not IMachineConnection connection)
            {
                MessageBox.Show(owner, "Please connect at the top right first. The connection stays open during the job so that pause and stop are available.",
                    Caption, MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            photos.CancelPick();
            string extension = profile.FileExtensionFor(Tool.Spindle);
            photos.SetBusy(true);
            setStatus("Reading the origin from the Snapmaker, this takes a few seconds …");
            try
            {
                var plain = await Task.Run(() => build(profile));
                var check = await CncStart.CheckAsync(connection, plain.Statistics, connectionBar.Info?.WorkArea);
                var dialog = new CncStartWindow(name + extension, tool, check, thickness, plain.Statistics,
                    BedPhotoBar.Duration(plain.Statistics.EstimatedSeconds), CncStart.LooksUnmeasured(check, tool, _last?.ZeroZ, _last?.Tool), note) { Owner = owner };
                if (dialog.ShowDialog() != true || dialog.Zero is not SpindleZero zero)
                {
                    setStatus("Start cancelled, nothing was moved.");
                    return;
                }
                var file = await Task.Run(() => build(CncStart.ProfileFor(profile, zero, thickness, plain.Statistics, dialog.AirRun)));
                if (dialog.AirRun) name += "_AirRun";
                await CncStart.RunAsync(connection, name + extension, file, check, dialog.AirRun, setStatus);
                _last = (tool, check.Origin.Z);
                setStatus((dialog.AirRun ? "Air run started: " : "Started: ") + name + extension + " – pause and stop at the top right");
            }
            catch (Exception ex) when (ex is MachineConnectionException || ex is ArgumentException || ex is InvalidOperationException || ex is IOException)
            {
                setStatus("Snapmaker: " + ex.Message);
                MessageBox.Show(owner, ex.Message, Caption, MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            finally
            {
                photos.SetBusy(false);
            }
        }
    }
}
