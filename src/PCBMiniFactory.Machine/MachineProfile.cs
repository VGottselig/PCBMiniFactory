using System;
using PCBMiniFactory.Core;
using System.ComponentModel;

namespace PCBMiniFactory.Machine
{
    /// <summary>
    /// All machine-dependent settings. Commands are templates with placeholders in curly braces;
    /// an empty template produces no output, several lines are emitted one by one.
    /// The defaults match the previous G-code for Marlin.
    /// </summary>
    public sealed record MachineProfile
    {
        public static MachineProfile Default { get; } = new MachineProfile();

        [Category("General"), DisplayName("Name")]
        [Description("Name of the machine.")]
        public string Name { get; init; } = "Marlin (default)";

        [Category("General"), DisplayName("Decimals")]
        [Description("Decimals for coordinates. Empty: as many as needed, at most 6.")]
        public int? CoordinateDecimals { get; init; }

        [Category("General"), DisplayName("Program start")]
        [Description("Commands at the start of every job.")]
        public string StartCommands { get; init; } = "G90 ;Set to Absolute Positioning\nG21 ;Units to mm";

        [Category("General"), DisplayName("Program end")]
        [Description("Commands at the end of a laser job.")]
        public string EndCommands { get; init; } = "M18 ;Disable all stepper motors";

        [Category("General"), DisplayName("Tool change")]
        [Description("Emitted before a job when the tool changes, e.g. \"M0 Mount {tool}\". {tool}: Laser or Spindle. Empty: nothing.")]
        public string ToolChangeCommand { get; init; } = "";

        [Category("Movement"), DisplayName("Set feed rate")]
        [Description("{f}: feed rate in mm/min.")]
        public string FeedCommand { get; init; } = "G1 F{f} ;Set feedrate to mm/min";

        [Category("Movement"), DisplayName("Move XY")]
        [Description("{x}, {y}: target position in mm.")]
        public string MoveCommand { get; init; } = "G1 X{x} Y{y}";

        [Category("Movement"), DisplayName("Travel XY")]
        [Description("Rapid move without machining, e.g. \"G0 X{x} Y{y}\". Empty: same as \"Move XY\".")]
        public string RapidMoveCommand { get; init; } = "";

        [Category("Movement"), DisplayName("Set travel feed rate")]
        [Description("Separate feed rate for G0, e.g. \"G0 F{f}\" for Snapmaker. Each feed rate is then emitted only when it changes. Empty: travel moves use \"Set feed rate\".")]
        public string RapidFeedCommand { get; init; } = "";

        [Category("Movement"), DisplayName("Compact notation")]
        [Description("Like Snapmaker Luban: X and Y only when they change; the laser power only in the first working move after a travel move or when it changes; no dwell of 0 ms.")]
        public bool CompactMoves { get; init; }

        [Category("Movement"), DisplayName("Move Z")]
        [Description("{z}: target height in mm.")]
        public string MoveZCommand { get; init; } = "G1 Z{z} ;Set Z";

        [Category("Movement"), DisplayName("Home XY")]
        public string HomeXYCommand { get; init; } = "G28 X0 Y0 ;Home the X and Y axes";

        [Category("Movement"), DisplayName("Home Z")]
        public string HomeZCommand { get; init; } = "G28 Z0 ;Home Z";

        [Category("Movement"), DisplayName("Dwell")]
        [Description("{ms}: dwell time in milliseconds, {sec}: in seconds (GRBL, LinuxCNC).")]
        public string DwellCommand { get; init; } = "G4 P{ms} ;Pause";

        [Category("Movement"), DisplayName("Wait for moves to finish")]
        [Description("Emitted before switching tools and after Z moves. Empty: nothing.")]
        public string WaitForMovesCommand { get; init; } = "M400 ;Wait for current moves to finish";

        [Category("Movement"), DisplayName("Travel feed rate")]
        [Description("mm/min")]
        public int TravelFeed { get; init; } = 2000;

