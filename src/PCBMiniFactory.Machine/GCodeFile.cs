using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace PCBMiniFactory.Machine
{
    /// <summary>A finished G-code program with file header, as it is saved.</summary>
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

        /// <summary>File extension from the profile for the tool used, with the dot.</summary>
        public string Extension { get; }

        public GCodeStatistics Statistics { get; }

        /// <summary>
        /// For each move the line of its command, counted from 1, in the same order as the moves of a
        /// <see cref="SimulatedMachine"/> for the same job.
        /// </summary>
        public IReadOnlyList<int> MoveLines { get; }

        /// <summary>Runs a job and puts the file header of the tool used in front of it.</summary>
        /// <param name="origin">Position of the origin for the placeholder {origin}, as in Luban: center, bottom-left …</param>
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
                // The number of lines does not depend on the inserted value, so count with the placeholder first.
                int headerLines = GCodeMachine.Render(template, ("lines", "0")).Count;
                header = GCodeMachine.Render(template, Values(machine, headerLines + body.Lines.Count, origin));
            }
            return new GCodeFile(header.Concat(body.Lines).ToList(), profile.FileExtensionFor(tool), machine.Statistics,
                machine.MoveLines.Select(line => header.Count + line).ToList());
        }

        /// <summary>
        /// Saves with LF line endings and without a BOM, like Snapmaker Luban. With CRLF, Luban does not recognise the file header
        /// (header_type then ends with a carriage return) and reports a wrong job type at the start.
        /// </summary>
        public void SaveTo(string path) => File.WriteAllText(path, ToText(), new System.Text.UTF8Encoding(false));

        /// <summary>The whole content with LF line endings, as it is saved or uploaded.</summary>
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
