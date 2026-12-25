using PCBMiniFactory.Machine;
using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows;

namespace PCBMiniFactory.Wpf
{
    /// <summary>
    /// „Laser starten“ für beide Apps: Fokus aus dem Gerät lesen, nachfragen, anfahren, hochladen, starten. Braucht eine
    /// offene Verbindung, damit Pause und Stopp während des Auftrags bereitstehen.
    /// </summary>
    public static class LaserStarter
    {
        public const string Caption = "Laser starten";

        /// <param name="name">Dateiname ohne Endung.</param>
        /// <param name="thickness">Stärke dessen, was unter dem Laser liegt, in mm.</param>
        /// <param name="build">Erzeugt den G-Code; läuft im Hintergrund, beim Probelauf ein zweites Mal.</param>
        /// <param name="note">Was für diesen Schritt auf dem Bett liegen muss, oder null.</param>
        /// <returns>Die gestartete Datei, oder null, wenn nichts gestartet wurde.</returns>
        public static async Task<GCodeFile> RunAsync(Window owner, ConnectionBar connectionBar, BedPhotoBar photos, MachineProfile profile, string name,
            double thickness, Func<MachineProfile, GCodeFile> build, Action<string> setStatus, string note = null)
        {
            if (photos.IsBusy) return null;
            if (connectionBar.Connection is not IMachineConnection connection)
            {
                MessageBox.Show(owner, "Bitte zuerst rechts oben verbinden. Die Verbindung bleibt während des Auftrags offen, damit Pause und Stopp bereitstehen.",
                    Caption, MessageBoxButton.OK, MessageBoxImage.Information);
                return null;
            }
            photos.CancelPick();
            double correction = profile.LaserFocusCorrection;
            string extension = profile.FileExtensionFor(Tool.Laser);
            photos.SetBusy(true);
            setStatus("Prüfe den Snapmaker …");
            try
            {
                var file = await Task.Run(() => build(profile.ForDirectStart(thickness)));
                var check = await LaserStart.CheckAsync(connection, file.Statistics, thickness, correction, connectionBar.Info?.WorkArea);
                double depth = double.IsNaN(file.Statistics.MinZ) ? 0 : Math.Max(0, -file.Statistics.MinZ);
                var dialog = new LaserStartWindow(name + extension, check, thickness, correction, depth, BedPhotoBar.Duration(file.Statistics.EstimatedSeconds),
                    profile.DryRunPercent(), note) { Owner = owner };
                if (dialog.ShowDialog() != true)
                {
                    setStatus("Start abgebrochen, es wurde nichts bewegt.");
                    return null;
                }
                if (dialog.DryRun)
                {
                    file = await Task.Run(() => build(profile.ForDirectStart(thickness, dryRun: true)));
                    name += "_Probelauf";
                }
                await LaserStart.RunAsync(connection, new JobFile(name + extension, file.ToText(), Tool.Laser), thickness, correction, setStatus);
                setStatus((dialog.DryRun ? "Probelauf gestartet: " : "Gestartet: ") + name + extension + " – Pause und Stopp rechts oben");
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
