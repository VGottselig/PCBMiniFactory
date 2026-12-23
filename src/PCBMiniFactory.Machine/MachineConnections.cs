namespace PCBMiniFactory.Machine
{
    /// <summary>Wählt die Verbindung, die im Maschinenprofil eingetragen ist. Die direkte zum Snapmaker geht vor.</summary>
    public static class MachineConnections
    {
        public static bool IsDirect(MachineProfile profile) => !string.IsNullOrWhiteSpace(profile?.SnapmakerUrl);

        public static bool IsConfigured(MachineProfile profile) => IsDirect(profile) || !string.IsNullOrWhiteSpace(profile?.OctoPrintUrl);

        /// <summary>Name des Ziels für die Oberfläche.</summary>
        public static string TargetName(MachineProfile profile) => IsDirect(profile) ? "Snapmaker" : "OctoPrint";

        public static IMachineConnection Create(MachineProfile profile) => IsDirect(profile)
            ? new SnapmakerConnection(profile.SnapmakerUrl, profile.SnapmakerToken)
            : new OctoPrintConnection(profile.OctoPrintUrl, profile.OctoPrintApiKey);
    }
}
