using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace PCBMiniFactory.Machine
{
    /// <summary>Ein fertiges G-Code-Programm mit Dateikopf, wie es gespeichert wird.</summary>
    public sealed class GCodeFile
    {
        private GCodeFile(IReadOnlyList<string> lines, string extension, GCodeStatistics statistics, IReadOnlyList<int> moveLines)
        {
            Lines = lines;
            Extension = extension;
            Statistics = statistics;
            MoveLines = moveLines;
        }

        public IReadOnlyList<string> Lines { get; }

        /// <summary>Dateiendung laut Profil für das verwendete Werkzeug, mit Punkt.</summary>
        public string Extension { get; }

        public GCodeStatistics Statistics { get; }

        /// <summary>
        /// Je Bewegung die Zeile ihres Befehls, ab 1 gezählt, in derselben Reihenfolge wie die Bewegungen einer
        /// <see cref="SimulatedMachine"/> für denselben Job.
        /// </summary>
        public IReadOnlyList<int> MoveLines { get; }

        /// <summary>Führt einen Job aus und setzt den Dateikopf des verwendeten Werkzeugs davor.</summary>
        /// <param name="origin">Lage des Nullpunkts für den Platzhalter {origin}, wie bei Luban: center, bottom-left …</param>
        public static GCodeFile Build(MachineProfile profile, Action<IMachine> job, string origin = "center")
        {
            var body = new GCodeBuffer();
            var machine = new GCodeMachine(profile, body);
            job(machine);
            machine.SwitchExhaustOff();

            Tool tool = machine.ActiveTool;
            string template = profile.FileHeaderFor(tool);
            var header = new List<string>();
            if (!string.IsNullOrWhiteSpace(template))
            {
                // Die Zeilenzahl hängt nicht vom eingesetzten Wert ab, deshalb zuerst mit Platzhalter zählen.
                int headerLines = GCodeMachine.Render(template, ("lines", "0")).Count;
                header = GCodeMachine.Render(template, Values(machine, headerLines + body.Lines.Count, origin));
            }
            return new GCodeFile(header.Concat(body.Lines).ToList(), profile.FileExtensionFor(tool), machine.Statistics,
                machine.MoveLines.Select(line => header.Count + line).ToList());
        }

        /// <summary>
        /// Speichert mit Zeilenende LF und ohne BOM, wie Snapmaker Luban. Mit CRLF erkennt Luban den Dateikopf nicht
        /// (header_type endet dann auf ein Wagenrücklaufzeichen) und meldet beim Start einen falschen Jobtyp.
        /// </summary>
        public void SaveTo(string path) => File.WriteAllText(path, ToText(), new System.Text.UTF8Encoding(false));

        /// <summary>Der ganze Inhalt mit Zeilenende LF, wie er gespeichert oder hochgeladen wird.</summary>
        public string ToText() => string.Join("\n", Lines) + "\n";

        private static (string, string)[] Values(GCodeMachine machine, int totalLines, string origin)
        {
            GCodeStatistics s = machine.Statistics;
            return new[]
            {
                ("lines", totalLines.ToString(CultureInfo.InvariantCulture)),
                ("time", Number(s.EstimatedSeconds)),
                ("min_x", Number(s.MinX)),
                ("max_x", Number(s.MaxX)),
                ("min_y", Number(s.MinY)),
                ("max_y", Number(s.MaxY)),
                ("min_z", Number(s.MinZ)),
                ("max_z", Number(s.MaxZ)),
                ("work_speed", s.WorkFeed.ToString(CultureInfo.InvariantCulture)),
                ("jog_speed", s.JogFeed.ToString(CultureInfo.InvariantCulture)),
                ("s", machine.Profile.EffectiveLaserPower().ToString(CultureInfo.InvariantCulture)),
                ("pct", machine.LaserPowerPercent.ToString(CultureInfo.InvariantCulture)),
                ("origin", string.IsNullOrEmpty(origin) ? "center" : origin),
            };
        }

        private static string Number(double value) =>
            double.IsNaN(value) ? "0" : Math.Round(value, 3).ToString(CultureInfo.InvariantCulture);
    }
}
