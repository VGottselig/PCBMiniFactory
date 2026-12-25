using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace PCBMiniFactory.Wpf
{
    /// <summary>What the user interface remembers between two starts: last board, save folder per board, window position.</summary>
    public sealed class UiState
    {
        private static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions { WriteIndented = true };

        public string LastBoard { get; set; }

        /// <summary>Folder last chosen for the G-code, per path of the Gerber data.</summary>
        public Dictionary<string, string> SaveFolders { get; set; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        public double? Left { get; set; }
        public double? Top { get; set; }
        public double? Width { get; set; }
        public double? Height { get; set; }
        public bool Maximized { get; set; }

        /// <summary>Brightness of the photos below the artwork in %.</summary>
        public double? PhotoBrightness { get; set; }

        /// <summary>The material test used to be kept next to the drawing. Only read from old files (SVG app).</summary>
        public Workflow.LaserMaterialTestSettings MaterialTest { get; set; }

        public static UiState Load(string path, string legacyRecentPath)
        {
            UiState state = null;
            try
            {
                if (File.Exists(path)) state = JsonSerializer.Deserialize<UiState>(File.ReadAllText(path), JsonOptions);
            }
            catch (Exception ex) when (ex is IOException || ex is JsonException || ex is UnauthorizedAccessException) { }
            state ??= new UiState();
            state.SaveFolders = new Dictionary<string, string>(state.SaveFolders ?? new Dictionary<string, string>(), StringComparer.OrdinalIgnoreCase);
            // Taken over from the former recent.txt.
            if (state.LastBoard == null && legacyRecentPath != null)
            {
                try { if (File.Exists(legacyRecentPath)) state.LastBoard = File.ReadAllText(legacyRecentPath).Trim(); }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
            }
            return state;
        }

        /// <summary>Saves; write errors are ignored, the user interface keeps running.</summary>
        public bool TrySave(string path)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.WriteAllText(path, JsonSerializer.Serialize(this, JsonOptions));
                return true;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                return false;
            }
        }
    }
}