        [Category("Movement"), DisplayName("Hatch angle (°)")]
        [Description("Direction of the lines when filling areas, 0 = along X. Applies to all laser and milling steps of both apps.")]
        public double HatchAngle { get; init; }

        [Category("Movement"), DisplayName("Safe height before Z homing")]
        [Description("mm")]
        public double SafeZ { get; init; } = 14.0;

        [Category("Laser"), DisplayName("Start commands")]
        [Description("Commands at the start of a laser job, after the program start.")]
        public string LaserStartCommands { get; init; } = "";

        [Category("Laser"), DisplayName("File header")]
        [Description("Header at the start of the file. Placeholders: {lines} {time} {min_x} {max_x} {min_y} {max_y} {min_z} {max_z} {work_speed} {jog_speed} {s} {pct} {origin}. Empty: no header.")]
        public string LaserFileHeader { get; init; } = "";

        [Category("Laser"), DisplayName("File extension")]
        public string LaserFileExtension { get; init; } = ".gcode";

        [Category("Laser"), DisplayName("Laser on")]
        [Description("{s}: power, {pct}: power in percent of 255.")]
        public string LaserOnCommand { get; init; } = "M106 S{s} ;Laser ON";

        [Category("Laser"), DisplayName("Laser off")]
        [Description("With “Power on the move commands”, only once at the end of a laser job.")]
        public string LaserOffCommand { get; init; } = "M107 S0 ;Laser OFF";

        [Category("Laser"), DisplayName("Power on the move commands")]
        [Description("Like Snapmaker Luban: the laser is switched on once per job, every working move carries its power (laser move command), travel moves do not burn. No stopping and switching at every path start. Off: “Laser on” and “Laser off” for each path.")]
        public bool LaserPowerOnMoves { get; init; }

        [Category("Laser"), DisplayName("Laser move command")]
        [Description("Only with “Power on the move commands”. {x} {y} {s}; for moves without burning {s} is 0.")]
        public string LaserMoveCommand { get; init; } = "G1 X{x} Y{y} S{s}";

        [Category("Laser"), DisplayName("Switch on constant power")]
        [Description("At the start of a laser job with constant power, e.g. M3 S0. If both fields are empty, the machine does not know the difference.")]
        public string LaserConstantModeCommand { get; init; } = "";

        [Category("Laser"), DisplayName("Switch on dynamic power")]
        [Description("At the start of a laser job with dynamic power: it follows the speed, corners do not get darker. E.g. M4 S0.")]
        public string LaserDynamicModeCommand { get; init; } = "";

        [Category("Laser"), DisplayName("Constant power when engraving")]
        [Description("On: always the set power. Off: it follows the speed, corners and line ends do not get darker. Applies to all steps that fill or engrave areas, in both apps and in the material test.")]
        public bool EngraveConstantPower { get; init; }

        [Category("Laser"), DisplayName("Constant power when cutting")]
        [Description("On: always the set power, even depth. Applies to lines to be cut, the solder paste stencil and the material test.")]
        public bool CutConstantPower { get; init; } = true;

        [Category("Laser"), DisplayName("Power")]
        [Description("Value for {s}, e.g. 255 for the Marlin fan output, 1000 for GRBL.")]
        public int LaserPower { get; init; } = 255;

        [Category("Laser"), DisplayName("Width of the laser spot")]
        [Description("mm. This is how wide a laser line is. Applies to all laser steps of both apps and determines the spacing of the toolpaths.")]
        public double LaserSpotWidth { get; init; } = 0.075;

        [Category("Laser"), DisplayName("Power for the dry run (%)")]
        [Description("When starting from the app (Snapmaker directly): how bright the laser spot is during the dry run, 0 to 10. Applies to all steps. Delicate material can get marks.")]
        public int LaserDryRunPower { get; init; } = 3;

        /// <summary>The dry run power within the allowed range, 0 to 10 %.</summary>
        public int DryRunPercent() => Math.Clamp(LaserDryRunPower, 0, 10);

