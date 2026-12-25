using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace PCBMiniFactory.Machine
{
    /// <summary>
    /// Manages several machine profiles as individual JSON files and remembers the machine selected last.
    /// Location: &lt;root&gt;\machines\*.json and &lt;root&gt;\settings.json.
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

        /// <summary>
        /// Default location: the folder "data" next to the program if it exists (portable version),
        /// otherwise %APPDATA%\PCBMiniFactory.
        /// </summary>
        public static string DefaultRoot { get; } = RootFor(AppContext.BaseDirectory);

        public static string RootFor(string programFolder)
        {
            string portable = Path.Combine(programFolder, "data");
            return Directory.Exists(portable) ? portable
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PCBMiniFactory");
        }

        /// <summary>
        /// Path of a settings file in the default location. A file still under its former name is renamed first,
        /// so nothing the user entered is lost.
        /// </summary>
        public static string DataFile(string name, string formerName) => DataFile(DefaultRoot, name, formerName);

        public static string DataFile(string root, string name, string formerName)
        {
            string path = Path.Combine(root, name), former = Path.Combine(root, formerName);
            if (File.Exists(path) || !File.Exists(former)) return path;
            try { File.Move(former, path); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { return former; }
            return path;
        }

        public string Root { get; }

        public string MachinesFolder => Path.Combine(Root, MachinesFolderName);

        /// <summary>All profiles, sorted by name.</summary>
        public IReadOnlyList<MachineProfile> Profiles => _profiles;

        /// <summary>Files that could not be read, with the error text.</summary>
        public IReadOnlyList<string> LoadErrors => _loadErrors;

        public MachineProfile Selected { get; private set; }

        /// <summary>
        /// Opens the library. If it is empty, an existing single profile is taken over
        /// and the templates Marlin and Snapmaker A350T are created.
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

        /// <summary>Selects a machine and remembers the selection.</summary>
        public void Select(string name)
        {
            Selected = Find(name) ?? throw new ArgumentException("Unknown machine: " + name, nameof(name));
            WriteSelectedName(Selected.Name);
        }

        /// <summary>
        /// Saves a profile. With <paramref name="previousName"/> an existing profile is replaced,
        /// even if it was renamed. If it was selected, it stays selected.
        /// </summary>
        public void Save(MachineProfile profile, string previousName = null)
        {
            if (profile == null) throw new ArgumentNullException(nameof(profile));
            string name = profile.Name?.Trim();
            if (string.IsNullOrEmpty(name))
                throw new ArgumentException("The machine needs a name.", nameof(profile));
            profile = profile with { Name = name };

            bool renamed = previousName != null && !string.Equals(previousName, name, StringComparison.OrdinalIgnoreCase);
            bool exists = Find(name) != null;
            if (exists && (previousName == null || renamed))
                throw new ArgumentException("A machine named \"" + name + "\" already exists.", nameof(profile));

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

        /// <summary>Deletes a profile. The last machine cannot be deleted.</summary>
        public void Delete(string name)
        {
            var profile = Find(name) ?? throw new ArgumentException("Unknown machine: " + name, nameof(name));
            if (_profiles.Count == 1)
                throw new InvalidOperationException("The last machine cannot be deleted.");
            File.Delete(_paths[profile.Name]);
            bool wasSelected = ReferenceEquals(Selected, profile) || string.Equals(Selected?.Name, profile.Name, StringComparison.OrdinalIgnoreCase);
            Reload();
            if (wasSelected)
                Select(_profiles[0].Name);
            else
                Selected = Find(Selected.Name);
        }

        /// <summary>Free name based on a suggestion, e.g. "New machine 2".</summary>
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
                        _loadErrors.Add(file + ": the name \"" + profile.Name + "\" is used twice.");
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
            if (safe.Length == 0) safe = "Machine";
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
