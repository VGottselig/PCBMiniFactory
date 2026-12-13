using System.Collections.Generic;
using System.IO;

namespace PCBMiniFactory.Machine
{
    /// <summary>Sammelt G-Code im Speicher, etwa zum Speichern als Datei.</summary>
    public sealed class GCodeBuffer : IGCodeSink
    {
        private readonly List<string> _lines = new List<string>();

        public IReadOnlyList<string> Lines => _lines;

        public void Write(string line) => _lines.Add(line);

        /// <summary>
        /// Speichert mit Zeilenende LF und ohne BOM, wie Snapmaker Luban. Mit CRLF erkennt Luban den Dateikopf nicht
        /// (header_type endet dann auf ein Wagenrücklaufzeichen) und meldet beim Start einen falschen Jobtyp.
        /// </summary>
        public void SaveTo(string path) => File.WriteAllText(path, string.Join("\n", _lines) + "\n", new System.Text.UTF8Encoding(false));
    }
}
