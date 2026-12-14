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
            bool snapmaker = (profile.LaserFileHeader ?? "").Contains("header_type") && (profile.LaserStartCommands ?? "").Contains("M2000");
            if (!snapmaker) return profile;
            if (!doc.RootElement.TryGetProperty(nameof(MachineProfile.LaserPowerOnMoves), out _))
                profile = UpgradePowerOnMoves(profile);
            if (!doc.RootElement.TryGetProperty(nameof(MachineProfile.CompactMoves), out _))
                profile = UpgradeLubanFormat(profile);
            // Start über sm2uploader überspringt Einrichtung und Materialmessung am Touchscreen: nur hochladen.
            if (!doc.RootElement.TryGetProperty(nameof(MachineProfile.OctoPrintRemoteStart), out _))
                profile = profile with { OctoPrintRemoteStart = false };
            // Profile vor den Gehäuse-Optionen: Licht und Abzug des Snapmaker-Gehäuses eintragen.
            if (!doc.RootElement.TryGetProperty(nameof(MachineProfile.LightOnCommand), out _))
                profile = profile with { LightOnCommand = MachineProfile.SnapmakerLightOnCommand };
            if (!doc.RootElement.TryGetProperty(nameof(MachineProfile.ExhaustOnCommand), out _))
                profile = profile with { ExhaustOnCommand = MachineProfile.SnapmakerExhaustOnCommand };
            return profile;
        }

        /// <summary>
        /// Snapmaker-Profile vor der Luban-Schreibweise: knappe Befehle, G0 mit eigenem Vorschub, zwei Nachkommastellen,
        /// Ende wie bei Luban, Laserkopf wie in Luban eingestellt. Nur die bisherigen festen Werte werden ersetzt.
        /// </summary>
        private static MachineProfile UpgradeLubanFormat(MachineProfile profile)
        {
            string header = profile.LaserFileHeader.Replace("levelOneLaserToolheadForSM2", MachineProfile.SnapmakerLaserToolHead);
            if (header.TrimEnd().EndsWith(";Header End", StringComparison.Ordinal))
                header = header.TrimEnd() + "\n" + MachineProfile.SnapmakerLaserStartComments;
            return profile with
            {
                LaserFileHeader = header,
                CoordinateDecimals = profile.CoordinateDecimals == 3 ? 2 : profile.CoordinateDecimals,
                EndCommands = string.IsNullOrWhiteSpace(profile.EndCommands) ? MachineProfile.SnapmakerLaserEndCommands : profile.EndCommands,
                LaserOffCommand = profile.LaserOffCommand?.Trim() == "M5" ? "M5 S0" : profile.LaserOffCommand,
                RapidFeedCommand = string.IsNullOrWhiteSpace(profile.RapidFeedCommand) ? "G0 F{f}" : profile.RapidFeedCommand,
                CompactMoves = true,
                LaserEndAtCenter = true,
            };
        }

        private static MachineProfile UpgradePowerOnMoves(MachineProfile profile)
        {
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
