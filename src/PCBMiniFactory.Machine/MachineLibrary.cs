using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace PCBMiniFactory.Machine
{
    /// <summary>
    /// Verwaltet mehrere Maschinenprofile als einzelne JSON-Dateien und merkt sich die zuletzt gewählte Maschine.
    /// Ablage: &lt;Wurzel&gt;\machines\*.json und &lt;Wurzel&gt;\settings.json.
    /// </summary>
    public sealed class MachineLibrary
    {
        private const string MachinesFolderName = "machines";
        private const string SettingsFileName = "settings.json";
        private const string LegacyProfileFileName = "machine-profile.json";

        private readonly Dictionary<string, string> _paths = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private readonly List<MachineProfile> _profiles = new List<MachineProfile>();
        private readonly List<string> _loadErrors = new List<string>();

        private MachineLibrary(string root)
        {
            Root = root;
        }

        /// <summary>Standardablage: %APPDATA%\PCBMiniFactory</summary>
        public static string DefaultRoot =>
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PCBMiniFactory");

        public string Root { get; }

        public string MachinesFolder => Path.Combine(Root, MachinesFolderName);

        /// <summary>Alle Profile, nach Name sortiert.</summary>
        public IReadOnlyList<MachineProfile> Profiles => _profiles;

        /// <summary>Dateien, die nicht gelesen werden konnten, mit Fehlertext.</summary>
        public IReadOnlyList<string> LoadErrors => _loadErrors;

        public MachineProfile Selected { get; private set; }

        /// <summary>
        /// Öffnet die Bibliothek. Ist sie leer, wird ein bisheriges Einzelprofil übernommen
        /// und die Vorlagen Marlin und Snapmaker A350T angelegt.
        /// </summary>
        public static MachineLibrary Open(string root)
        {
            var library = new MachineLibrary(root);
            Directory.CreateDirectory(library.MachinesFolder);
            if (!Directory.EnumerateFiles(library.MachinesFolder, "*.json").Any())
                library.Seed();
            library.Reload();
            library.Selected = library.Find(library.ReadSelectedName()) ?? library._profiles.FirstOrDefault();
            return library;
        }

        public MachineProfile Find(string name) =>
            name == null ? null : _profiles.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));

        /// <summary>Wählt eine Maschine und merkt sich die Auswahl.</summary>
        public void Select(string name)
        {
            Selected = Find(name) ?? throw new ArgumentException("Unbekannte Maschine: " + name, nameof(name));
            WriteSelectedName(Selected.Name);
        }

        /// <summary>
        /// Speichert ein Profil. Mit <paramref name="previousName"/> wird ein bestehendes Profil ersetzt,
        /// auch wenn es umbenannt wurde. War es ausgewählt, bleibt es ausgewählt.
        /// </summary>
        public void Save(MachineProfile profile, string previousName = null)
        {
            if (profile == null) throw new ArgumentNullException(nameof(profile));
            string name = profile.Name?.Trim();
            if (string.IsNullOrEmpty(name))
                throw new ArgumentException("Die Maschine braucht einen Namen.", nameof(profile));
            profile = profile with { Name = name };

            bool renamed = previousName != null && !string.Equals(previousName, name, StringComparison.OrdinalIgnoreCase);
            bool exists = Find(name) != null;
            if (exists && (previousName == null || renamed))
                throw new ArgumentException("Eine Maschine mit dem Namen \"" + name + "\" gibt es schon.", nameof(profile));

            bool wasSelected = Selected != null && previousName != null
                && string.Equals(Selected.Name, previousName, StringComparison.OrdinalIgnoreCase);

            string path = previousName != null && !renamed && _paths.TryGetValue(previousName, out var existing)
                ? existing
                : UniquePath(name);
            MachineProfileStore.Save(profile, path);
            if (renamed && _paths.TryGetValue(previousName, out var oldPath) && !string.Equals(oldPath, path, StringComparison.OrdinalIgnoreCase))
                File.Delete(oldPath);

            Reload();
            if (wasSelected || Selected == null)
                Select(name);
            else
                Selected = Find(Selected.Name);
        }

        /// <summary>Löscht ein Profil. Die letzte Maschine kann nicht gelöscht werden.</summary>
        public void Delete(string name)
        {
            var profile = Find(name) ?? throw new ArgumentException("Unbekannte Maschine: " + name, nameof(name));
            if (_profiles.Count == 1)
                throw new InvalidOperationException("Die letzte Maschine kann nicht gelöscht werden.");
            File.Delete(_paths[profile.Name]);
            bool wasSelected = ReferenceEquals(Selected, profile) || string.Equals(Selected?.Name, profile.Name, StringComparison.OrdinalIgnoreCase);
            Reload();
            if (wasSelected)
                Select(_profiles[0].Name);
            else
                Selected = Find(Selected.Name);
        }

        /// <summary>Freier Name auf Basis eines Vorschlags, z. B. "Neue Maschine 2".</summary>
        public string UniqueName(string suggestion)
        {
            if (Find(suggestion) == null) return suggestion;
            for (int i = 2; ; i++)
            {
                string candidate = suggestion + " " + i;
                if (Find(candidate) == null) return candidate;
            }
        }

        private void Seed()
        {
            string legacy = Path.Combine(Root, LegacyProfileFileName);
            var seeds = new List<MachineProfile>();
            if (File.Exists(legacy))
            {
                try
                {
                    seeds.Add(MachineProfileStore.Load(legacy));
                }
                catch (Exception ex) when (ex is IOException || ex is JsonException || ex is UnauthorizedAccessException)
                {
                    _loadErrors.Add(legacy + ": " + ex.Message);
                }
            }
            foreach (var template in new[] { MachineProfile.Default, MachineProfile.SnapmakerA350T })
            {
                if (!seeds.Any(p => string.Equals(p.Name, template.Name, StringComparison.OrdinalIgnoreCase)))
                    seeds.Add(template);
            }
            foreach (var profile in seeds)
                MachineProfileStore.Save(profile, UniquePath(profile.Name));
            if (seeds.Count > 0)
                WriteSelectedName(seeds[0].Name);
        }

        private void Reload()
        {
            _profiles.Clear();
            _paths.Clear();
            foreach (var file in Directory.EnumerateFiles(MachinesFolder, "*.json").OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
            {
                try
                {
                    var profile = MachineProfileStore.Load(file);
                    if (string.IsNullOrWhiteSpace(profile.Name))
                        profile = profile with { Name = Path.GetFileNameWithoutExtension(file) };
                    if (_paths.ContainsKey(profile.Name))
                    {
                        _loadErrors.Add(file + ": Name \"" + profile.Name + "\" ist doppelt vergeben.");
                        continue;
                    }
                    _paths[profile.Name] = file;
                    _profiles.Add(profile);
                }
                catch (Exception ex) when (ex is IOException || ex is JsonException || ex is UnauthorizedAccessException)
                {
                    _loadErrors.Add(file + ": " + ex.Message);
                }
            }
            _profiles.Sort((a, b) => StringComparer.CurrentCultureIgnoreCase.Compare(a.Name, b.Name));
        }

        private string UniquePath(string name)
        {
            string safe = string.Concat(name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c)).Trim();
            if (safe.Length == 0) safe = "Maschine";
            string path = Path.Combine(MachinesFolder, safe + ".json");
            for (int i = 2; File.Exists(path); i++)
                path = Path.Combine(MachinesFolder, safe + " " + i + ".json");
            return path;
        }

        private string SettingsPath => Path.Combine(Root, SettingsFileName);

        private string ReadSelectedName()
        {
            try
            {
                if (!File.Exists(SettingsPath)) return null;
                using var doc = JsonDocument.Parse(File.ReadAllText(SettingsPath));
                return doc.RootElement.TryGetProperty("SelectedMachine", out var value) ? value.GetString() : null;
            }
            catch (Exception ex) when (ex is IOException || ex is JsonException || ex is UnauthorizedAccessException || ex is InvalidOperationException)
            {
                return null;
            }
        }

        private void WriteSelectedName(string name)
        {
            Directory.CreateDirectory(Root);
            File.WriteAllText(SettingsPath, JsonSerializer.Serialize(new { SelectedMachine = name }, new JsonSerializerOptions { WriteIndented = true }));
        }
    }
}
