using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace PCBMiniFactory.Workflow
{
    /// <summary>Operation of a step.</summary>
    public enum SvgOperation
    {
        /// <summary>Areas and contours, each section engraves or cuts and can be switched off.</summary>
        Laser,
        MillEngrave,
        MillPocket,
        MillCut,

        // Former form: two laser steps. They only occur when reading old files and become "Laser" there.
        LaserFill,
        LaserLines,
    }

    public enum SvgOrigin
    {
        [Description("Lower left corner of the artwork")]
        BottomLeft,

        [Description("Centre of the artwork")]
        Center,

        [Description("Origin of the SVG file")]
        Document,
    }

    public enum CutSide
    {
        [Description("On the line")]
        OnLine,

        [Description("Outside around the area")]
        Outside,

        [Description("Inside the area")]
        Inside,
    }

    /// <summary>Where the artwork lies on the machine and how thick the material is.</summary>
    public sealed class SvgPlacementSettings
    {
        [DisplayName("Reference point")]
        [Description("This point of the artwork lies at the offset below.")]
        public SvgOrigin Origin { get; set; } = SvgOrigin.BottomLeft;

        [DisplayName("Offset X (mm)")]
        [Description("Drag in the preview to move it.")]
        public double OffsetX { get; set; }

        [DisplayName("Offset Y (mm)")]
        public double OffsetY { get; set; }

        [DisplayName("Size (%)")]
        [Description("100: as in the SVG file.")]
        public double Scale { get; set; } = 100;

        [DisplayName("Material")]
        [Description("Determines feed rate, power and passes for lasering, separately for engraving and cutting. “No material”: the laser step's own values apply.")]
        [JsonConverter(typeof(StoredMaterialConverter))]
        public string Material { get; set; } = SvgMaterial.None;

        [DisplayName("Material thickness (mm)")]
        [Description("Measured from the bed. This determines the focus height of the laser and the milling depths.")]
        public double MaterialHeight { get; set; } = 3;

        public SvgPlacementSettings Clone() => (SvgPlacementSettings)MemberwiseClone();
    }

    /// <summary>Filled areas: engrave (contour paths, optionally hatch inside) or cut out along the edge.</summary>
    public sealed class SvgLaserFillSettings : ISvgLaserSection
    {
        /// <summary>Whether this section of the laser step is run. The values are kept even when switched off.</summary>
        public bool Enabled { get; set; } = true;

        [DisplayName("Colour")]
        [Description("Only areas of this colour. “All”: every fill.")]
        [JsonConverter(typeof(StoredColorConverter))]
        public string Color { get; set; } = SvgSettings.AllColors;

        [DisplayName("Operation")]
        [Description("Engrave: fill the area. Cut: along the edge of the area.")]
        public SvgLaserWork Work { get; set; } = SvgLaserWork.Engrave;

        /// <summary>Former selection of the values and former preset. Only read from old files.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string Values { get; set; }
        [JsonConverter(typeof(StoredPresetConverter))]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string Preset { get; set; }

        [DisplayName("Contour paths")]
        [Description("This many paths run along the inside of the edge.")]
        [ShowWhen(nameof(Work), SvgLaserWork.Engrave)]
        public int ContourPasses { get; set; } = 1;

        [DisplayName("Hatch the rest")]
        [Description("Without: only the contour paths, the inside of the area stays.")]
        [ShowWhen(nameof(Work), SvgLaserWork.Engrave)]
        public bool HatchRest { get; set; } = true;

        [DisplayName("Line spacing (%)")]
        [Description("Spacing of the hatch lines in percent of the laser spot width from the machine profile. Below 100 % they overlap, above it gaps remain.")]
        [ShowWhen(nameof(Work), SvgLaserWork.Engrave)]
        [ShowWhen(nameof(HatchRest), true)]
        public double HatchSpacing { get; set; } = 100;

        [DisplayName("Own laser values")]
        [Description("Off: feed rate, power and passes come from the selected material.")]
        public bool OwnValues { get; set; }

        [DisplayName("Passes")]
        [Description("How many times everything is run, e.g. until the material is cut through.")]
        public int Passes { get; set; } = 1;

        [DisplayName("Focus through the full material thickness")]
        [Description("The focus moves deeper with each pass, down to the bed. Off: only through the cutting thickness below.")]
        [ShowWhen(nameof(Work), SvgLaserWork.Cut)]
        public bool FocusThrough { get; set; }

        [DisplayName("Cutting thickness (mm)")]
        [Description("With each pass the focus moves deeper into the material by cutting thickness ÷ passes; the first pass is at the surface. 0: the focus stays at the top. Only effective with a focus height in the machine profile or when starting from the app (“Start laser”).")]
        [ShowWhen(nameof(Work), SvgLaserWork.Cut)]
        [ShowWhen(nameof(FocusThrough), false)]
        public double Thickness { get; set; } = 3;

        [DisplayName("Feed rate (mm/min)")]
        public int Feed { get; set; } = 1000;

        [DisplayName("Power (%)")]
        public double Power { get; set; } = 100;

        [DisplayName("Height offset (mm)")]
        [Description("The laser is this much higher (+) or lower (-) than focused on the surface. 0: in focus. Only effective with a focus height in the machine profile or when starting from the app (“Start laser”).")]
        public double FocusOffset { get; set; }
    }

    /// <summary>Lines, closed or open: engrave (closed ones optionally hatched) or cut.</summary>
    public sealed class SvgLaserLineSettings : ISvgLaserSection
    {
        /// <summary>Whether this section of the laser step is run. The values are kept even when switched off.</summary>
        public bool Enabled { get; set; } = true;

        [DisplayName("Colour")]
        [Description("Only lines of this colour. “All”: every line. Filled areas belong to the section “Areas”.")]
        [JsonConverter(typeof(StoredColorConverter))]
        public string Color { get; set; } = SvgSettings.AllColors;

        [DisplayName("Operation")]
        [Description("Cut: exactly on the line. Engrave: likewise, closed lines can be filled.")]
        public SvgLaserWork Work { get; set; } = SvgLaserWork.Cut;

        /// <summary>Former selection of the values and former preset. Only read from old files.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string Values { get; set; }
        [JsonConverter(typeof(StoredPresetConverter))]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string Preset { get; set; }

        [DisplayName("Hatch closed lines")]
        [Description("Fills the inside of closed lines; if one lies inside another, the inner one stays free. Open lines are traced. Off: all lines are only traced.")]
        [ShowWhen(nameof(Work), SvgLaserWork.Engrave)]
        public bool HatchRest { get; set; } = true;

        [DisplayName("Contour paths")]
        [Description("This many paths run along the inside of the edge, the rest is hatched.")]
        [ShowWhen(nameof(Work), SvgLaserWork.Engrave)]
        [ShowWhen(nameof(HatchRest), true)]
        public int ContourPasses { get; set; } = 1;

        [DisplayName("Line spacing (%)")]
        [Description("Spacing of the hatch lines in percent of the laser spot width from the machine profile. Below 100 % they overlap, above it gaps remain.")]
        [ShowWhen(nameof(Work), SvgLaserWork.Engrave)]
        [ShowWhen(nameof(HatchRest), true)]
        public double HatchSpacing { get; set; } = 100;

        [DisplayName("Own laser values")]
        [Description("Off: feed rate, power and passes come from the selected material.")]
        public bool OwnValues { get; set; }

        [DisplayName("Passes")]
        [Description("How many times everything is run, e.g. until the material is cut through.")]
        public int Passes { get; set; } = 1;

        [DisplayName("Focus through the full material thickness")]
        [Description("The focus moves deeper with each pass, down to the bed. Off: only through the cutting thickness below.")]
        [ShowWhen(nameof(Work), SvgLaserWork.Cut)]
        public bool FocusThrough { get; set; }

        [DisplayName("Cutting thickness (mm)")]
        [Description("With each pass the focus moves deeper into the material by cutting thickness ÷ passes; the first pass is at the surface. 0: the focus stays at the top. Only effective with a focus height in the machine profile or when starting from the app (“Start laser”).")]
        [ShowWhen(nameof(Work), SvgLaserWork.Cut)]
        [ShowWhen(nameof(FocusThrough), false)]
        public double Thickness { get; set; } = 3;

        [DisplayName("Feed rate (mm/min)")]
        public int Feed { get; set; } = 300;

        [DisplayName("Power (%)")]
        public double Power { get; set; } = 100;

        [DisplayName("Height offset (mm)")]
        [Description("The laser is this much higher (+) or lower (-) than focused on the surface. 0: in focus. Only effective with a focus height in the machine profile or when starting from the app (“Start laser”).")]
        public double FocusOffset { get; set; }
    }

    /// <summary>Engrave on the line with the cutter.</summary>
    public sealed class SvgEngraveSettings : ISvgMillSection
    {
        [DisplayName("Colour")]
        [Description("Only lines and area contours of this colour. “All”: everything.")]
        [JsonConverter(typeof(StoredColorConverter))]
        public string Color { get; set; } = SvgSettings.AllColors;

        [DisplayName("Preset")]
        [Description("Feed rate and plunge feed rate from a preset. “Own values”: the fields below.")]
        [JsonConverter(typeof(StoredPresetConverter))]
        public string Preset { get; set; } = SvgPreset.Custom;

        [DisplayName("Cutter width (mm)")]
        [Description("Only for the preview: this is how wide the engraving will be.")]
        public double ToolDiameter { get; set; } = 0.3;

        [DisplayName("Depth (mm)")]
        public double Depth { get; set; } = 0.3;

        [DisplayName("Depth per pass (mm)")]
        [Description("Depth per pass.")]
        public double DepthPerPass { get; set; } = 0.3;

        [DisplayName("Feed rate (mm/min)")]
        [ShowWhen(nameof(Preset), SvgPreset.Custom)]
        public int Feed { get; set; } = 200;

        [DisplayName("Plunge feed rate (mm/min)")]
        [ShowWhen(nameof(Preset), SvgPreset.Custom)]
        public int PlungeFeed { get; set; } = 50;

        [DisplayName("Safe height (mm)")]
        public double TravelHeight { get; set; } = 2;
    }

    /// <summary>Clear filled areas as pockets.</summary>
    public sealed class SvgPocketSettings : ISvgMillSection
    {
        [DisplayName("Colour")]
        [Description("Only areas of this colour. “All”: every fill.")]
        [JsonConverter(typeof(StoredColorConverter))]
        public string Color { get; set; } = SvgSettings.AllColors;

        [DisplayName("Preset")]
        [Description("Feed rate and plunge feed rate from a preset. “Own values”: the fields below.")]
        [JsonConverter(typeof(StoredPresetConverter))]
        public string Preset { get; set; } = SvgPreset.Custom;

        [DisplayName("Cutter diameter (mm)")]
        public double ToolDiameter { get; set; } = 2;

        [DisplayName("Depth (mm)")]
        public double Depth { get; set; } = 1;

        [DisplayName("Depth per pass (mm)")]
        [Description("Depth per pass; each layer is cleared completely before going deeper.")]
        public double DepthPerPass { get; set; } = 0.5;

        [DisplayName("Contour paths")]
        [Description("This many paths run along the inside of the edge, the rest is hatched.")]
        public int ContourPasses { get; set; } = 1;

        [DisplayName("Path spacing (% of the diameter)")]
        [Description("Below 100 the paths overlap so that no ridges remain. Above 100 ridges remain.")]
        public double Stepover { get; set; } = 60;

        [DisplayName("Feed rate (mm/min)")]
        [ShowWhen(nameof(Preset), SvgPreset.Custom)]
        public int Feed { get; set; } = 300;

        [DisplayName("Plunge feed rate (mm/min)")]
        [ShowWhen(nameof(Preset), SvgPreset.Custom)]
        public int PlungeFeed { get; set; } = 50;

        [DisplayName("Safe height (mm)")]
        public double TravelHeight { get; set; } = 2;
    }

    /// <summary>Cut out parts: through the whole material, with tabs.</summary>
    public sealed class SvgCutSettings : ISvgMillSection
    {
        [DisplayName("Colour")]
        [Description("Only lines and areas of this colour. “All”: everything.")]
        [JsonConverter(typeof(StoredColorConverter))]
        public string Color { get; set; } = SvgSettings.AllColors;

        [DisplayName("Preset")]
        [Description("Feed rate and plunge feed rate from a preset. “Own values”: the fields below.")]
        [JsonConverter(typeof(StoredPresetConverter))]
        public string Preset { get; set; } = SvgPreset.Custom;

        [DisplayName("Position of the path")]
        [Description("Outside: the part keeps its size. Inside: the hole keeps its size. Open lines always lie on the line.")]
        public CutSide Side { get; set; } = CutSide.Outside;

        [DisplayName("Cutter diameter (mm)")]
        public double ToolDiameter { get; set; } = 2;

        [DisplayName("Depth per pass (mm)")]
        [Description("Depth per pass.")]
        public double DepthPerPass { get; set; } = 1;

        [DisplayName("Mill through (mm)")]
        [Description("How deep below the underside of the material to mill.")]
        public double ExtraDepth { get; set; } = 0.2;

        [DisplayName("Tabs")]
        [Description("For each outer contour, evenly spaced. 0: none.")]
        public int TabCount { get; set; } = 4;

        [DisplayName("Tab width (mm)")]
        public double TabWidth { get; set; } = 3;

        [DisplayName("Tab thickness (mm)")]
        [Description("Material thickness below the tab.")]
        public double TabHeight { get; set; } = 1;

        [DisplayName("Feed rate (mm/min)")]
        [ShowWhen(nameof(Preset), SvgPreset.Custom)]
        public int Feed { get; set; } = 300;

        [DisplayName("Plunge feed rate (mm/min)")]
        [ShowWhen(nameof(Preset), SvgPreset.Custom)]
        public int PlungeFeed { get; set; } = 50;

        [DisplayName("Safe height (mm)")]
        public double TravelHeight { get; set; } = 2;
    }

    /// <summary>Common to all step settings: which colour is processed.</summary>
    public interface ISvgStepSettings
    {
        string Color { get; set; }
    }

    /// <summary>A milling step; the speeds can come from a preset.</summary>
    public interface ISvgMillSection : ISvgStepSettings
    {
        string Preset { get; set; }
    }

    /// <summary>A section of the laser step, can be switched off individually.</summary>
    public interface ISvgLaserSection : ISvgStepSettings
    {
        bool Enabled { get; set; }

        /// <summary>Engrave or cut; the values from the material depend on it as well.</summary>
        SvgLaserWork Work { get; set; }

        double Thickness { get; set; }

        /// <summary>The focus moves through the full material thickness instead of <see cref="Thickness"/>.</summary>
        bool FocusThrough { get; set; }

        /// <summary>How much higher (+) or lower (-) the laser is than focused on the surface, in mm.</summary>
        double FocusOffset { get; set; }

        /// <summary>Feed rate, power and passes from here, even if a material is selected.</summary>
        bool OwnValues { get; set; }

        int Feed { get; set; }
        double Power { get; set; }
        int Passes { get; set; }
        string Values { get; set; }
        string Preset { get; set; }
    }

    public enum SvgPresetTool
    {
        // Only in old files: laser values are now part of the material.
        [Description("Laser")]
        Laser,

        [Description("Cutter")]
        Mill,
    }

    /// <summary>A named combination of feed rate and plunge feed rate that milling steps can use instead of their own values.</summary>
    public sealed class SvgPreset
    {
        public const string Custom = "Own values";

        [DisplayName("Name")]
        [Description("The preset is offered under this name in the steps.")]
        public string Name { get; set; } = "New preset";

        public SvgPresetTool Tool { get; set; }

        [DisplayName("Feed rate (mm/min)")]
        public int Feed { get; set; } = 1000;

        /// <summary>Only for former laser presets.</summary>
        public double Power { get; set; } = 100;

        [DisplayName("Plunge feed rate (mm/min)")]
        public int PlungeFeed { get; set; } = 50;

        [DisplayName("Note")]
        [Description("For example material and thickness.")]
        public string Note { get; set; } = "";

        public SvgPreset Clone() => (SvgPreset)MemberwiseClone();

        public static List<SvgPreset> Defaults() => new List<SvgPreset>
        {
            new SvgPreset { Name = "Wood", Tool = SvgPresetTool.Mill, Feed = 400, PlungeFeed = 80 },
            new SvgPreset { Name = "Plastic", Tool = SvgPresetTool.Mill, Feed = 300, PlungeFeed = 50 },
        };

        /// <summary>The laser presets that used to be included. Unchanged, they are not input of the user.</summary>
        internal static readonly IReadOnlyList<SvgPreset> OldLaserDefaults = new[]
        {
            new SvgPreset { Name = "Gravieren", Tool = SvgPresetTool.Laser, Feed = 1500, Power = 60, Note = "Holz, Karton, eloxiertes Aluminium" },
            new SvgPreset { Name = "Linien gravieren", Tool = SvgPresetTool.Laser, Feed = 800, Power = 80 },
            new SvgPreset { Name = "Schneiden", Tool = SvgPresetTool.Laser, Feed = 200, Power = 100, Note = "Sperrholz 3 mm mit mehreren Durchgängen" },
        };
    }

    /// <summary>A machining step: operation and settings (with colour and preset). Every step is saved and started individually.</summary>
    public sealed class SvgStep
    {
        public SvgOperation Operation { get; set; }

        /// <summary>Permanent number; a laser step uses it to find its choices in the file next to the SVG.</summary>
        public int Id { get; set; }

        /// <summary>Formerly a check mark per step. Only read from old files.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public bool? Enabled { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public SvgLaserFillSettings LaserFill { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public SvgLaserLineSettings LaserLines { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public SvgEngraveSettings MillEngrave { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public SvgPocketSettings MillPocket { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public SvgCutSettings MillCut { get; set; }

        /// <summary>
        /// For the laser: the processing of the objects of the open drawing (<see cref="SvgObjectFile"/>); whatever is missing here gets the suggestion. <see cref="LaserFill"/> and
        /// <see cref="LaserLines"/> then only provide the values for engraving and cutting without a material.
        /// Null: the step is from an earlier file, where they applied to all areas and lines (see <see cref="SvgObjects.Bind"/>).
        /// </summary>
        [JsonIgnore] public List<SvgObjectSetting> Objects { get; set; }

        /// <summary>
        /// Choices not yet stored with any SVG: from the time when all files shared one set, or because writing next to the SVG
        /// was not possible. Null: the sections still apply.
        /// </summary>
        [JsonPropertyName("Objects")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public List<SvgObjectSetting> StoredObjects { get; set; }

        /// <summary>
        /// The settings of the operation in the order in which they are run: for the laser both sections,
        /// including those switched off, otherwise exactly one. If they are missing, the defaults are created.
        /// </summary>
        [JsonIgnore]
        public IReadOnlyList<ISvgStepSettings> Sections => Operation switch
        {
            // A missing line section stays off so that nothing is cut unexpectedly.
            SvgOperation.Laser => new ISvgStepSettings[] { LaserFill ??= new SvgLaserFillSettings(), LaserLines ??= new SvgLaserLineSettings { Enabled = false } },
            SvgOperation.MillEngrave => new ISvgStepSettings[] { MillEngrave ??= new SvgEngraveSettings() },
            SvgOperation.MillPocket => new ISvgStepSettings[] { MillPocket ??= new SvgPocketSettings() },
            SvgOperation.MillCut => new ISvgStepSettings[] { MillCut ??= new SvgCutSettings() },
            _ => throw new ArgumentOutOfRangeException(nameof(Operation)),
        };

        /// <summary>What is really run: without sections switched off.</summary>
        [JsonIgnore]
        public IReadOnlyList<ISvgStepSettings> ActiveSections => Sections.Where(s => s is not ISvgLaserSection { Enabled: false }).ToList();

        [JsonIgnore]
        public SvgPresetTool Tool => Operation == SvgOperation.Laser ? SvgPresetTool.Laser : SvgPresetTool.Mill;

        /// <summary>All operations available as a step.</summary>
        public static IReadOnlyList<SvgOperation> Operations { get; } =
            new[] { SvgOperation.Laser, SvgOperation.MillEngrave, SvgOperation.MillPocket, SvgOperation.MillCut };

        /// <summary>New step with the defaults; for the laser every object gets the suggestion.</summary>
        public static SvgStep Create(SvgOperation operation) => new SvgStep { Operation = operation, StoredObjects = operation == SvgOperation.Laser ? new List<SvgObjectSetting>() : null }.Normalize();

        public SvgStep Clone()
        {
            var copy = SvgObjects.Copy(this).Normalize();
            (copy.Id, copy.Objects) = (0, SvgObjects.Copy(Objects));
            return copy;
        }

        /// <summary>Keep only the settings of the step's own operation, an empty preset becomes "Own values".</summary>
        internal SvgStep Normalize()
        {
            if (Operation != SvgOperation.Laser) { LaserFill = null; LaserLines = null; StoredObjects = null; }
            StoredObjects?.RemoveAll(o => o == null);
            if (StoredObjects != null) Objects ??= new List<SvgObjectSetting>();
            if (Operation != SvgOperation.MillEngrave) MillEngrave = null;
            if (Operation != SvgOperation.MillPocket) MillPocket = null;
            if (Operation != SvgOperation.MillCut) MillCut = null;
            Enabled = null;
            foreach (var section in Sections)
            {
                if (section is ISvgMillSection mill && string.IsNullOrEmpty(mill.Preset)) mill.Preset = SvgPreset.Custom;
                if (string.IsNullOrEmpty(section.Color)) section.Color = SvgSettings.AllColors;
                if (section is ISvgLaserSection { Values: not null } laser)
                {
                    // The operation used to be in the selection "Values". Engraved lines were only traced there.
                    if (Enum.TryParse(laser.Values, out SvgLaserWork work)) laser.Work = work;
                    if (laser is SvgLaserLineSettings { Work: SvgLaserWork.Engrave } lines) lines.HatchRest = false;
                    laser.Values = null;
                }
            }
            return this;
        }
    }

    /// <summary>
    /// All settings of the SVG app: placement, the steps in their order and the presets. Everything is saved.
    /// </summary>
    public sealed class SvgSettings
    {
        public const string AllColors = "All";

        internal static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions
        {
            WriteIndented = true,
            Converters = { new JsonStringEnumConverter() },
        };

        public SvgPlacementSettings Placement { get; set; } = new SvgPlacementSettings();

        /// <summary>Steps in the order in which they are run.</summary>
        public List<SvgStep> Steps { get; set; } = SvgStep.Operations.Select(SvgStep.Create).ToList();

        /// <summary>Presets for milling steps.</summary>
        public List<SvgPreset> Presets { get; set; } = SvgPreset.Defaults();

        /// <summary>Materials with their laser values.</summary>
        public List<SvgMaterial> Materials { get; set; } = SvgMaterial.Defaults();

        /// <summary>The selected material, or null without a selection.</summary>
        [JsonIgnore]
        public SvgMaterial SelectedMaterial => Placement.Material == SvgMaterial.None ? null
            : Materials.FirstOrDefault(m => m.Name == Placement.Material)
                ?? throw new InvalidOperationException("The material “" + Placement.Material + "” no longer exists. Please select another one under “Artwork and placement”.");

        /// <summary>Highest step number ever assigned. The number of a removed step does not come back, otherwise a new one would get its choices.</summary>
        public int LastStepId { get; set; }

        /// <summary>Gives new laser steps a number.</summary>
        internal void NumberSteps()
        {
            var laser = Steps.Where(s => s.Operation == SvgOperation.Laser).ToList();
            LastStepId = laser.Select(s => s.Id).Append(LastStepId).Max();
            foreach (var step in laser.Where(s => s.Id == 0)) step.Id = ++LastStepId;
        }

        /// <summary>A name that no material has yet.</summary>
        public string UniqueMaterialName(string name, SvgMaterial except = null) =>
            Unique(string.IsNullOrWhiteSpace(name) || name.Trim() == SvgMaterial.None ? "Material" : name.Trim(), n => Materials.Any(m => m != except && m.Name == n));

        /// <summary>New name that is still free; the selection follows it.</summary>
        public void RenameMaterial(SvgMaterial material, string oldName)
        {
            material.Name = UniqueMaterialName(material.Name, material);
            if (Placement.Material == oldName) Placement.Material = material.Name;
        }

        /// <summary>Deletes the material. If it was selected, the steps' own values apply again.</summary>
        public void RemoveMaterial(SvgMaterial material)
        {
            Materials.Remove(material);
            if (Placement.Material == material.Name) Placement.Material = SvgMaterial.None;
        }

        private static string Unique(string baseName, Func<string, bool> taken)
        {
            string candidate = baseName;
            for (int i = 2; taken(candidate); i++) candidate = baseName + " " + i;
            return candidate;
        }

        // Former form: exactly one set of settings and one switch per operation. Converted to steps when loading.
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public SvgLaserFillSettings LaserFill { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public SvgLaserLineSettings LaserLines { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public SvgEngraveSettings MillEngrave { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public SvgPocketSettings MillPocket { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public SvgCutSettings MillCut { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public Dictionary<SvgOperation, bool> Enabled { get; set; }

        /// <summary>Converted from an earlier form when loading; the old file is then kept.</summary>
        [JsonIgnore] public bool WasMigrated { get; private set; }

        /// <summary>The file still contained laser presets instead of materials when loading; the old file is then kept.</summary>
        [JsonIgnore] public bool HadLaserPresets { get; private set; }

        /// <summary>When loading, the laser values still applied to all areas and lines instead of per object; the old file is then kept.</summary>
        [JsonIgnore] public bool HadLaserSections { get; private set; }

        /// <summary>
        /// Laser presets become materials. No step lasers differently afterwards: no material is selected yet, and a step that used a
        /// preset gets its values as its own. Whatever would be overwritten is stored in the material "Earlier values".
        /// </summary>
        private void PresetsToMaterials()
        {
            Materials = SvgMaterial.Defaults();
            var laser = Presets.Where(p => p.Tool == SvgPresetTool.Laser).ToList();
            foreach (var p in laser.Where(p => !SvgPreset.OldLaserDefaults.Any(d => (d.Name, d.Feed, d.Power, d.Note) == (p.Name, p.Feed, p.Power, p.Note))))
                Materials.Add(new SvgMaterial { Name = UniqueMaterialName(p.Name), EngraveFeed = p.Feed, EngravePower = p.Power, CutFeed = p.Feed, CutPower = p.Power, Note = p.Note });
            foreach (var step in Steps.Where(s => s.Operation == SvgOperation.Laser))
            {
                var before = (step.LaserFill.Feed, step.LaserFill.Power, step.LaserLines.Feed, step.LaserLines.Power);
                foreach (var section in step.Sections.OfType<ISvgLaserSection>())
                {
                    if (laser.FirstOrDefault(p => p.Name == section.Preset) is not { } preset) continue;
                    (section.Feed, section.Power) = (preset.Feed, preset.Power);
                    if (section is SvgLaserLineSettings lines && preset.Name == "Linien gravieren") (lines.Work, lines.HatchRest) = (SvgLaserWork.Engrave, false);
                }
                if (before != (step.LaserFill.Feed, step.LaserFill.Power, step.LaserLines.Feed, step.LaserLines.Power))
                    Materials.Add(new SvgMaterial
                    {
                        Name = UniqueMaterialName("Earlier values"), EngraveFeed = before.Item1, EngravePower = before.Item2, CutFeed = before.Item3, CutPower = before.Item4,
                        EngravePasses = step.LaserFill.Passes, CutPasses = step.LaserLines.Passes,
                        Note = "Own values of a laser step that last used a preset",
                    });
            }
            Presets.RemoveAll(p => p.Tool == SvgPresetTool.Laser);
        }

        /// <summary>
        /// Passes used to be part of the step only. The selected material gets them from the sections that use its values;
        /// if the numbers differ, the largest applies. In the step they remain as its own value.
        /// </summary>
        private void PassesToMaterial()
        {
            if (Materials.FirstOrDefault(m => m.Name == Placement.Material) is not { } material) return;
            int Most(SvgLaserWork work) => Steps.SelectMany(s => s.ActiveSections).OfType<ISvgLaserSection>().Where(s => s.Work == work).Select(s => s.Passes).DefaultIfEmpty(1).Max();
            (material.EngravePasses, material.CutPasses) = (Most(SvgLaserWork.Engrave), Most(SvgLaserWork.Cut));
        }

        /// <summary>The oldest form (one set of settings and one switch per operation) as steps with two laser steps.</summary>
        private static List<SvgStep> OldSteps(SvgSettings old)
        {
            bool IsOn(SvgOperation operation) =>
                old.Enabled != null && old.Enabled.TryGetValue(operation, out bool on) ? on : operation == SvgOperation.LaserFill;
            return new List<SvgStep>
            {
                new SvgStep { Operation = SvgOperation.LaserFill, Enabled = IsOn(SvgOperation.LaserFill), LaserFill = old.LaserFill },
                new SvgStep { Operation = SvgOperation.LaserLines, Enabled = IsOn(SvgOperation.LaserLines), LaserLines = old.LaserLines },
                new SvgStep { Operation = SvgOperation.MillEngrave, MillEngrave = old.MillEngrave },
                new SvgStep { Operation = SvgOperation.MillPocket, MillPocket = old.MillPocket },
                new SvgStep { Operation = SvgOperation.MillCut, MillCut = old.MillCut },
            };
        }

        /// <summary>
        /// "Fill areas" and "Lines and contours" directly after it become one laser step; the check marks become the
        /// switches of the sections. A single old laser step becomes a laser step in which only its section is on.
        /// </summary>
        private static List<SvgStep> MergeLaserSteps(List<SvgStep> old)
        {
            var steps = new List<SvgStep>();
            for (int i = 0; i < old.Count; i++)
            {
                var step = old[i];
                if (step.Operation is not (SvgOperation.LaserFill or SvgOperation.LaserLines))
                {
                    steps.Add(step);
                    continue;
                }
                var fill = step.Operation == SvgOperation.LaserFill ? step : null;
                var lines = fill == null ? step : i + 1 < old.Count && old[i + 1].Operation == SvgOperation.LaserLines ? old[++i] : null;
                bool fillOn = fill != null && fill.Enabled != false, linesOn = lines != null && lines.Enabled != false;
                // No check mark set: the step is now selected individually, and its sections should not be empty then.
                if (!fillOn && !linesOn) (fillOn, linesOn) = (fill != null, lines != null);
                var merged = new SvgStep
                {
                    Operation = SvgOperation.Laser,
                    LaserFill = fill?.LaserFill ?? new SvgLaserFillSettings(),
                    LaserLines = lines?.LaserLines ?? new SvgLaserLineSettings(),
                };
                merged.LaserFill.Enabled = fillOn;
                merged.LaserLines.Enabled = linesOn;
                steps.Add(merged);
            }
            return steps;
        }

        /// <summary>Milling preset with this name, or null.</summary>
        public SvgPreset FindPreset(string name) => Presets.FirstOrDefault(p => p.Name == name);

        /// <summary>Milling steps that use this preset.</summary>
        public IReadOnlyList<ISvgMillSection> UsersOf(string name) =>
            Steps.SelectMany(s => s.Sections).OfType<ISvgMillSection>().Where(s => s.Preset == name).ToList();

        /// <summary>Steps that use the preset follow the new name.</summary>
        public void RenamePreset(string oldName, string newName)
        {
            foreach (var section in UsersOf(oldName))
                section.Preset = newName;
        }

        /// <summary>
        /// Steps that use the preset take over its values as their own before it is deleted. So nothing changes in the steps.
        /// </summary>
        public void DetachPreset(SvgPreset preset)
        {
            foreach (var section in UsersOf(preset.Name))
            {
                switch (section)
                {
                    case SvgEngraveSettings s: s.Feed = preset.Feed; s.PlungeFeed = preset.PlungeFeed; break;
                    case SvgPocketSettings s: s.Feed = preset.Feed; s.PlungeFeed = preset.PlungeFeed; break;
                    case SvgCutSettings s: s.Feed = preset.Feed; s.PlungeFeed = preset.PlungeFeed; break;
                }
                section.Preset = SvgPreset.Custom;
            }
        }

        /// <summary>A name that no preset has yet: "Name", otherwise "Name 2", "Name 3" …</summary>
        public string UniquePresetName(string name, SvgPreset except = null) =>
            Unique(string.IsNullOrWhiteSpace(name) || name == SvgPreset.Custom ? "Preset" : name.Trim(), n => Presets.Any(p => p != except && p.Name == n));

        public string ToJson()
        {
            NumberSteps();
            return JsonSerializer.Serialize(this, JsonOptions);
        }

        /// <summary>Independent copy for a calculation in the background.</summary>
        public SvgSettings Clone() => FromJson(ToJson());

        public static SvgSettings FromJson(string json)
        {
            var s = JsonSerializer.Deserialize<SvgSettings>(json, JsonOptions) ?? new SvgSettings();
            bool hasSteps, hasMaterials, hasPasses;
            using (var doc = JsonDocument.Parse(json))
            {
                bool Has(string name) => doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty(name, out _);
                (hasSteps, hasMaterials) = (Has(nameof(Steps)), Has(nameof(Materials)));
                hasPasses = !hasMaterials || doc.RootElement.GetProperty(nameof(Materials)) is not { ValueKind: JsonValueKind.Array } list
                    || list.EnumerateArray().Any(m => m.ValueKind == JsonValueKind.Object && m.TryGetProperty(nameof(SvgMaterial.CutPasses), out _));
            }
            s.Placement ??= new SvgPlacementSettings();
            if (!hasSteps || s.Steps == null) s.Steps = OldSteps(s);
            s.Steps = s.Steps.Where(step => step != null && Enum.IsDefined(typeof(SvgOperation), step.Operation)).ToList();
            s.WasMigrated = s.Steps.Any(step => step.Enabled != null || step.Operation is SvgOperation.LaserFill or SvgOperation.LaserLines);
            s.Steps = MergeLaserSteps(s.Steps).Select(step => step.Normalize()).ToList();
            s.HadLaserSections = s.Steps.Any(step => step.Operation == SvgOperation.Laser && step.StoredObjects == null);
            s.NumberSteps();
            s.Presets = (s.Presets ?? SvgPreset.Defaults()).Where(p => p != null).ToList();
            foreach (var p in s.Presets) { p.Name ??= ""; p.Note ??= ""; }
            if (!hasMaterials) s.PresetsToMaterials();
            s.HadLaserPresets = !hasMaterials;
            foreach (var section in s.Steps.SelectMany(step => step.Sections).OfType<ISvgLaserSection>()) section.Preset = null;
            s.Materials = (s.Materials ?? new List<SvgMaterial>()).Where(m => m != null).ToList();
            foreach (var m in s.Materials) { m.Name ??= ""; m.Note ??= ""; }
            if (string.IsNullOrEmpty(s.Placement.Material)) s.Placement.Material = SvgMaterial.None;
            if (!hasPasses) s.PassesToMaterial();
            s.LaserFill = null;
            s.LaserLines = null;
            s.MillEngrave = null;
            s.MillPocket = null;
            s.MillCut = null;
            s.Enabled = null;
            return s;
        }

        public void Save(string path)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path)));
            File.WriteAllText(path, ToJson());
        }

        /// <summary>The file as it was before the conversion to one laser step is stored here.</summary>
        public static string BackupPath(string path) => Path.ChangeExtension(path, ".before-laser-step.json");

        /// <summary>The file as it was with the laser presets is stored here.</summary>
        public static string PresetBackupPath(string path) => Path.ChangeExtension(path, ".before-materials.json");

        /// <summary>The file as it was before the settings per object is stored here.</summary>
        public static string SectionBackupPath(string path) => Path.ChangeExtension(path, ".before-objects.json");

        /// <summary>
        /// Loads the settings, or returns the defaults if the file is missing or unreadable.
        /// A file in an earlier form is kept once under <see cref="BackupPath"/> or <see cref="PresetBackupPath"/> before it is converted.
        /// </summary>
        public static SvgSettings LoadOrDefault(string path)
        {
            try
            {
                if (!File.Exists(path)) return new SvgSettings();
                var settings = FromJson(File.ReadAllText(path));
                foreach (var (old, backup) in new[] { (settings.WasMigrated, BackupPath(path)), (settings.HadLaserPresets, PresetBackupPath(path)), (settings.HadLaserSections, SectionBackupPath(path)) })
                {
                    if (!old || File.Exists(backup)) continue;
                    try { File.Copy(path, backup); }
                    catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
                }
                return settings;
            }
            catch (Exception ex) when (ex is IOException || ex is JsonException || ex is UnauthorizedAccessException)
            {
                return new SvgSettings();
            }
        }
    }

    /// <summary>Files written before the app was translated contain German words for the fixed choices.</summary>
    public abstract class StoredWordConverter : JsonConverter<string>
    {
        private readonly string _former, _word;

        protected StoredWordConverter(string former, string word)
        {
            _former = former;
            _word = word;
        }

        public override string Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            string value = reader.GetString();
            return value == _former ? _word : value;
        }

        public override void Write(Utf8JsonWriter writer, string value, JsonSerializerOptions options) => writer.WriteStringValue(value);
    }

    public sealed class StoredColorConverter : StoredWordConverter
    {
        public StoredColorConverter() : base("Alle", SvgSettings.AllColors) { }
    }

    public sealed class StoredPresetConverter : StoredWordConverter
    {
        public StoredPresetConverter() : base("Eigene Werte", SvgPreset.Custom) { }
    }

    public sealed class StoredMaterialConverter : StoredWordConverter
    {
        public StoredMaterialConverter() : base("Kein Material", SvgMaterial.None) { }
    }
}
