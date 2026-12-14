using PCBMiniFactory.Machine;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;

namespace PCBMiniFactory.Wpf
{
    /// <summary>Ein Programm zum Hochladen: Dateiname, Werkzeug und wie der G-Code entsteht (auch im Hintergrund).</summary>
    public sealed record OctoPrintProgram(string FileName, Tool Tool, Func<GCodeFile> Build);

    /// <summary>
    /// Gemeinsamer Ablauf beider Apps für „An OctoPrint senden“: Verbindung prüfen, nachfragen (nur hochladen oder
    /// gleich starten), hochladen. Gestartet wird höchstens das erste Programm.
    /// </summary>
    public static class OctoPrintSender
    {
        public const string Caption = "An OctoPrint senden";

        /// <summary>Ob im Profil eine OctoPrint-Adresse steht; ohne sie bleibt der Knopf verborgen.</summary>
        public static bool IsConfigured(MachineProfile profile) => !string.IsNullOrWhiteSpace(profile?.OctoPrintUrl);

        /// <returns>Statuszeile für die App; null, wenn abgebrochen wurde oder ein Fehler gemeldet ist.</returns>
        public static async Task<string> SendAsync(Window owner, MachineProfile profile, IReadOnlyList<OctoPrintProgram> programs,
            Action<string> status, Action<bool> busy)
        {
            if (programs == null || programs.Count == 0) return null;
            var named = programs.Select(p => p with { FileName = OctoPrintClient.UploadName(p.FileName) }).ToList();

            busy(true);
            status("Verbinde mit OctoPrint …");
            try
            {
                using var client = new OctoPrintClient(profile.OctoPrintUrl, profile.OctoPrintApiKey);
                string version = await client.GetVersionAsync();
                var (ready, state) = await client.GetPrinterStateAsync();
                busy(false);

                bool? start = Ask(owner, named, version + " unter " + client.BaseUri, state, ready, profile.OctoPrintRemoteStart);
                if (start == null)
                {
                    status("Senden an OctoPrint abgebrochen.");
                    return null;
                }

                busy(true);
                var sent = new List<OctoPrintClient.UploadResult>();
                for (int k = 0; k < named.Count; k++)
                {
                    var program = named[k];
                    status("Lade " + program.FileName + " zu OctoPrint (" + (k + 1) + " von " + named.Count + ") …");
                    var file = await Task.Run(program.Build);
                    sent.Add(await client.UploadAsync(program.FileName, file.ToText(), select: k == 0, print: start == true && k == 0));
                }

                // sm2uploader nimmt die Datei auch dann an, wenn er sie nicht an den Drucker weitergeben kann.
                var parked = sent.Where(s => s.NotOnPrinter).ToList();
                if (parked.Count > 0)
                {
                    string message = (parked.Count == sent.Count ? "Die Datei" + (sent.Count > 1 ? "en sind" : " ist") : string.Join(", ", parked.Select(p => p.Name)) + (parked.Count > 1 ? " sind" : " ist"))
                        + " nur beim Server angekommen, nicht auf dem Drucker" + (start == true ? ", gestartet wurde nichts" : "") + ".\n\n"
                        + "Mögliche Gründe: Eine andere Verbindung hält den Drucker (z. B. der Monitor in Home Assistant), er arbeitet noch, "
                        + "ist aus oder hat ein anderes Modul montiert. Den Grund und „Start“ findest du in der Weboberfläche unter " + client.BaseUri;
                    MessageBox.Show(owner, message, Caption, MessageBoxButton.OK, MessageBoxImage.Warning);
                    return "Nicht auf dem Drucker, nur beim Server: " + string.Join(" · ", parked.Select(p => p.Name)) + " – siehe " + client.BaseUri;
                }
                return start == true
                    ? "Gestartet: " + sent[0].Name + (sent.Count > 1 ? " · hochgeladen: " + string.Join(" · ", sent.Skip(1).Select(s => s.Name)) : "")
                    : "Hochgeladen: " + string.Join(" · ", sent.Select(s => s.Name));
            }
            catch (OctoPrintException ex)
            {
                status("OctoPrint: " + ex.Message);
                MessageBox.Show(owner, ex.Message, Caption, MessageBoxButton.OK, MessageBoxImage.Warning);
                return null;
            }
            catch (Exception ex) when (ex is InvalidOperationException || ex is System.Text.Json.JsonException || ex is System.IO.IOException)
            {
                status("OctoPrint: " + ex.Message);
                MessageBox.Show(owner, "Senden an OctoPrint fehlgeschlagen:\n" + ex.Message, Caption, MessageBoxButton.OK, MessageBoxImage.Error);
                return null;
            }
            finally
            {
                busy(false);
            }
        }

        /// <param name="remoteStart">Aus dem Profil: ob „sofort starten“ angeboten wird. Sonst nur hochladen.</param>
        /// <returns>true: hochladen und starten, false: nur hochladen, null: abbrechen.</returns>
        private static bool? Ask(Window owner, IReadOnlyList<OctoPrintProgram> programs, string server, string state, bool? ready, bool remoteStart)
        {
            string stateText = ready == null ? "Status unbekannt (der Server meldet keinen, z. B. sm2uploader)" : state.Length > 0 ? state : "unbekannt";
            string text = server + "\nDrucker: " + stateText + "\n\n"
                + (programs.Count == 1 ? "Datei: " + programs[0].FileName
                    : programs.Count + " Dateien in dieser Reihenfolge:\n" + string.Join("\n", programs.Select(p => "  " + p.FileName)))
                + "\n\n";
            if (!remoteStart)
            {
                // Z. B. Snapmaker: Ein Start über sm2uploader überspringt Einrichtung und Materialmessung am Touchscreen.
                text += "Die Datei" + (programs.Count == 1 ? " wird" : "en werden") + " nur hochgeladen. "
                    + "Gestartet wird am Gerät, dort laufen Einrichtung und Messung der Materialdicke.";
                return MessageBox.Show(owner, text, Caption, MessageBoxButton.OKCancel, MessageBoxImage.Information) == MessageBoxResult.OK ? false : null;
            }
            if (ready == false)
            {
                text += "Der Drucker ist nicht bereit, deshalb wird nur hochgeladen.";
                return MessageBox.Show(owner, text, Caption, MessageBoxButton.OKCancel, MessageBoxImage.Information) == MessageBoxResult.OK ? false : null;
            }
            string tool = programs[0].Tool == Tool.Laser ? "Der Laser" : "Die Spindel";
            text += "Ja: hochladen und " + (programs.Count == 1 ? "" : "die erste Datei ") + "sofort starten.\n"
                + "Achtung: " + tool + " läuft dann ohne weitere Rückfrage an. Nullpunkt, Material und Schutz vorher prüfen.\n"
                + "Nein: nur hochladen, am Gerät oder in OctoPrint selbst starten.";
            return MessageBox.Show(owner, text, Caption, MessageBoxButton.YesNoCancel, MessageBoxImage.Question, MessageBoxResult.No) switch
            {
                MessageBoxResult.Yes => true,
                MessageBoxResult.No => false,
                _ => null,
            };
        }
    }
}
