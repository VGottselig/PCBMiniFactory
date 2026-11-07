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
        public static MachineProfile FromJson(string json) =>
            JsonSerializer.Deserialize<MachineProfile>(json, Options) ?? throw new InvalidDataException("Das Profil ist leer.");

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