        /// <summary>Upper limit for {s}, whatever a step sets; only set for the dry run, never saved.</summary>
        [Browsable(false), System.Text.Json.Serialization.JsonIgnore]
        public int? LaserPowerLimit { get; init; }

        /// <summary>The power that is actually emitted.</summary>
        public int EffectiveLaserPower() => LaserPowerLimit is int limit ? Math.Min(LaserPower, limit) : LaserPower;

        [Category("Laser"), DisplayName("Dwell after on")]
        [Description("ms before the axes move.")]
        public int LaserOnDelayMs { get; init; } = 100;

        [Category("Laser"), DisplayName("Dwell after off")]
        [Description("ms")]
        public int LaserOffDelayMs { get; init; } = 150;

        [Category("Laser"), DisplayName("Focus height above bed")]
        [Description("Z in mm at which the laser is focused on the bed (Z 0). Before burning it moves to this height plus the material thickness. Empty: no Z, set the height by hand.")]
        public double? LaserFocusHeight { get; init; }

        [Category("Laser"), DisplayName("Focus correction")]
        [Description("mm, only when starting from the app (Snapmaker directly): the head is this much higher (+) or lower (-) than focus + material thickness. The calibration in the device is left alone. At most 10.")]
        public double LaserFocusCorrection { get; init; }

        /// <summary>
        /// Only for starting from the app, not saved: Z counts from the height at which the head is at the start
        /// and moves relatively (G91). So the Z origin from the touchscreen does not matter.
        /// </summary>
        [System.Text.Json.Serialization.JsonIgnore]
        public bool LaserZFromStart { get; init; }

        [Category("Laser"), DisplayName("Move to centre at the end")]
        [Description("Like Snapmaker Luban: after the last burn the laser moves to the centre of the artwork.")]
        public bool LaserEndAtCenter { get; init; }

        [Category("Laser"), DisplayName("Offset")]
        [Description("Offset of the laser from the work coordinates in mm.")]
        public Point2D LaserOffset { get; init; }

        [Category("OctoPrint"), DisplayName("Address")]
        [Description("e.g. http://octopi.local or http://192.168.1.50. Empty: no connection, the button “Send to OctoPrint” does not appear.")]
        public string OctoPrintUrl { get; init; } = "";

        [Category("OctoPrint"), DisplayName("API key")]
        [Description("Create it in OctoPrint under Settings → Application Keys (or API). Stored unencrypted in the machine profile. Leave empty for sm2uploader (Snapmaker).")]
        public string OctoPrintApiKey { get; init; } = "";

        [Category("OctoPrint"), DisplayName("Start from the app")]
        [Description("On: when sending, the job can be started right away. Off: only upload, start on the device. Off for the Snapmaker, because starting via sm2uploader skips the setup and the measuring of the material thickness on the touchscreen.")]
        public bool OctoPrintRemoteStart { get; init; } = true;

        [Category("Snapmaker directly"), DisplayName("Address")]
        [Description("e.g. http://192.168.1.60:8080. The app then connects directly, shows the position and uploads without sm2uploader; takes precedence over OctoPrint. Empty: no direct connection.")]
        public string SnapmakerUrl { get; init; } = "";

        [Category("Snapmaker directly"), DisplayName("Token")]
        [Description("The fixed token already confirmed on the touchscreen. Stored unencrypted in the machine profile. Without it the app does not connect, because the printer would create a new one and displace an existing one.")]
        public string SnapmakerToken { get; init; } = "";

        [Category("Enclosure"), DisplayName("Light on")]
        [Description("Command for the light in the enclosure, e.g. \"M1010 S3 P100\" for the Snapmaker. Empty: the machine cannot do it.")]
        public string LightOnCommand { get; init; } = "";

        [Category("Enclosure"), DisplayName("Switch light on at start")]
        [Description("Emit “Light on” at the start of every job.")]
        public bool LightOnAtStart { get; init; } = true;

