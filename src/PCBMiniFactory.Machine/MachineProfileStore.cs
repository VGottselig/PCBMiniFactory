using System;
using System.IO;
using System.Text.Json;

namespace PCBMiniFactory.Machine
{
    /// <summary>Speichert und lädt Maschinenprofile als JSON.</summary>
    public static class MachineProfileStore
    {
        private static readonly JsonSerializerOptions Options = new JsonSerializerOptions
        {
            WriteIndented = true,
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        };

        /// <summary>Standardablage: %APPDATA%\PCBMiniFactory\machine-profile.json</summary>
        public static string DefaultPath =>
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PCBMiniFactory", "machine-profile.json");

        public static string ToJson(MachineProfile profile) => JsonSerializer.Serialize(profile, Options);

        /// <summary>Fehlende Einträge erhalten die Standardwerte.</summary>
        public static MachineProfile FromJson(string json)
        {
            var profile = JsonSerializer.Deserialize<MachineProfile>(json, Options) ?? throw new InvalidDataException("Das Profil ist leer.");
            return Upgrade(profile, json);
        }

        /// <summary>
        /// Ältere Snapmaker-Profile (vor „Leistung an den Fahrbefehlen“) auf die Luban-Art umstellen. Alle übrigen
        /// Werte des Anwenders bleiben, nur das feste „M4 S0“ und „origin: center“ werden ersetzt.
        /// </summary>
        private static MachineProfile Upgrade(MachineProfile profile, string json)
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.TryGetProperty(nameof(MachineProfile.LaserPowerOnMoves), out _)) return profile;
            bool snapmaker = (profile.LaserFileHeader ?? "").Contains("header_type") && (profile.LaserStartCommands ?? "").Contains("M2000");
            if (!snapmaker) return profile;

            var start = (profile.LaserStartCommands ?? "").Replace("\r", "").Split('\n');
            return profile with
            {
                LaserStartCommands = string.Join("\n", Array.FindAll(start, l => l.Trim() != "M4 S0" && l.Trim() != "M3 S0")),
                LaserFileHeader = profile.LaserFileHeader.Replace(";origin: center", ";origin: {origin}"),
                LaserPowerOnMoves = true,
                LaserMoveCommand = "G1 X{x} Y{y} S{s}",
                LaserConstantModeCommand = "M3 S0",
                LaserDynamicModeCommand = "M4 S0",
            };
        }

        public static void Save(MachineProfile profile, string path)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path)));
            File.WriteAllText(path, ToJson(profile));
        }

        public static MachineProfile Load(string path) => FromJson(File.ReadAllText(path));

        /// <summary>Lädt das Profil, falls vorhanden, sonst den Standard.</summary>
        public static MachineProfile LoadOrDefault(string path) =>
            File.Exists(path) ? Load(path) : MachineProfile.Default;
    }
}
