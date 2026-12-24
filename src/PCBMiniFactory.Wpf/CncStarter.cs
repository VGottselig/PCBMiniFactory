using PCBMiniFactory.Machine;
using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows;

namespace PCBMiniFactory.Wpf
{
    /// <summary>„CNC starten“ für beide Apps: Nullpunkt aus dem Gerät lesen, nachfragen, hochladen, starten.</summary>
    public static class CncStarter
    {
        public const string Caption = "CNC starten";

        // Letzter Start in dieser Sitzung, um ein vergessenes Einmessen nach dem Werkzeugwechsel zu bemerken.
        private static (string Tool, double ZeroZ)? _last;

        /// <param name="name">Dateiname ohne Endung.</param>
        /// <param name="tool">Montiertes Werkzeug, z. B. „Bohrer 0,8 mm“.</param>
        /// <param name="thickness">Höhe der Materialoberfläche über der Unterlage in mm.</param>
        /// <param name="build">Erzeugt den G-Code mit Z ab der Unterlage; läuft im Hintergrund.</param>
        /// <param name="note">Was für diesen Schritt auf dem Bett liegen muss, oder null.</param>
        public static async Task RunAsync(Window owner, ConnectionBar connectionBar, BedPhotoBar photos, MachineProfile profile, string name,
            string tool, double thickness, Func<MachineProfile, GCodeFile> build, Action<string> setStatus, string note = null)
        {
            if (photos.IsBusy) return;
            if (connectionBar.Connection is not IMachineConnection connection)
            {
                MessageBox.Show(owner, "Bitte zuerst rechts oben verbinden. Die Verbindung bleibt während des Auftrags offen, damit Pause und Stopp bereitstehen.",
                    Caption, MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            photos.CancelPick();
            string extension = profile.FileExtensionFor(Tool.Spindle);
            photos.SetBusy(true);
            setStatus("Lese den Nullpunkt vom Snapmaker, das dauert einige Sekunden …");
            try
            {
                var plain = await Task.Run(() => build(profile));
                var check = await CncStart.CheckAsync(connection, plain.Statistics, connectionBar.Info?.WorkArea);
                var dialog = new CncStartWindow(name + extension, tool, check, thickness, plain.Statistics,
                    BedPhotoBar.Duration(plain.Statistics.EstimatedSeconds), CncStart.LooksUnmeasured(check, tool, _last?.ZeroZ, _last?.Tool), note) { Owner = owner };
                if (dialog.ShowDialog() != true || dialog.Zero is not SpindleZero zero)
                {
                    setStatus("Start abgebrochen, es wurde nichts bewegt.");
                    return;
                }
                var file = await Task.Run(() => build(CncStart.ProfileFor(profile, zero, thickness, plain.Statistics, dialog.AirRun)));
                if (dialog.AirRun) name += "_Luftlauf";
                await CncStart.RunAsync(connection, name + extension, file, check, dialog.AirRun, setStatus);
                _last = (tool, check.Origin.Z);
                setStatus((dialog.AirRun ? "Luftlauf gestartet: " : "Gestartet: ") + name + extension + " – Pause und Stopp rechts oben");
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