        [Category("Enclosure"), DisplayName("Exhaust on")]
        [Description("Command for the fan or exhaust in the enclosure, e.g. \"M1010 S4 P100\" for the Snapmaker. Empty: the machine cannot do it.")]
        public string ExhaustOnCommand { get; init; } = "";

        [Category("Enclosure"), DisplayName("Switch exhaust on at start")]
        [Description("The exhaust runs during the job and goes off afterwards.")]
        public bool ExhaustOnAtStart { get; init; } = true;

        public const string SnapmakerLightOnCommand = "M1010 S3 P100";
        public const string SnapmakerExhaustOnCommand = "M1010 S4 P100";

        [Category("Spindle"), DisplayName("Has a spindle")]
        [Description("Off for pure laser engravers: drilling and milling then report an error instead of generating G-code without a Z axis.")]
        public bool HasSpindle { get; init; } = true;

        [Category("Spindle"), DisplayName("Start commands")]
        [Description("Commands at the start of a drilling or milling job, after the program start.")]
        public string SpindleStartCommands { get; init; } = "";

        [Category("Spindle"), DisplayName("File header")]
        [Description("Same as for the laser.")]
        public string SpindleFileHeader { get; init; } = "";

        [Category("Spindle"), DisplayName("File extension")]
        public string SpindleFileExtension { get; init; } = ".gcode";

        [Category("Spindle"), DisplayName("Spindle on")]
        [Description("Empty: the spindle is switched by hand.")]
        public string SpindleOnCommand { get; init; } = "M106 S255 ;Spindle ON";

        [Category("Spindle"), DisplayName("Spindle off")]
        public string SpindleOffCommand { get; init; } = "M107 S0 ;Spindle OFF";

        [Category("Spindle"), DisplayName("Spin-up time")]
        [Description("ms before the first plunge.")]
        public int SpindleSpinUpMs { get; init; } = 2000;

        /// <summary>
        /// Only for starting from the app, not saved: all spindle heights shifted by this many mm, because the origin was set on the
        /// surface or the job is meant to run in the air.
        /// </summary>
        [Browsable(false), System.Text.Json.Serialization.JsonIgnore]
        public double SpindleZShift { get; init; }

        /// <summary>Only for the air run, not saved: the spindle stays off.</summary>
        [Browsable(false), System.Text.Json.Serialization.JsonIgnore]
        public bool SpindleDisabled { get; init; }

        [Category("Spindle"), DisplayName("Offset")]
        [Description("Offset of the spindle from the work coordinates in mm.")]
        public Point2D SpindleOffset { get; init; }

        [Category("Alignment pins"), DisplayName("Centre of the pins")]
        [Description("Coordinate in the G-code around which the pins are placed symmetrically. The pins lie on an axis parallel to Y; the bottom side is mirrored at it and the board is centred on it.")]
        public Point2D PinCenter { get; init; } = new Point2D(175, 175);

        [Category("Alignment pins"), DisplayName("Pin distances")]
        [Description("Distance per pair of pins in mm, several separated by semicolons, e.g. \"90; 150\". Every blank gets holes for all pins that lie below it.")]
        public string PinSpacings { get; init; } = "90";

        [Category("Alignment pins"), DisplayName("Pin diameter")]
        [Description("mm")]
        public double PinDiameter { get; init; } = 3.0;

        [Category("Alignment pins"), DisplayName("Blanks")]
        [Description("Width across the axis × length along the axis in mm, separated by semicolons, e.g. \"160 x 100; 80 x 100\".")]
        public string BlankSizes { get; init; } = "160 x 100; 80 x 100; 50 x 160";

        public Point2D OffsetFor(Tool tool) => tool switch
        {
            Tool.Laser => LaserOffset,
            Tool.Spindle => SpindleOffset,
            _ => default,
        };

