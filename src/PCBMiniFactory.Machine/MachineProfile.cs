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

        [Category("Bewegung"), DisplayName("Leerfahrt XY")]
        [Description("Eilgang ohne Bearbeitung, z. B. \"G0 X{x} Y{y}\". Leer: wie \"Fahren XY\".")]
        public string RapidMoveCommand { get; init; } = "";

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

        [Category("Laser"), DisplayName("Startbefehle")]
        [Description("Befehle zu Beginn eines Laserjobs, nach dem Programmstart.")]
        public string LaserStartCommands { get; init; } = "";

        [Category("Laser"), DisplayName("Dateikopf")]
        [Description("Kopf am Dateianfang. Platzhalter: {lines} {time} {min_x} {max_x} {min_y} {max_y} {min_z} {max_z} {work_speed} {jog_speed} {s} {pct}. Leer: kein Kopf.")]
        public string LaserFileHeader { get; init; } = "";

        [Category("Laser"), DisplayName("Dateiendung")]
        public string LaserFileExtension { get; init; } = ".gcode";

        [Category("Laser"), DisplayName("Laser ein")]
        [Description("{s}: Leistung, {pct}: Leistung in Prozent von 255.")]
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

        [Category("Laser"), DisplayName("Fokushöhe über Unterlage")]
        [Description("Z in mm, bei der der Laser auf die Unterlage (Z 0) scharf ist. Vor dem Brennen fährt er auf diese Höhe plus Materialstärke. Leer: kein Z, Höhe von Hand einstellen.")]
        public double? LaserFocusHeight { get; init; }

        [Category("Laser"), DisplayName("Versatz")]
        [Description("Versatz des Lasers gegenüber den Werkstückkoordinaten in mm.")]
        public Point2D LaserOffset { get; init; }

        [Category("Spindel"), DisplayName("Startbefehle")]
        [Description("Befehle zu Beginn eines Bohr- oder Fräsjobs, nach dem Programmstart.")]
        public string SpindleStartCommands { get; init; } = "";

        [Category("Spindel"), DisplayName("Dateikopf")]
        [Description("Wie beim Laser.")]
        public string SpindleFileHeader { get; init; } = "";

        [Category("Spindel"), DisplayName("Dateiendung")]
        public string SpindleFileExtension { get; init; } = ".gcode";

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

        [Category("Passstifte"), DisplayName("Mitte der Stifte")]
        [Description("Koordinate im G-Code, um die die Stifte symmetrisch sitzen. Die Stifte liegen auf einer Achse parallel zu Y; an ihr wird die Unterseite gespiegelt und die Platine zentriert.")]
        public Point2D PinCenter { get; init; } = new Point2D(175, 175);

        [Category("Passstifte"), DisplayName("Stiftabstände")]
        [Description("Abstand je Stiftpaar in mm, mehrere mit Semikolon getrennt, z. B. \"90; 150\". Jeder Rohling bekommt Löcher für alle Stifte, die unter ihm liegen.")]
        public string PinSpacings { get; init; } = "90";

        [Category("Passstifte"), DisplayName("Stiftdurchmesser")]
        [Description("mm")]
        public double PinDiameter { get; init; } = 3.0;

        [Category("Passstifte"), DisplayName("Rohlinge")]
        [Description("Breite quer zur Achse × Länge entlang der Achse in mm, mit Semikolon getrennt, z. B. \"160 x 100; 80 x 100\".")]
        public string BlankSizes { get; init; } = "160 x 100; 80 x 100; 50 x 160";

        public Point2D OffsetFor(Tool tool) => tool switch
        {
            Tool.Laser => LaserOffset,
            Tool.Spindle => SpindleOffset,
            _ => default,
        };

        public string FileHeaderFor(Tool tool) => tool switch
        {
            Tool.Laser => LaserFileHeader,
            Tool.Spindle => SpindleFileHeader,
            _ => "",
        };

        public string FileExtensionFor(Tool tool) => tool switch
        {
            Tool.Laser => LaserFileExtension,
            Tool.Spindle => SpindleFileExtension,
            _ => ".gcode",
        };

        public string StartCommandsFor(Tool tool) => tool switch
        {
            Tool.Laser => LaserStartCommands,
            Tool.Spindle => SpindleStartCommands,
            _ => "",
        };

        private const string SnapmakerHeader =
            ";Header Start\n" +
            ";header_type: {type}\n" +
            ";tool_head: {tool_head}\n" +
            ";machine: Snapmaker 2.0 A350\n" +
            ";gcode_flavor: marlin\n" +
            ";renderMethod: line\n" +
            ";max_power: {s}\n" +
            ";file_total_lines: {lines}\n" +
            ";estimated_time(s): {time}\n" +
            ";is_rotate: false\n" +
            ";diameter: 0\n" +
            ";max_x(mm): {max_x}\n" +
            ";max_y(mm): {max_y}\n" +
            ";max_z(mm): {max_z}\n" +
            ";max_b(mm): 0\n" +
            ";min_x(mm): {min_x}\n" +
            ";min_y(mm): {min_y}\n" +
            ";min_b(mm): 0\n" +
            ";min_z(mm): {min_z}\n" +
            ";work_speed(mm/minute): {work_speed}\n" +
            ";jog_speed(mm/minute): {jog_speed}\n" +
            ";power(%): {pct}\n" +
            ";work_size_x: 320\n" +
            ";work_size_y: 350\n" +
            ";origin: center\n" +
            ";Header End";

        /// <summary>
        /// Snapmaker A350T mit Laser- und CNC-Modul, abgeleitet aus Dateien von Snapmaker Luban 4.15.
        /// Der Nullpunkt wird am Gerät gesetzt, deshalb gibt es keine Referenzfahrt.
        /// </summary>
        public static MachineProfile SnapmakerA350T { get; } = new MachineProfile
        {
            Name = "Snapmaker A350T",
            CoordinateDecimals = 3,
            StartCommands = "G90\nG21",
            EndCommands = "",
            FeedCommand = "G1 F{f}",
            MoveCommand = "G1 X{x} Y{y}",
            RapidMoveCommand = "G0 X{x} Y{y}",
            MoveZCommand = "G1 Z{z}",
            HomeXYCommand = "",
            HomeZCommand = "",
            DwellCommand = "G4 P{ms}",
            WaitForMovesCommand = "M400",
            TravelFeed = 3000,
            LaserStartCommands = "M2000 W1 P100\nM2000 W2 P100\nM4 S0\nM9\nM2000 L23 P1",
            LaserFileHeader = SnapmakerHeader.Replace("{type}", "laser").Replace("{tool_head}", "levelOneLaserToolheadForSM2"),
            LaserFileExtension = ".nc",
            LaserOnCommand = "M3 P{pct} S{s}",
            LaserOffCommand = "M5",
            LaserOnDelayMs = 0,
            LaserOffDelayMs = 0,
            SpindleStartCommands = "",
            SpindleFileHeader = SnapmakerHeader.Replace("{type}", "cnc").Replace("{tool_head}", "standardCNCToolheadForSM2"),
            SpindleFileExtension = ".cnc",
            SpindleOnCommand = "M3 P100",
            SpindleOffCommand = "M5",
            SpindleSpinUpMs = 2000,
            // Der Nullpunkt wird am Gerät gesetzt: am einfachsten genau auf die Mitte der Stifte.
            PinCenter = new Point2D(0, 0),
        };
    }
}
