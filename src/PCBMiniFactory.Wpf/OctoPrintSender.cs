using PCBMiniFactory.Machine;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;

namespace PCBMiniFactory.Wpf
{
    /// <summary>A program to upload: file name, tool and how the G-code is generated (also in the background).</summary>
    public sealed record OctoPrintProgram(string FileName, Tool Tool, Func<GCodeFile> Build);

    /// <summary>
    /// Common procedure of both apps for "Send to OctoPrint": check the connection, ask (only upload or
    /// start right away), upload. At most the first program is started.
    /// </summary>
    public static class OctoPrintSender
    {
        public static string Caption(MachineProfile profile) => "Send to " + MachineConnections.TargetName(profile);

        /// <param name="open">Existing connection to the same device; it stays open afterwards. null: connect only for sending.</param>
        /// <returns>Status line for the app; null if cancelled or an error has been reported.</returns>
        public static async Task<string> SendAsync(Window owner, MachineProfile profile, IReadOnlyList<OctoPrintProgram> programs,
            Action<string> status, Action<bool> busy, IMachineConnection open = null)
        {
            if (programs == null || programs.Count == 0) return null;
            bool direct = MachineConnections.IsDirect(profile);
            string target = MachineConnections.TargetName(profile), caption = Caption(profile);
            // The Snapmaker recognises laser and CNC by the extension (.nc, .cnc), OctoPrint only accepts .gcode.
            var named = direct ? programs : programs.Select(p => p with { FileName = OctoPrintClient.UploadName(p.FileName) }).ToList();
            IMachineConnection own = null;
            using var cancel = new CancellationTokenSource();
            ConfirmOnDeviceWindow confirm = null;

            busy(true);
            status("Connecting to " + target + " …");
            try
            {
                var connection = open ?? (own = MachineConnections.Create(profile));
                if (own is IAccessRequest access)
                    access.AwaitingConfirmation += waiting => owner.Dispatcher.Invoke(() =>
                    {
                        confirm?.Done();
                        confirm = waiting ? ConfirmOnDeviceWindow.Open(owner, target, cancel.Cancel) : null;
                    });
                var server = await connection.ConnectAsync(cancel.Token);
                var jobs = (IJobControl)connection;
                var state = await connection.GetStatusAsync();
                busy(false);

                bool? start = Ask(owner, named, server.Name + " at " + server.Address, state, caption,
                    // Started directly, the laser would burn at whatever height it happens to be.
                    !direct && profile.OctoPrintRemoteStart);
                if (start == null)
                {
                    status("Sending to " + target + " cancelled.");
                    return null;
                }

                busy(true);
                var sent = new List<JobUpload>();
                for (int k = 0; k < named.Count; k++)
                {
                    var program = named[k];
                    status("Uploading " + program.FileName + " to " + target + " (" + (k + 1) + " of " + named.Count + ") …");
                    var file = await Task.Run(program.Build);
                    var mode = k > 0 || direct ? UploadMode.Store : start == true ? UploadMode.Start : UploadMode.Select;
                    sent.Add(await jobs.UploadAsync(new JobFile(program.FileName, file.ToText(), program.Tool), mode));
                }

                // sm2uploader accepts the file even if it cannot pass it on to the printer.
                var parked = sent.Where(s => s.NotOnPrinter).ToList();
                if (parked.Count > 0)
                {
                    string message = (parked.Count == sent.Count ? "The file" + (sent.Count > 1 ? "s have" : " has") : string.Join(", ", parked.Select(p => p.Name)) + (parked.Count > 1 ? " have" : " has"))
                        + " only reached the server, not the printer" + (start == true ? ", nothing was started" : "") + ".\n\n"
                        + "Possible reasons: another connection holds the printer (e.g. a monitoring program), it is still busy, "
                        + "is switched off or has a different module mounted. You will find the reason and “Start” in the web interface at " + server.Address;
                    MessageBox.Show(owner, message, caption, MessageBoxButton.OK, MessageBoxImage.Warning);
                    return "Not on the printer, only on the server: " + string.Join(" · ", parked.Select(p => p.Name)) + " – see " + server.Address;
                }
                return start == true
                    ? "Started: " + sent[0].Name + (sent.Count > 1 ? " · uploaded: " + string.Join(" · ", sent.Skip(1).Select(s => s.Name)) : "")
                    : "Uploaded: " + string.Join(" · ", sent.Select(s => s.Name));
            }
            catch (OperationCanceledException) when (cancel.IsCancellationRequested)
            {
                status("Sending to " + target + " cancelled.");
                return null;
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
                MessageBox.Show(owner, "Sending to " + target + " failed:\n" + ex.Message, caption, MessageBoxButton.OK, MessageBoxImage.Error);
                return null;
            }
            finally
            {
                if (own != null) await own.DisposeAsync();
                busy(false);
            }
        }

        /// <param name="remoteStart">From the profile: whether "start immediately" is offered. Otherwise only upload.</param>
        /// <returns>true: upload and start, false: only upload, null: cancel.</returns>
        private static bool? Ask(Window owner, IReadOnlyList<OctoPrintProgram> programs, string server, MachineStatus status, string caption, bool remoteStart)
        {
            string stateText = status.State == MachineState.Unknown ? "Status unknown (the server reports none, e.g. sm2uploader)" : status.Text.Length > 0 ? status.Text : "unknown";
            string text = server + "\nPrinter: " + stateText + "\n\n"
                + (programs.Count == 1 ? "File: " + programs[0].FileName
                    : programs.Count + " files in this order:\n" + string.Join("\n", programs.Select(p => "  " + p.FileName)))
                + "\n\n";
            if (!remoteStart)
            {
                // E.g. Snapmaker: starting via sm2uploader skips setup and material measuring on the touchscreen.
                text += "The file" + (programs.Count == 1 ? " is" : "s are") + " only uploaded. "
                    + "Start on the device, where setup and measuring of the material thickness take place.";
                return MessageBox.Show(owner, text, caption, MessageBoxButton.OKCancel, MessageBoxImage.Information) == MessageBoxResult.OK ? false : null;
            }
            if (status.State != MachineState.Unknown && status.State != MachineState.Idle)
            {
                text += "The printer is not ready, so it is only uploaded.";
                return MessageBox.Show(owner, text, caption, MessageBoxButton.OKCancel, MessageBoxImage.Information) == MessageBoxResult.OK ? false : null;
            }
            string tool = programs[0].Tool == Tool.Laser ? "The laser" : "The spindle";
            text += "Yes: upload, and " + (programs.Count == 1 ? "" : "the first file ") + "start immediately.\n"
                + "Warning: " + tool + " then starts without further confirmation. Check origin, material and safety first.\n"
                + "No: only upload, start it on the device or in OctoPrint yourself.";
            return MessageBox.Show(owner, text, caption, MessageBoxButton.YesNoCancel, MessageBoxImage.Question, MessageBoxResult.No) switch
            {
                MessageBoxResult.Yes => true,
                MessageBoxResult.No => false,
                _ => null,
            };
        }
    }
}
