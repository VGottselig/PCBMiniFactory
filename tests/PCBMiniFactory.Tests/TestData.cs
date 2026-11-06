using System;
using System.IO;

namespace PCBMiniFactory.Tests
{
    internal static class TestData
    {
        public static string Fixture(params string[] parts) =>
            Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Fixtures", Path.Combine(parts));

        public static string Golden(string name) =>
            Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Golden", name);

        /// <summary>Temporäres Verzeichnis, das beim Dispose wieder entfernt wird.</summary>
        public sealed class TempDirectory : IDisposable
        {
            public string Path { get; } =
                System.IO.Path.Combine(System.IO.Path.GetTempPath(), "pcbminifactory-" + Guid.NewGuid().ToString("N"));

            public TempDirectory() => Directory.CreateDirectory(Path);

            public void Dispose()
            {
                try { Directory.Delete(Path, true); }
                catch (IOException) { /* GerberLibrary laesst Dateien offen; bleibt im Temp-Ordner liegen. */ }
            }
        }
    }
}

