using System;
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

        [Category("Bewegung"), DisplayName("Vorschub Leerfahrt setzen")]
        [Description("Eigener Vorschub für G0, z. B. \"G0 F{f}\" bei Snapmaker. Dann wird jeder Vorschub nur ausgegeben, wenn er sich ändert. Leer: Leerfahrten mit \"Vorschub setzen\".")]
        public string RapidFeedCommand { get; init; } = "";

        [Category("Bewegung"), DisplayName("Knappe Schreibweise")]
        [Description("Wie Snapmaker Luban: X und Y nur, wenn sie sich ändern; die Laserleistung nur in der ersten Arbeitsbewegung nach einer Leerfahrt oder wenn sie sich ändert; kein Warten von 0 ms.")]
        public bool CompactMoves { get; init; }

        [Category("Bewegung"), DisplayName("Fahren Z")]
        [Description("{z}: Zielhöhe in mm.")]
        public string MoveZCommand { get; init; } = "G1 Z{z} ;Set Z";

        [Category("Bewegung"), DisplayName("Referenzfahrt XY")]
        public string HomeXYCommand { get; init; } = "G28 X0 Y0 ;Home the X and Y axes";

        [Category("Bewegung"), DisplayName("Referenzfahrt Z")]
        public string HomeZCommand { get; init; } = "G28 Z0 ;Home Z";

        [Category("Bewegung"), DisplayName("Warten")]
        [Description("{ms}: Wartezeit in Millisekunden, {sec}: in Sekunden (GRBL, LinuxCNC).")]
        public string DwellCommand { get; init; } = "G4 P{ms} ;Pause";

        [Category("Bewegung"), DisplayName("Auf Bewegungsende warten")]
        [Description("Wird vor dem Schalten von Werkzeugen und nach Z-Fahrten ausgegeben. Leer: keine.")]
        public string WaitForMovesCommand { get; init; } = "M400 ;Wait for current moves to finish";

        [Category("Bewegung"), DisplayName("Vorschub Leerfahrt")]
        [Description("mm/min")]
        public int TravelFeed { get; init; } = 2000;

        [Category("Bewegung"), DisplayName("Schraffurwinkel (°)")]
        [Description("Richtung der Linien beim Füllen von Flächen, 0 = entlang X. Gilt für alle Laser- und Frässchritte beider Apps.")]
        public double HatchAngle { get; init; }

        [Category("Bewegung"), DisplayName("Sichere Höhe vor Z-Referenz")]
        [Description("mm")]
        public double SafeZ { get; init; } = 14.0;

        [Category("Laser"), DisplayName("Startbefehle")]
        [Description("Befehle zu Beginn eines Laserjobs, nach dem Programmstart.")]
        public string LaserStartCommands { get; init; } = "";

        [Category("Laser"), DisplayName("Dateikopf")]
        [Description("Kopf am Dateianfang. Platzhalter: {lines} {time} {min_x} {max_x} {min_y} {max_y} {min_z} {max_z} {work_speed} {jog_speed} {s} {pct} {origin}. Leer: kein Kopf.")]
        public string LaserFileHeader { get; init; } = "";

        [Category("Laser"), DisplayName("Dateiendung")]
        public string LaserFileExtension { get; init; } = ".gcode";

        [Category("Laser"), DisplayName("Laser ein")]
        [Description("{s}: Leistung, {pct}: Leistung in Prozent von 255.")]
        public string LaserOnCommand { get; init; } = "M106 S{s} ;Laser ON";

        [Category("Laser"), DisplayName("Laser aus")]
        [Description("Mit „Leistung an den Fahrbefehlen“ nur einmal am Ende eines Laserjobs.")]
        public string LaserOffCommand { get; init; } = "M107 S0 ;Laser OFF";

        [Category("Laser"), DisplayName("Leistung an den Fahrbefehlen")]
        [Description("Wie Snapmaker Luban: Der Laser wird je Job einmal eingeschaltet, jede Arbeitsbewegung trägt ihre Leistung (Laser-Fahrbefehl), Leerfahrten brennen nicht. Kein Anhalten und Schalten an jedem Bahnanfang. Aus: „Laser ein“ und „Laser aus“ je Bahn.")]
        public bool LaserPowerOnMoves { get; init; }

        [Category("Laser"), DisplayName("Laser-Fahrbefehl")]
        [Description("Nur mit „Leistung an den Fahrbefehlen“. {x} {y} {s}; bei Bewegungen ohne Brennen ist {s} 0.")]
        public string LaserMoveCommand { get; init; } = "G1 X{x} Y{y} S{s}";

        [Category("Laser"), DisplayName("Konstante Leistung einschalten")]
        [Description("Zu Beginn eines Laserjobs mit konstanter Leistung, z. B. M3 S0. Sind beide Felder leer, kennt die Maschine den Unterschied nicht.")]
        public string LaserConstantModeCommand { get; init; } = "";

        [Category("Laser"), DisplayName("Dynamische Leistung einschalten")]
        [Description("Zu Beginn eines Laserjobs mit dynamischer Leistung: Sie folgt der Geschwindigkeit, Ecken werden nicht dunkler. Z. B. M4 S0.")]
        public string LaserDynamicModeCommand { get; init; } = "";

        [Category("Laser"), DisplayName("Konstante Leistung beim Gravieren")]
        [Description("An: immer die eingestellte Leistung. Aus: Sie folgt der Geschwindigkeit, Ecken und Zeilenenden werden nicht dunkler. Gilt für alle Schritte, die Flächen füllen oder gravieren, in beiden Apps und im Materialtest.")]
        public bool EngraveConstantPower { get; init; }

        [Category("Laser"), DisplayName("Konstante Leistung beim Schneiden")]
        [Description("An: immer die eingestellte Leistung, gleichmäßig tief. Gilt für Linien zum Schneiden, die Lötpastenschablone und den Materialtest.")]
        public bool CutConstantPower { get; init; } = true;

        [Category("Laser"), DisplayName("Leistung")]
        [Description("Wert für {s}, z. B. 255 bei Marlin-Lüfterausgang, 1000 bei GRBL.")]
        public int LaserPower { get; init; } = 255;

        [Category("Laser"), DisplayName("Breite des Laserpunkts")]
        [Description("mm. So breit ist eine Laserlinie. Gilt für alle Laserschritte beider Apps und bestimmt den Abstand der Bahnen.")]
        public double LaserSpotWidth { get; init; } = 0.075;

        [Category("Laser"), DisplayName("Leistung beim Probelauf (%)")]
        [Description("Beim Start aus der App (Snapmaker direkt): So hell ist der Laserpunkt beim Probelauf, 0 bis 10. Gilt für alle Schritte. Empfindliches Material kann Spuren bekommen.")]
        public int LaserDryRunPower { get; init; } = 3;

        /// <summary>Die Probelauf-Leistung im erlaubten Bereich, 0 bis 10 %.</summary>
        public int DryRunPercent() => Math.Clamp(LaserDryRunPower, 0, 10);

        /// <summary>Obergrenze für {s}, egal was ein Schritt einstellt; nur für den Probelauf gesetzt, wird nie gespeichert.</summary>
        [Browsable(false), System.Text.Json.Serialization.JsonIgnore]
        public int? LaserPowerLimit { get; init; }

        /// <summary>Die Leistung, die wirklich ausgegeben wird.</summary>
        public int EffectiveLaserPower() => LaserPowerLimit is int limit ? Math.Min(LaserPower, limit) : LaserPower;

        [Category("Laser"), DisplayName("Wartezeit nach Ein")]
        [Description("ms, bevor sich die Achsen bewegen.")]
        public int LaserOnDelayMs { get; init; } = 100;

        [Category("Laser"), DisplayName("Wartezeit nach Aus")]
        [Description("ms")]
        public int LaserOffDelayMs { get; init; } = 150;

        [Category("Laser"), DisplayName("Fokushöhe über Unterlage")]
        [Description("Z in mm, bei der der Laser auf die Unterlage (Z 0) scharf ist. Vor dem Brennen fährt er auf diese Höhe plus Materialstärke. Leer: kein Z, Höhe von Hand einstellen.")]
        public double? LaserFocusHeight { get; init; }

        [Category("Laser"), DisplayName("Fokus-Korrektur")]
        [Description("mm, nur beim Start aus der App (Snapmaker direkt): Der Kopf steht um so viel höher (+) oder tiefer (-) als Fokus + Materialstärke. Die Kalibrierung im Gerät bleibt unberührt. Höchstens 10.")]
        public double LaserFocusCorrection { get; init; }

        /// <summary>
        /// Nur für den Start aus der App, wird nicht gespeichert: Z zählt ab der Höhe, auf der der Kopf beim Start steht,
        /// und wird relativ gefahren (G91). So spielt der Z-Nullpunkt vom Touchscreen keine Rolle.
        /// </summary>
        [System.Text.Json.Serialization.JsonIgnore]
        public bool LaserZFromStart { get; init; }

        [Category("Laser"), DisplayName("Am Ende zur Mitte fahren")]
        [Description("Wie Snapmaker Luban: Nach dem letzten Brennen fährt der Laser zur Mitte des Motivs.")]
        public bool LaserEndAtCenter { get; init; }

        [Category("Laser"), DisplayName("Versatz")]
        [Description("Versatz des Lasers gegenüber den Werkstückkoordinaten in mm.")]
        public Point2D LaserOffset { get; init; }

        [Category("OctoPrint"), DisplayName("Adresse")]
        [Description("z. B. http://octopi.local oder http://192.168.1.50. Leer: keine Anbindung, der Knopf „An OctoPrint senden“ erscheint nicht.")]
        public string OctoPrintUrl { get; init; } = "";

        [Category("OctoPrint"), DisplayName("API-Schlüssel")]
        [Description("In OctoPrint unter Einstellungen → Anwendungsschlüssel (oder API) erzeugen. Wird unverschlüsselt im Maschinenprofil gespeichert. Für sm2uploader (Snapmaker) leer lassen.")]
        public string OctoPrintApiKey { get; init; } = "";

        [Category("OctoPrint"), DisplayName("Aus der App starten")]
        [Description("An: Beim Senden lässt sich der Job gleich starten. Aus: nur hochladen, gestartet wird am Gerät. Beim Snapmaker aus, weil ein Start über sm2uploader die Einrichtung und die Messung der Materialdicke am Touchscreen überspringt.")]
        public bool OctoPrintRemoteStart { get; init; } = true;

        [Category("Snapmaker direkt"), DisplayName("Adresse")]
        [Description("z. B. http://snapmaker.local:8080. Damit verbindet sich die App direkt, zeigt die Position und lädt ohne sm2uploader hoch; geht vor OctoPrint. Leer: keine direkte Verbindung.")]
        public string SnapmakerUrl { get; init; } = "";

        [Category("Snapmaker direkt"), DisplayName("Token")]
        [Description("Der feste, am Touchscreen schon bestätigte Token. Wird unverschlüsselt im Maschinenprofil gespeichert. Ohne ihn verbindet sich die App nicht, denn der Drucker würde einen neuen anlegen und einen bestehenden verdrängen.")]
        public string SnapmakerToken { get; init; } = "";

        [Category("Gehäuse"), DisplayName("Licht an")]
        [Description("Befehl für die Beleuchtung im Gehäuse, z. B. \"M1010 S3 P100\" beim Snapmaker. Leer: Die Maschine kann es nicht.")]
        public string LightOnCommand { get; init; } = "";

        [Category("Gehäuse"), DisplayName("Licht beim Start einschalten")]
        [Description("Zu Beginn jedes Jobs „Licht an“ ausgeben.")]
        public bool LightOnAtStart { get; init; } = true;

        [Category("Gehäuse"), DisplayName("Abzug an")]
        [Description("Befehl für den Lüfter bzw. Abzug im Gehäuse, z. B. \"M1010 S4 P100\" beim Snapmaker. Leer: Die Maschine kann es nicht.")]
        public string ExhaustOnCommand { get; init; } = "";

        [Category("Gehäuse"), DisplayName("Abzug beim Start einschalten")]
        [Description("Der Abzug läuft während des Jobs und geht danach wieder aus.")]
        public bool ExhaustOnAtStart { get; init; } = true;

        public const string SnapmakerLightOnCommand = "M1010 S3 P100";
        public const string SnapmakerExhaustOnCommand = "M1010 S4 P100";

        [Category("Spindel"), DisplayName("Spindel vorhanden")]
        [Description("Aus bei reinen Lasergravierern: Bohren und Fräsen melden dann einen Fehler, statt G-Code ohne Z-Achse zu erzeugen.")]
        public bool HasSpindle { get; init; } = true;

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

        /// <summary>
        /// Nur für den Start aus der App, wird nicht gespeichert: Alle Höhen der Spindel um so viel mm versetzt, weil auf die
        /// Oberfläche eingemessen wurde oder der Auftrag in der Luft laufen soll.
        /// </summary>
        [Browsable(false), System.Text.Json.Serialization.JsonIgnore]
        public double SpindleZShift { get; init; }

        /// <summary>Nur für den Luftlauf, wird nicht gespeichert: Die Spindel bleibt aus.</summary>
        [Browsable(false), System.Text.Json.Serialization.JsonIgnore]
        public bool SpindleDisabled { get; init; }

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

        /// <summary>„Abzug an“ mit Leistung 0, z. B. „M1010 S4 P0“; leer, wenn sich der Befehl nicht so umkehren lässt.</summary>
        public string ExhaustOffCommand() =>
            System.Text.RegularExpressions.Regex.IsMatch(ExhaustOnCommand ?? "", @"\bP\d+")
                ? System.Text.RegularExpressions.Regex.Replace(ExhaustOnCommand, @"\bP\d+", "P0")
                : "";

        /// <summary>Ob der Fokus je Durchgang tiefer wandern kann: feste Fokushöhe oder Start aus der App.</summary>
        public bool CanMoveLaserFocus() => LaserFocusHeight != null || MachineConnections.IsDirect(this);

        /// <summary>
        /// Profil für einen Auftrag, den die App selbst startet. Vorher steht der Kopf schon auf Fokus + Materialstärke;
        /// die Datei fährt Z nur noch für tiefere Durchgänge.
        /// </summary>
        public MachineProfile ForDirectStart(double materialThickness, bool dryRun = false) => this with
        {
            LaserFocusHeight = -materialThickness,
            LaserZFromStart = true,
            LaserPowerLimit = dryRun ? (int)Math.Round(LaserPower * DryRunPercent() / 100.0, MidpointRounding.AwayFromZero) : null,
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
            ";origin: {origin}\n" +
            ";Header End";

        /// <summary>Zeilen nach dem Laser-Dateikopf, wie bei Luban.</summary>
        public const string SnapmakerLaserStartComments =
            "; G-code for laser engraving\n" +
            "; Generated by PCBMiniFactory\n" +
            "; G-code START <<<";

        /// <summary>Ende eines Laserjobs, wie bei Luban.</summary>
        public const string SnapmakerLaserEndCommands = "; G-code END <<<\nG91\nG0 Z0 F150\nG90";

        public const string SnapmakerLaserToolHead = "levelTwoLaserToolheadForSM2";

        /// <summary>
        /// Snapmaker A350T mit Laser- und CNC-Modul, abgeleitet aus Dateien von Snapmaker Luban 4.15.
        /// Der Nullpunkt wird am Gerät gesetzt, deshalb gibt es keine Referenzfahrt.
        /// </summary>
        public static MachineProfile SnapmakerA350T { get; } = new MachineProfile
        {
            Name = "Snapmaker A350T",
            CoordinateDecimals = 2,
            StartCommands = "G90\nG21",
            EndCommands = SnapmakerLaserEndCommands,
            FeedCommand = "G1 F{f}",
            RapidFeedCommand = "G0 F{f}",
            CompactMoves = true,
            MoveCommand = "G1 X{x} Y{y}",
            RapidMoveCommand = "G0 X{x} Y{y}",
            MoveZCommand = "G1 Z{z}",
            HomeXYCommand = "",
            HomeZCommand = "",
            DwellCommand = "G4 P{ms}",
            WaitForMovesCommand = "M400",
            TravelFeed = 3000,
            LaserStartCommands = "M2000 W1 P100\nM2000 W2 P100\nM9\nM2000 L23 P1",
            LaserPowerOnMoves = true,
            LaserMoveCommand = "G1 X{x} Y{y} S{s}",
            LaserConstantModeCommand = "M3 S0",
            LaserDynamicModeCommand = "M4 S0",
            LaserFileHeader = SnapmakerHeader.Replace("{type}", "laser").Replace("{tool_head}", SnapmakerLaserToolHead) + "\n" + SnapmakerLaserStartComments,
            LaserFileExtension = ".nc",
            LaserOnCommand = "M3 P{pct} S{s}",
            LaserOffCommand = "M5 S0",
            LaserEndAtCenter = true,
            // Start am Touchscreen: nur dort laufen Einrichtung und Messung der Materialdicke.
            OctoPrintRemoteStart = false,
            LightOnCommand = SnapmakerLightOnCommand,
            ExhaustOnCommand = SnapmakerExhaustOnCommand,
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

        /// <summary>
        /// Diodenlaser, die nur X und Y bewegen, mit GRBL 1.1 oder kompatibler Firmware: Ortur, Atomstack, Sculpfun,
        /// Two Trees, Creality Falcon, NEJE, xTool im GRBL-Modus. Laser-Modus ($32=1) mit M4: Die Leistung folgt der
        /// Geschwindigkeit, bei G0 ist der Laser aus. Leistung 1000 entspricht der GRBL-Vorgabe $30=1000.
        /// Keine Referenzfahrt, weil viele Geräte keine Endschalter haben; den Nullpunkt am Gerät setzen.
        /// </summary>
        public static MachineProfile GrblLaser { get; } = new MachineProfile
        {
            Name = "GRBL-Lasergravierer (nur X/Y)",
            CoordinateDecimals = 3,
            StartCommands = "G90\nG21",
            EndCommands = "M5\nM2",
            FeedCommand = "F{f}",
            MoveCommand = "G1 X{x} Y{y}",
            RapidMoveCommand = "G0 X{x} Y{y}",
            MoveZCommand = "",
            HomeXYCommand = "",
            HomeZCommand = "",
            DwellCommand = "G4 P{sec}",
            WaitForMovesCommand = "",
            TravelFeed = 3000,
            LaserOnCommand = "M4 S{s}",
            LaserOffCommand = "M5",
            LaserPower = 1000,
            LaserOnDelayMs = 0,
            LaserOffDelayMs = 0,
            HasSpindle = false,
            SpindleOnCommand = "",
            SpindleOffCommand = "",
            SpindleSpinUpMs = 0,
            PinCenter = new Point2D(100, 100),
        };

        /// <summary>
        /// Kleine Fräsen mit GRBL 1.1, z. B. 3018 und andere Selbstbauten mit Spindel, wahlweise mit Lasermodul.
        /// Spindel mit M3 und voller Drehzahl bei $30=1000; Laser wie beim Lasergravierer mit M4 ($32=1 setzen).
        /// Z 0 ist die Unterlage. Keine Referenzfahrt, weil viele 3018 keine Endschalter haben.
        /// </summary>
        public static MachineProfile GrblCnc { get; } = new MachineProfile
        {
            Name = "GRBL-CNC (3018 und Selbstbau)",
            CoordinateDecimals = 3,
            StartCommands = "G90\nG21",
            EndCommands = "M5\nM2",
            ToolChangeCommand = "M5\nM0 ({tool} montieren)",
            FeedCommand = "F{f}",
            MoveCommand = "G1 X{x} Y{y}",
            RapidMoveCommand = "G0 X{x} Y{y}",
            MoveZCommand = "G1 Z{z}",
            HomeXYCommand = "",
            HomeZCommand = "",
            DwellCommand = "G4 P{sec}",
            WaitForMovesCommand = "",
            TravelFeed = 1000,
            SafeZ = 5,
            LaserOnCommand = "M4 S{s}",
            LaserOffCommand = "M5",
            LaserPower = 1000,
            LaserOnDelayMs = 0,
            LaserOffDelayMs = 0,
            SpindleOnCommand = "M3 S1000",
            SpindleOffCommand = "M5",
            SpindleSpinUpMs = 3000,
            // 3018: 300 × 180 mm Verfahrweg, die Stifte in der Mitte.
            PinCenter = new Point2D(150, 90),
        };

        /// <summary>
        /// Marlin 2 mit LASER_FEATURE oder SPINDLE_FEATURE, z. B. umgebaute 3D-Drucker oder MPCNC: Laser und Spindel
        /// mit M3/M5 statt über den Lüfterausgang. Leistung 0–255.
        /// </summary>
        public static MachineProfile MarlinM3 { get; } = new MachineProfile
        {
            Name = "Marlin 2 mit Laser/Spindel (M3/M5)",
            LaserOnCommand = "M3 S{s} ;Laser ON",
            LaserOffCommand = "M5 ;Laser OFF",
            SpindleOnCommand = "M3 S255 ;Spindle ON",
            SpindleOffCommand = "M5 ;Spindle OFF",
        };

        /// <summary>Alle Vorlagen, in der Reihenfolge der Auswahl im Maschinendialog.</summary>
        public static System.Collections.Generic.IReadOnlyList<MachineProfile> Templates { get; } = new[]
        {
            Default, MarlinM3, GrblLaser, GrblCnc, SnapmakerA350T,
        };
    }
}
