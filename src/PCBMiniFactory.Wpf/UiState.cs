using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace PCBMiniFactory.Wpf
{
    /// <summary>Was sich die Oberfläche zwischen zwei Starts merkt: letzte Platine, Speicherordner je Platine, Fensterlage.</summary>
    public sealed class UiState
    {
        private static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions { WriteIndented = true };

        public string LastBoard { get; set; }

        /// <summary>Zuletzt gewählter Ordner für den G-Code, je Pfad der Gerber-Daten.</summary>
        public Dictionary<string, string> SaveFolders { get; set; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        public double? Left { get; set; }
        public double? Top { get; set; }
        public double? Width { get; set; }
        public double? Height { get; set; }
        public bool Maximized { get; set; }

        /// <summary>Helligkeit der Fotos unter dem Motiv in %.</summary>
        public double? PhotoBrightness { get; set; }

        /// <summary>Früher lag der Materialtest neben der Zeichnung. Wird nur noch aus alten Dateien gelesen (SVG-App).</summary>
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
            // Übernahme aus der früheren recent.txt.
            if (state.LastBoard == null && legacyRecentPath != null)
            {
                try { if (File.Exists(legacyRecentPath)) state.LastBoard = File.ReadAllText(legacyRecentPath).Trim(); }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
            }
            return state;
        }

        /// <summary>Speichert; Fehler beim Schreiben werden übergangen, die Oberfläche läuft weiter.</summary>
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