        /// <summary>"Exhaust on" with power 0, e.g. "M1010 S4 P0"; empty if the command cannot be reversed like that.</summary>
        public string ExhaustOffCommand() =>
            System.Text.RegularExpressions.Regex.IsMatch(ExhaustOnCommand ?? "", @"\bP\d+")
                ? System.Text.RegularExpressions.Regex.Replace(ExhaustOnCommand, @"\bP\d+", "P0")
                : "";

        /// <summary>Whether the focus can move deeper with each pass: fixed focus height or start from the app.</summary>
        public bool CanMoveLaserFocus() => LaserFocusHeight != null || MachineConnections.IsDirect(this);

        /// <summary>
        /// Profile for a job started by the app itself. The head is already at focus + material thickness beforehand;
        /// the file moves Z only for deeper passes.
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

        /// <summary>Lines after the laser file header, as in Luban.</summary>
        public const string SnapmakerLaserStartComments =
            "; G-code for laser engraving\n" +
            "; Generated by PCBMiniFactory\n" +
            "; G-code START <<<";

        /// <summary>End of a laser job, as in Luban.</summary>
        public const string SnapmakerLaserEndCommands = "; G-code END <<<\nG91\nG0 Z0 F150\nG90";

        public const string SnapmakerLaserToolHead = "levelTwoLaserToolheadForSM2";

        /// <summary>
        /// Snapmaker A350T with laser and CNC module, derived from files of Snapmaker Luban 4.15.
        /// The origin is set on the device, so there is no homing.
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
            // Start on the touchscreen: only there do setup and measuring of the material thickness take place.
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
            // The origin is set on the device: easiest exactly at the centre of the pins.
            PinCenter = new Point2D(0, 0),
        };

        /// <summary>
        /// Diode lasers that only move X and Y, with GRBL 1.1 or compatible firmware: Ortur, Atomstack, Sculpfun,
        /// Two Trees, Creality Falcon, NEJE, xTool in GRBL mode. Laser mode ($32=1) with M4: the power follows the
        /// speed, with G0 the laser is off. Power 1000 matches the GRBL default $30=1000.
        /// No homing, because many devices have no limit switches; set the origin on the device.
        /// </summary>
        public static MachineProfile GrblLaser { get; } = new MachineProfile
        {
            Name = "GRBL laser engraver (X/Y only)",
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
        /// Small mills with GRBL 1.1, e.g. 3018 and other self-built ones with a spindle, optionally with a laser module.
        /// Spindle with M3 at full speed for $30=1000; laser as for the laser engraver with M4 (set $32=1).
        /// Z 0 is the bed. No homing, because many 3018 have no limit switches.
        /// </summary>
        public static MachineProfile GrblCnc { get; } = new MachineProfile
        {
            Name = "GRBL CNC (3018 and self-built)",
            CoordinateDecimals = 3,
            StartCommands = "G90\nG21",
            EndCommands = "M5\nM2",
            ToolChangeCommand = "M5\nM0 (Mount {tool})",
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
            // 3018: 300 × 180 mm travel, the pins in the middle.
            PinCenter = new Point2D(150, 90),
        };

        /// <summary>
        /// Marlin 2 with LASER_FEATURE or SPINDLE_FEATURE, e.g. converted 3D printers or MPCNC: laser and spindle
        /// with M3/M5 instead of the fan output. Power 0–255.
        /// </summary>
        public static MachineProfile MarlinM3 { get; } = new MachineProfile
        {
            Name = "Marlin 2 with laser/spindle (M3/M5)",
            LaserOnCommand = "M3 S{s} ;Laser ON",
            LaserOffCommand = "M5 ;Laser OFF",
            SpindleOnCommand = "M3 S255 ;Spindle ON",
            SpindleOffCommand = "M5 ;Spindle OFF",
        };

        /// <summary>All templates, in the order of the selection in the machine dialog.</summary>
        public static System.Collections.Generic.IReadOnlyList<MachineProfile> Templates { get; } = new[]
        {
            Default, MarlinM3, GrblLaser, GrblCnc, SnapmakerA350T,
        };
    }
}
