using System.Collections.Generic;
using System.IO;

namespace PCBMiniFactory.Machine
{
    /// <summary>Collects G-code in memory, e.g. for saving it as a file.</summary>
    public sealed class GCodeBuffer : IGCodeSink
    {
        private readonly List<string> _lines = new List<string>();

        public IReadOnlyList<string> Lines => _lines;

        public void Write(string line) => _lines.Add(line);

        /// <summary>
        /// Saves with LF line endings and without a BOM, like Snapmaker Luban. With CRLF, Luban does not recognise the file header
        /// (header_type then ends with a carriage return) and reports a wrong job type at the start.
        /// </summary>
        public void SaveTo(string path) => File.WriteAllText(path, string.Join("\n", _lines) + "\n", new System.Text.UTF8Encoding(false));
    }
}
