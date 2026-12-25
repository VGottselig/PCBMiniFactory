using System;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace PCBMiniFactory.Machine
{
    /// <summary>
    /// Asks GitHub at most once a day whether there is a newer release. It only reports; nothing is downloaded or installed.
    /// Without a network it stays silent. Both apps share the settings and the last answer in &lt;root&gt;\updates.json.
    /// </summary>
    public sealed class UpdateCheck
    {
        private const string LatestUrl = "https://api.github.com/repos/VGottselig/PCBMiniFactory/releases/latest";
        public const string ProjectUrl = "https://github.com/VGottselig/PCBMiniFactory";
        private const string ReleaseUrl = ProjectUrl + "/releases/tag/v";
        private static readonly TimeSpan Interval = TimeSpan.FromDays(1);

        private readonly string _path;
        private readonly Func<CancellationToken, Task<string>> _fetch;

        /// <param name="fetch">Delivers GitHub's answer as JSON; null: ask GitHub.</param>
        public UpdateCheck(string root, Func<CancellationToken, Task<string>> fetch = null)
        {
            _path = Path.Combine(root, "updates.json");
            _fetch = fetch ?? AskGitHub;
        }

        private sealed record State
        {
            public bool Enabled { get; init; } = true;
            public DateTime? LastCheck { get; init; }
            public string Latest { get; init; }
        }

        /// <summary>Whether to ask at all. Setting it can fail with an <see cref="IOException"/> or <see cref="UnauthorizedAccessException"/>.</summary>
        public bool Enabled
        {
            get
            {
                try { return Load().Enabled; }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { return true; }
            }
            set
            {
                var state = Load();
                if (state.Enabled != value) Save(state with { Enabled = value });
            }
        }

        /// <summary>Version of a newer release, e.g. "0.2.0", or null. Local builds never report one. Does not throw because of network or file errors.</summary>
        public async Task<string> FindNewerAsync(string current, DateTime utcNow, CancellationToken cancel = default)
        {
            if (!TryParse(current, out var own, out bool preRelease) || own == new Version(0, 0, 0)) return null;
            State state;
            try { state = Load(); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { return null; }
            if (!state.Enabled) return null;
            // A last check in the future comes from a clock that was wrong.
            bool recent = state.LastCheck is DateTime last && last <= utcNow && utcNow - last < Interval;
            if (!recent)
            {
                try
                {
                    using var doc = JsonDocument.Parse(await _fetch(cancel));
                    string tag = doc.RootElement.GetProperty("tag_name").GetString();
                    if (TryParse(tag, out var found, out bool foundPreRelease) && !foundPreRelease)
                    {
                        // Read again: it may have been switched off meanwhile.
                        state = Load() with { LastCheck = utcNow, Latest = found.ToString(3) };
                        Save(state);
                    }
                }
                catch (Exception ex) when (ex is HttpRequestException || ex is OperationCanceledException || ex is JsonException
                    || ex is InvalidOperationException || ex is System.Collections.Generic.KeyNotFoundException || ex is IOException || ex is UnauthorizedAccessException)
                {
                    // Next attempt at the next start; until then the last known answer applies.
                }
            }
            if (!state.Enabled || !TryParse(state.Latest, out var latest, out _)) return null;
            return latest > own || latest == own && preRelease ? latest.ToString(3) : null;
        }

        /// <summary>Download page of a version. Built here instead of taken from the answer, so that only this address can be opened.</summary>
        public static string PageOf(string version) =>
            TryParse(version, out var v, out _) ? ReleaseUrl + v.ToString(3) : throw new ArgumentException("Not a version: " + version, nameof(version));

        private static bool TryParse(string text, out Version version, out bool preRelease)
        {
            var match = Regex.Match(text ?? "", @"\Av?([0-9]{1,6}\.[0-9]{1,6}\.[0-9]{1,6})(-[0-9A-Za-z.-]+)?(\+[0-9A-Za-z.-]+)?\z");
            version = match.Success ? Version.Parse(match.Groups[1].Value) : null;
            preRelease = match.Groups[2].Success;
            return match.Success;
        }

        private static async Task<string> AskGitHub(CancellationToken cancel)
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("PCBMiniFactory");   // GitHub requires one; no version, nothing about the user
            http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
            return await http.GetStringAsync(LatestUrl, cancel);
        }

        // A file that cannot be read right now must not be replaced by the default: it may say “off”.
        private State Load()
        {
            try
            {
                return File.Exists(_path) ? JsonSerializer.Deserialize<State>(File.ReadAllText(_path)) ?? new State() : new State();
            }
            catch (JsonException)
            {
                return new State();
            }
        }

        private void Save(State state)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path));
            File.WriteAllText(_path, JsonSerializer.Serialize(state, new JsonSerializerOptions { WriteIndented = true }));
        }
    }
}
