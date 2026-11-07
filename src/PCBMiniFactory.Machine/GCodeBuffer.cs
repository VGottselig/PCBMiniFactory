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

        public void SaveTo(string path) => File.WriteAllLines(path, _lines);
    }
}
