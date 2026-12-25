namespace PCBMiniFactory.Machine
{
    /// <summary>Chooses the connection entered in the machine profile. The direct one to the Snapmaker takes precedence.</summary>
    public static class MachineConnections
    {
        public static bool IsDirect(MachineProfile profile) => !string.IsNullOrWhiteSpace(profile?.SnapmakerUrl);

        public static bool IsConfigured(MachineProfile profile) => IsDirect(profile) || !string.IsNullOrWhiteSpace(profile?.OctoPrintUrl);

        /// <summary>Name of the target for the user interface.</summary>
        public static string TargetName(MachineProfile profile) => IsDirect(profile) ? "Snapmaker" : "OctoPrint";

        /// <param name="tokens">Stored Snapmaker tokens, otherwise those in the settings folder.</param>
        /// <param name="newToken">Request a new token from the Snapmaker, even if one is stored.</param>
        public static IMachineConnection Create(MachineProfile profile, SnapmakerTokens tokens = null, bool newToken = false) => IsDirect(profile)
            ? Snapmaker(profile, tokens ?? SnapmakerTokens.Default, newToken)
            : new OctoPrintConnection(profile.OctoPrintUrl, profile.OctoPrintApiKey);

        private static SnapmakerConnection Snapmaker(MachineProfile profile, SnapmakerTokens tokens, bool newToken)
        {
            var connection = new SnapmakerConnection(profile.SnapmakerUrl, newToken ? null : tokens.For(profile));
            connection.TokenAccepted += token => tokens.Save(connection.Address, token);
            return connection;
        }
    }
}
