using PCBMiniFactory.Core;
using System.ComponentModel;

namespace PCBMiniFactory.Machine
{
    /// <summary>
    /// Alle maschinenabhängigen Einstellungen. Befehle sind Vorlagen mit Platzhaltern in geschweiften Klammern;
    /// eine leere Vorlage erzeugt keine Ausgabe, mehrere Zeilen werden einzeln ausgegeben.
    /// Die Standardwerte entsprechen dem bisherigen G-Code für Marlin.
    /// </summary>
    public sealed record MachineProfile
    {
        public static MachineProfile Default { get; } = new MachineProfile();

        [Category("Allgemein"), DisplayName("Name")]
        [Description("Bezeichnung der Maschine.")]
        public string Name { get; init; } = "Marlin (Standard)";

        [Category("Allgemein"), DisplayName("Nachkommastellen")]
        [Description("Nachkommastellen für Koordinaten. Leer: so viele wie nötig, höchstens 6.")]
        public int? CoordinateDecimals { get; init; }

        [Category("Allgemein"), DisplayName("Programmstart")]
        [Description("Befehle zu Beginn jedes Jobs.")]
        public string StartCommands { get; init; } = "G90 ;Set to Absolute Positioning\nG21 ;Units to mm";

        [Category("Allgemein"), DisplayName("Programmende")]
        [Description("Befehle am Ende eines Laserjobs.")]
        public string EndCommands { get; init; } = "M18 ;Disable all stepper motors";

        [Category("Allgemein"), DisplayName("Werkzeugwechsel")]
        [Description("Ausgabe vor einem Job, wenn das Werkzeug wechselt, z. B. \"M0 {tool} montieren\". {tool}: Laser oder Spindel. Leer: keine.")]
        public string ToolChangeCommand { get; init; } = "";

        [Category("Bewegung"), DisplayName("Vorschub setzen")]
        [Description("{f}: Vorschub in mm/min.")]
        public string FeedCommand { get; init; } = "G1 F{f} ;Set feedrate to mm/min";

        [Category("Bewegung"), DisplayName("Fahren XY")]
        [Description("{x}, {y}: Zielposition in mm.")]
        public string MoveCommand { get; init; } = "G1 X{x} Y{y}";

        [Category("Bewegung"), DisplayName("Fahren Z")]
        [Description("{z}: Zielhöhe in mm.")]
        public string MoveZCommand { get; init; } = "G1 Z{z} ;Set Z";

        [Category("Bewegung"), DisplayName("Referenzfahrt XY")]
        public string HomeXYCommand { get; init; } = "G28 X0 Y0 ;Home the X and Y axes";

        [Category("Bewegung"), DisplayName("Referenzfahrt Z")]
        public string HomeZCommand { get; init; } = "G28 Z0 ;Home Z";

        [Category("Bewegung"), DisplayName("Warten")]
        [Description("{ms}: Wartezeit in Millisekunden.")]
        public string DwellCommand { get; init; } = "G4 P{ms} ;Pause";

        [Category("Bewegung"), DisplayName("Auf Bewegungsende warten")]
        [Description("Wird vor dem Schalten von Werkzeugen und nach Z-Fahrten ausgegeben. Leer: keine.")]
        public string WaitForMovesCommand { get; init; } = "M400 ;Wait for current moves to finish";

        [Category("Bewegung"), DisplayName("Vorschub Leerfahrt")]
        [Description("mm/min")]
        public int TravelFeed { get; init; } = 2000;

        [Category("Bewegung"), DisplayName("Sichere Höhe vor Z-Referenz")]
        [Description("mm")]
        public double SafeZ { get; init; } = 14.0;

        [Category("Laser"), DisplayName("Laser ein")]
        [Description("{s}: Leistung.")]
        public string LaserOnCommand { get; init; } = "M106 S{s} ;Laser ON";

        [Category("Laser"), DisplayName("Laser aus")]
        public string LaserOffCommand { get; init; } = "M107 S0 ;Laser OFF";

        [Category("Laser"), DisplayName("Leistung")]
        [Description("Wert für {s}, z. B. 255 bei Marlin-Lüfterausgang, 1000 bei GRBL.")]
        public int LaserPower { get; init; } = 255;

        [Category("Laser"), DisplayName("Wartezeit nach Ein")]
        [Description("ms, bevor sich die Achsen bewegen.")]
        public int LaserOnDelayMs { get; init; } = 100;

        [Category("Laser"), DisplayName("Wartezeit nach Aus")]
        [Description("ms")]
        public int LaserOffDelayMs { get; init; } = 150;

        [Category("Laser"), DisplayName("Versatz")]
        [Description("Versatz des Lasers gegenüber den Werkstückkoordinaten in mm.")]
        public Point2D LaserOffset { get; init; }

        [Category("Spindel"), DisplayName("Spindel ein")]
        [Description("Leer: Die Spindel wird von Hand geschaltet.")]
        public string SpindleOnCommand { get; init; } = "M106 S255 ;Spindle ON";

        [Category("Spindel"), DisplayName("Spindel aus")]
        public string SpindleOffCommand { get; init; } = "M107 S0 ;Spindle OFF";

        [Category("Spindel"), DisplayName("Anlaufzeit")]
        [Description("ms vor dem ersten Eintauchen.")]
        public int SpindleSpinUpMs { get; init; } = 2000;

        [Category("Spindel"), DisplayName("Versatz")]
        [Description("Versatz der Spindel gegenüber den Werkstückkoordinaten in mm.")]
        public Point2D SpindleOffset { get; init; }

        public Point2D OffsetFor(Tool tool) => tool switch
        {
            Tool.Laser => LaserOffset,
            Tool.Spindle => SpindleOffset,
            _ => default,
        };
    }
}
