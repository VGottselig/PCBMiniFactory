using PCBMiniFactory.Core;

namespace PCBMiniFactory.Machine
{
    /// <summary>Maschinenabhängige Einstellungen. Die Standardwerte entsprechen dem bisherigen Verhalten.</summary>
    public sealed record MachineProfile
    {
        public static MachineProfile Default { get; } = new MachineProfile();

        /// <summary>Vorschub für Leerfahrten.</summary>
        public int TravelFeed { get; init; } = 2000;

        public string LaserOnCommand { get; init; } = "M106 S255";

        public string LaserOffCommand { get; init; } = "M107 S0";

        /// <summary>Wartezeit nach dem Einschalten, bevor sich die Achsen bewegen.</summary>
        public int LaserOnDelayMs { get; init; } = 100;

        public int LaserOffDelayMs { get; init; } = 150;

        /// <summary>Befehl zum Starten der Spindel. <c>null</c>: Die Spindel wird von Hand geschaltet.</summary>
        public string SpindleOnCommand { get; init; }

        public string SpindleOffCommand { get; init; }

        public int SpindleSpinUpMs { get; init; }

        /// <summary>Versatz des Lasers gegenüber den Werkstückkoordinaten.</summary>
        public Point2D LaserOffset { get; init; }

        /// <summary>Versatz der Spindel gegenüber den Werkstückkoordinaten.</summary>
        public Point2D SpindleOffset { get; init; }

        /// <summary>Höhe, auf die vor dem Referenzieren von Z gefahren wird.</summary>
        public double SafeZ { get; init; } = 14.0;

        public Point2D OffsetFor(Tool tool) => tool switch
        {
            Tool.Laser => LaserOffset,
            Tool.Spindle => SpindleOffset,
            _ => default,
        };
    }
}
