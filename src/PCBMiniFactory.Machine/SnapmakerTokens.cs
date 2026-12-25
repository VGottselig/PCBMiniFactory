using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace PCBMiniFactory.Machine
{
    /// <summary>
    /// Access tokens of the Snapmaker printers, by address: &lt;root&gt;\snapmaker-tokens.json. The app requests them itself.
    /// Both apps and all machine profiles for the same printer share them, because the printer remembers only a few.
    /// </summary>
    public sealed class SnapmakerTokens
    {
        private const string FileName = "snapmaker-tokens.json";
        private static readonly object Lock = new object();
        private readonly string _path;

        public SnapmakerTokens(string root) => _path = Path.Combine(root, FileName);

        public static SnapmakerTokens Default => new SnapmakerTokens(MachineLibrary.DefaultRoot);

        /// <summary>The token for this address; null if none is stored.</summary>
        public string Find(Uri address) => Read().TryGetValue(address.Authority, out var token) && !string.IsNullOrWhiteSpace(token) ? token : null;

        /// <summary>
        /// The token to connect with: the one stored for the address, otherwise the one entered in the profile by an
        /// earlier version; null if there is none.
        /// </summary>
        public string For(MachineProfile profile)
        {
            string stored = null;
            if (MachineConnections.IsDirect(profile))
            {
                try { stored = Find(SnapmakerConnection.NormalizeAddress(profile.SnapmakerUrl)); }
                catch (MachineConnectionException) { }
            }
            return stored ?? (string.IsNullOrWhiteSpace(profile?.SnapmakerToken) ? null : profile.SnapmakerToken.Trim());
        }

        public void Save(Uri address, string token)
        {
            lock (Lock)
            {
                var tokens = Read();
                if (tokens.TryGetValue(address.Authority, out var known) && known == token) return;
                tokens[address.Authority] = token;
                Directory.CreateDirectory(Path.GetDirectoryName(_path));
                // Via a second file, so that a crash cannot leave half a file behind.
                string temp = _path + ".tmp";
                File.WriteAllText(temp, JsonSerializer.Serialize(tokens, new JsonSerializerOptions { WriteIndented = true }));
                File.Move(temp, _path, true);
            }
        }

        private Dictionary<string, string> Read()
        {
            try
            {
                if (File.Exists(_path) && JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(_path)) is { } tokens) return tokens;
            }
            catch (Exception ex) when (ex is IOException || ex is JsonException || ex is UnauthorizedAccessException) { }
            return new Dictionary<string, string>();
        }
    }
}
