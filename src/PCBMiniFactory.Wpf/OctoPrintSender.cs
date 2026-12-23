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
        public static string Caption(MachineProfile profile) => "An " + MachineConnections.TargetName(profile) + " senden";

        /// <param name="open">Schon bestehende Verbindung zum selben Gerät; sie bleibt danach offen. null: nur für das Senden verbinden.</param>
        /// <returns>Statuszeile für die App; null, wenn abgebrochen wurde oder ein Fehler gemeldet ist.</returns>
        public static async Task<string> SendAsync(Window owner, MachineProfile profile, IReadOnlyList<OctoPrintProgram> programs,
            Action<string> status, Action<bool> busy, IMachineConnection open = null)
        {
            if (programs == null || programs.Count == 0) return null;
            bool direct = MachineConnections.IsDirect(profile);
            string target = MachineConnections.TargetName(profile), caption = Caption(profile);
            // Der Snapmaker erkennt Laser und CNC an der Endung (.nc, .cnc), OctoPrint nimmt nur .gcode.
            var named = direct ? programs : programs.Select(p => p with { FileName = OctoPrintClient.UploadName(p.FileName) }).ToList();
            IMachineConnection own = null;

            busy(true);
            status("Verbinde mit " + target + " …");
            try
            {
                var connection = open ?? (own = MachineConnections.Create(profile));
                var server = await connection.ConnectAsync();
                var jobs = (IJobControl)connection;
                var state = await connection.GetStatusAsync();
                busy(false);

                bool? start = Ask(owner, named, server.Name + " unter " + server.Address, state, caption,
                    // Direkt gestartet würde der Laser auf der Höhe brennen, auf der er gerade steht.
                    !direct && profile.OctoPrintRemoteStart);
                if (start == null)
                {
                    status("Senden an " + target + " abgebrochen.");
                    return null;
                }

                busy(true);
                var sent = new List<JobUpload>();
                for (int k = 0; k < named.Count; k++)
                {
                    var program = named[k];
                    status("Lade " + program.FileName + " zu " + target + " (" + (k + 1) + " von " + named.Count + ") …");
                    var file = await Task.Run(program.Build);
                    var mode = k > 0 || direct ? UploadMode.Store : start == true ? UploadMode.Start : UploadMode.Select;
                    sent.Add(await jobs.UploadAsync(new JobFile(program.FileName, file.ToText(), program.Tool), mode));
                }

                // sm2uploader nimmt die Datei auch dann an, wenn er sie nicht an den Drucker weitergeben kann.
                var parked = sent.Where(s => s.NotOnPrinter).ToList();
                if (parked.Count > 0)
                {
                    string message = (parked.Count == sent.Count ? "Die Datei" + (sent.Count > 1 ? "en sind" : " ist") : string.Join(", ", parked.Select(p => p.Name)) + (parked.Count > 1 ? " sind" : " ist"))
                        + " nur beim Server angekommen, nicht auf dem Drucker" + (start == true ? ", gestartet wurde nichts" : "") + ".\n\n"
                        + "Mögliche Gründe: Eine andere Verbindung hält den Drucker (z. B. der Monitor in Home Assistant), er arbeitet noch, "
                        + "ist aus oder hat ein anderes Modul montiert. Den Grund und „Start“ findest du in der Weboberfläche unter " + server.Address;
                    MessageBox.Show(owner, message, caption, MessageBoxButton.OK, MessageBoxImage.Warning);
                    return "Nicht auf dem Drucker, nur beim Server: " + string.Join(" · ", parked.Select(p => p.Name)) + " – siehe " + server.Address;
                }
                return start == true
                    ? "Gestartet: " + sent[0].Name + (sent.Count > 1 ? " · hochgeladen: " + string.Join(" · ", sent.Skip(1).Select(s => s.Name)) : "")
                    : "Hochgeladen: " + string.Join(" · ", sent.Select(s => s.Name));
            }
            catch (MachineConnectionException ex)
            {
                status(target + ": " + ex.Message);
                MessageBox.Show(owner, ex.Message, caption, MessageBoxButton.OK, MessageBoxImage.Warning);
                return null;
            }
            catch (Exception ex) when (ex is InvalidOperationException || ex is System.Text.Json.JsonException || ex is System.IO.IOException)
            {
                status(target + ": " + ex.Message);
                MessageBox.Show(owner, "Senden an " + target + " fehlgeschlagen:\n" + ex.Message, caption, MessageBoxButton.OK, MessageBoxImage.Error);
                return null;
            }
            finally
            {
                if (own != null) await own.DisposeAsync();
                busy(false);
            }
        }

        /// <param name="remoteStart">Aus dem Profil: ob „sofort starten“ angeboten wird. Sonst nur hochladen.</param>
        /// <returns>true: hochladen und starten, false: nur hochladen, null: abbrechen.</returns>
        private static bool? Ask(Window owner, IReadOnlyList<OctoPrintProgram> programs, string server, MachineStatus status, string caption, bool remoteStart)
        {
            string stateText = status.State == MachineState.Unknown ? "Status unbekannt (der Server meldet keinen, z. B. sm2uploader)" : status.Text.Length > 0 ? status.Text : "unbekannt";
            string text = server + "\nDrucker: " + stateText + "\n\n"
                + (programs.Count == 1 ? "Datei: " + programs[0].FileName
                    : programs.Count + " Dateien in dieser Reihenfolge:\n" + string.Join("\n", programs.Select(p => "  " + p.FileName)))
                + "\n\n";
            if (!remoteStart)
            {
                // Z. B. Snapmaker: Ein Start über sm2uploader überspringt Einrichtung und Materialmessung am Touchscreen.
                text += "Die Datei" + (programs.Count == 1 ? " wird" : "en werden") + " nur hochgeladen. "
                    + "Gestartet wird am Gerät, dort laufen Einrichtung und Messung der Materialdicke.";
                return MessageBox.Show(owner, text, caption, MessageBoxButton.OKCancel, MessageBoxImage.Information) == MessageBoxResult.OK ? false : null;
            }
            if (status.State != MachineState.Unknown && status.State != MachineState.Idle)
            {
                text += "Der Drucker ist nicht bereit, deshalb wird nur hochgeladen.";
                return MessageBox.Show(owner, text, caption, MessageBoxButton.OKCancel, MessageBoxImage.Information) == MessageBoxResult.OK ? false : null;
            }
            string tool = programs[0].Tool == Tool.Laser ? "Der Laser" : "Die Spindel";
            text += "Ja: hochladen und " + (programs.Count == 1 ? "" : "die erste Datei ") + "sofort starten.\n"
                + "Achtung: " + tool + " läuft dann ohne weitere Rückfrage an. Nullpunkt, Material und Schutz vorher prüfen.\n"
                + "Nein: nur hochladen, am Gerät oder in OctoPrint selbst starten.";
            return MessageBox.Show(owner, text, caption, MessageBoxButton.YesNoCancel, MessageBoxImage.Question, MessageBoxResult.No) switch
            {
                MessageBoxResult.Yes => true,
                MessageBoxResult.No => false,
                _ => null,
            };
        }
    }
}
