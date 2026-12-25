using System;
using System.IO;

namespace PCBMiniFactory.Tests
{
    internal static class TestData
    {
        public static string Fixture(params string[] parts) =>
            Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Fixtures", Path.Combine(parts));

        /// <summary>Temporary directory that is removed again on Dispose.</summary>
        public sealed class TempDirectory : IDisposable
        {
            public string Path { get; } =
                System.IO.Path.Combine(System.IO.Path.GetTempPath(), "pcbminifactory-" + Guid.NewGuid().ToString("N"));

            public TempDirectory() => Directory.CreateDirectory(Path);

            public void Dispose()
            {
                try { Directory.Delete(Path, true); }
                catch (IOException) { /* GerberLibrary leaves files open; stays in the temp folder. */ }
            }
        }
    }
}

