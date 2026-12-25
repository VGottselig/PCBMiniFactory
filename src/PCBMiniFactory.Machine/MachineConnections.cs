namespace PCBMiniFactory.Machine
{
    /// <summary>Chooses the connection entered in the machine profile. The direct one to the Snapmaker takes precedence.</summary>
    public static class MachineConnections
    {
        public static bool IsDirect(MachineProfile profile) => !string.IsNullOrWhiteSpace(profile?.SnapmakerUrl);

        public static bool IsConfigured(MachineProfile profile) => IsDirect(profile) || !string.IsNullOrWhiteSpace(profile?.OctoPrintUrl);

        /// <summary>Name of the target for the user interface.</summary>
        public static string TargetName(MachineProfile profile) => IsDirect(profile) ? "Snapmaker" : "OctoPrint";

        public static IMachineConnection Create(MachineProfile profile) => IsDirect(profile)
            ? new SnapmakerConnection(profile.SnapmakerUrl, profile.SnapmakerToken)
            : new OctoPrintConnection(profile.OctoPrintUrl, profile.OctoPrintApiKey);
    }
}
