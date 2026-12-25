using System;
using System.IO;
using System.Text.Json;

namespace PCBMiniFactory.Machine
{
    /// <summary>Saves and loads machine profiles as JSON.</summary>
    public static class MachineProfileStore
    {
        private static readonly JsonSerializerOptions Options = new JsonSerializerOptions
        {
            WriteIndented = true,
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        };

        /// <summary>Default location: machine-profile.json in <see cref="MachineLibrary.DefaultRoot"/></summary>
        public static string DefaultPath => Path.Combine(MachineLibrary.DefaultRoot, "machine-profile.json");

        public static string ToJson(MachineProfile profile) => JsonSerializer.Serialize(profile, Options);

        /// <summary>Missing entries get the default values.</summary>
        public static MachineProfile FromJson(string json)
        {
            var profile = JsonSerializer.Deserialize<MachineProfile>(json, Options) ?? throw new InvalidDataException("The profile is empty.");
            return Upgrade(profile, json);
        }

        /// <summary>
        /// Convert older Snapmaker profiles (before "Power on the move commands") to the Luban style. All other
        /// values of the user stay; only the fixed "M4 S0" and "origin: center" are replaced.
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
            // Starting via sm2uploader skips setup and material measuring on the touchscreen: only upload.
            if (!doc.RootElement.TryGetProperty(nameof(MachineProfile.OctoPrintRemoteStart), out _))
                profile = profile with { OctoPrintRemoteStart = false };
            // Profiles from before the enclosure options: enter light and exhaust of the Snapmaker enclosure.
            if (!doc.RootElement.TryGetProperty(nameof(MachineProfile.LightOnCommand), out _))
                profile = profile with { LightOnCommand = MachineProfile.SnapmakerLightOnCommand };
            if (!doc.RootElement.TryGetProperty(nameof(MachineProfile.ExhaustOnCommand), out _))
                profile = profile with { ExhaustOnCommand = MachineProfile.SnapmakerExhaustOnCommand };
            return profile;
        }

        /// <summary>
        /// Snapmaker profiles from before the Luban notation: compact commands, G0 with its own feed rate, two decimals,
        /// end as in Luban, laser head set up as in Luban. Only the previous fixed values are replaced.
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

        /// <summary>Loads the profile if there is one, otherwise the default.</summary>
        public static MachineProfile LoadOrDefault(string path) =>
            File.Exists(path) ? Load(path) : MachineProfile.Default;
    }
}
