using System.ComponentModel;

namespace PCBMiniFactory.Workflow
{
    public enum CopperMode
    {
        [Description("Negative – expose everything except copper")]
        ClearAll,

        [Description("Positive – expose the copper areas")]
        Positive,
    }

    public enum MaskMode
    {
        [Description("Expose everything except pads (UV solder mask)")]
        AllButOpenings,

        [Description("Expose only the pad openings")]
        OpeningsOnly,

        [Description("Cure the whole area, scrape the pads free (cutter)")]
        ScrapeOpenings,
    }

    /// <summary>Settings shared by all steps: blank and position on the alignment pins.</summary>
    public sealed class JobSettings
    {
        [DisplayName("Blank")]
        [Description("Chosen automatically when opening: the smallest one the board fits on. The board is centred between the pins.")]
        public string Blank { get; set; } = "";

        [DisplayName("Rotate board by 90°")]
        public bool Rotate { get; set; }

        [DisplayName("Offset on the blank X (mm)")]
        [Description("Position of the board centre relative to the centre of the pins. Drag in the preview to move it; this way a blank can be used several times.")]
        public double OffsetX { get; set; }

        [DisplayName("Offset on the blank Y (mm)")]
        public double OffsetY { get; set; }

        [DisplayName("Material thickness (mm)")]
        [Description("Blank including copper, measured from the bed. Applies to all steps on the board: focus height of the laser, drilling, milling and scraping the mask.")]
        public double MaterialHeight { get; set; } = 1.6;

        public JobSettings Clone() => (JobSettings)MemberwiseClone();
    }

    /// <summary>Drill holes for the alignment pins into a blank, at a free place on the table.</summary>
    public sealed class BlankDrillSettings
    {
        [DisplayName("Position for pre-drilling X (mm)")]
        [Description("Centre of the blank during pre-drilling, relative to the centre of the pins. It must be clear of the pins there; align and clamp it. Only the hole distance matters, the holes may be slightly off centre.")]
        public double OffsetX { get; set; } = -85;

        [DisplayName("Position for pre-drilling Y (mm)")]
        public double OffsetY { get; set; }


        [DisplayName("Safe height (mm)")]
        public double TravelHeight { get; set; } = 2;

        [DisplayName("Drill through (mm)")]
        [Description("How deep below the underside of the material to drill. Put a sacrificial board underneath.")]
        public double DrillDepth { get; set; } = 1;

        [DisplayName("Plunge feed rate (mm/min)")]
        public int PlungeFeed { get; set; } = 50;

        [DisplayName("Travel feed rate (mm/min)")]
        public int TravelFeed { get; set; } = 900;

        public BlankDrillSettings Clone() => (BlankDrillSettings)MemberwiseClone();
    }

    public sealed class CopperSettings
    {
        [DisplayName("Method")]
        public CopperMode Mode { get; set; } = CopperMode.ClearAll;

        [DisplayName("Contour paths")]
        [Description("Paths parallel to the contour. Negative without hatch: number × line width is the isolation width around the copper.")]
        public int ContourPasses { get; set; } = 10;

        [DisplayName("Hatch the rest")]
        [Description("Fill the area inside the last contour path with parallel lines. Off: only the contour paths, the rest stays.")]
        public bool HatchRest { get; set; }

        [DisplayName("Line spacing (%)")]
        [Description("Spacing of the hatch lines in percent of the laser spot width from the machine profile. Below 100 % they overlap, above it gaps remain.")]
        [ShowWhen(nameof(HatchRest), true)]
        public double HatchSpacing { get; set; } = 100;

        [DisplayName("Feed rate (mm/min)")]
        public int Feed { get; set; } = 300;

        [DisplayName("Power (%)")]
        public double Power { get; set; } = 100;

        public CopperSettings Clone() => (CopperSettings)MemberwiseClone();
    }

    public sealed class MaskSettings
    {
        private const MaskMode Expose1 = MaskMode.AllButOpenings, Expose2 = MaskMode.OpeningsOnly, Scrape = MaskMode.ScrapeOpenings;

        [DisplayName("Method")]
        public MaskMode Mode { get; set; } = MaskMode.AllButOpenings;

        [DisplayName("Contour paths")]
        [Description("Paths parallel to the contour before the rest is hatched. More paths give smoother edges.")]
        public int ContourPasses { get; set; } = 1;

        [DisplayName("Line spacing (%)")]
        [Description("Spacing of the hatch lines in percent of the laser spot width from the machine profile. Below 100 % they overlap, above it gaps remain.")]
        public double HatchSpacing { get; set; } = 100;

        [DisplayName("Enlarge openings (mm)")]
        [Description("Enlarges the pad openings on each side to compensate for misalignment and overexposure.")]
        public double OpeningGrow { get; set; } = 0.05;

        [DisplayName("Feed rate (mm/min)")]
        [ShowWhen(nameof(Mode), Expose1, Expose2)]
        public int Feed { get; set; } = 600;

        [DisplayName("Power (%)")]
        [ShowWhen(nameof(Mode), Expose1, Expose2)]
        public double Power { get; set; } = 100;

        [DisplayName("Cutter diameter (mm)")]
        [Description("Effective width of the engraving or scraping bit.")]
        [ShowWhen(nameof(Mode), Scrape)]
        public double ToolDiameter { get; set; } = 0.3;

        [DisplayName("Removal depth (mm)")]
        [Description("How deep below the surface: the lacquer layer, but no copper if possible.")]
        [ShowWhen(nameof(Mode), Scrape)]
        public double Depth { get; set; } = 0.03;


        [DisplayName("Feed rate (mm/min)")]
        [ShowWhen(nameof(Mode), Scrape)]
        public int MillFeed { get; set; } = 200;

        [DisplayName("Plunge feed rate (mm/min)")]
        [ShowWhen(nameof(Mode), Scrape)]
        public int PlungeFeed { get; set; } = 30;

        [DisplayName("Safe height (mm)")]
        [ShowWhen(nameof(Mode), Scrape)]
        public double TravelHeight { get; set; } = 1;

        public MaskSettings Clone() => (MaskSettings)MemberwiseClone();
    }

    public sealed class SilkSettings
    {
        [DisplayName("Contour paths")]
        [Description("Paths parallel to the contour before the rest is hatched. More paths give smoother edges.")]
        public int ContourPasses { get; set; } = 1;

        [DisplayName("Line spacing (%)")]
        [Description("Spacing of the hatch lines in percent of the laser spot width from the machine profile. Below 100 % they overlap, above it gaps remain.")]
        public double HatchSpacing { get; set; } = 100;

        [DisplayName("Feed rate (mm/min)")]
        public int Feed { get; set; } = 600;

        [DisplayName("Power (%)")]
        public double Power { get; set; } = 100;

        public SilkSettings Clone() => (SilkSettings)MemberwiseClone();
    }

    /// <summary>Solder paste stencil: the laser cuts the openings of the paste layer out of a foil.</summary>
    public sealed class PasteSettings
    {
        [DisplayName("Shrink openings (mm)")]
        [Description("Shrinks every opening on each side so that not too much paste is applied. 0: as in the Gerber data.")]
        public double Shrink { get; set; } = 0.05;

        [DisplayName("Kerf width (mm)")]
        [Description("Width of the laser cut. The path lies half the width inside so that the opening has the right size.")]
        public double Kerf { get; set; } = 0.05;

        [DisplayName("Passes")]
        [Description("How many times each contour is cut until the foil is cut through.")]
        public int Passes { get; set; } = 2;

        [DisplayName("Holes for the alignment pins")]
        [Description("Also cuts the pin holes into the foil. The stencil then lies on the same pins exactly over the board.")]
        public bool CutPinHoles { get; set; } = true;

        [DisplayName("Foil thickness (mm)")]
        [Description("The foil lies on the bed. This determines the focus height of the laser.")]
        public double FoilThickness { get; set; } = 0.1;

        [DisplayName("Feed rate (mm/min)")]
        public int Feed { get; set; } = 300;

        [DisplayName("Power (%)")]
        public double Power { get; set; } = 100;

        public PasteSettings Clone() => (PasteSettings)MemberwiseClone();
    }

    public sealed class DrillStepSettings
    {

        [DisplayName("Safe height (mm)")]
        [Description("Height above the material for travel moves.")]
        public double TravelHeight { get; set; } = 2;

        [DisplayName("Drill through (mm)")]
        [Description("How deep below the underside of the material to drill.")]
        public double DrillDepth { get; set; } = 1;

        [DisplayName("Plunge feed rate (mm/min)")]
        public int PlungeFeed { get; set; } = 50;

        [DisplayName("Travel feed rate (mm/min)")]
        public int TravelFeed { get; set; } = 900;

        public DrillStepSettings Clone() => (DrillStepSettings)MemberwiseClone();
    }

    /// <summary>Drill holes for the alignment pins into the table. There is no blank here, drilling starts at the bed.</summary>
    public sealed class TableHoleSettings
    {
        [DisplayName("Height above the bed (mm)")]
        [Description("0: directly into the bed. With a sacrificial board, its thickness.")]
        public double MaterialHeight { get; set; }

        [DisplayName("Safe height (mm)")]
        [Description("Height above the material for travel moves.")]
        public double TravelHeight { get; set; } = 2;

        [DisplayName("Drilling depth (mm)")]
        [Description("How deep to drill into the bed.")]
        public double DrillDepth { get; set; } = 8;

        [DisplayName("Plunge feed rate (mm/min)")]
        public int PlungeFeed { get; set; } = 50;

        [DisplayName("Travel feed rate (mm/min)")]
        public int TravelFeed { get; set; } = 900;

        public TableHoleSettings Clone() => (TableHoleSettings)MemberwiseClone();
    }

    public sealed class OutlineSettings
    {
        [DisplayName("Cutter diameter (mm)")]
        public double ToolDiameter { get; set; } = 1.0;


        [DisplayName("Depth per pass (mm)")]
        [Description("Depth per pass.")]
        public double DepthPerPass { get; set; } = 0.4;

        [DisplayName("Mill through (mm)")]
        [Description("How deep below the underside of the material to mill.")]
        public double ExtraDepth { get; set; } = 0.2;

        [DisplayName("Tabs")]
        [Description("Break-off points on the outer contour, evenly spaced. The board stays attached to the blank and is broken out afterwards. 0: none.")]
        public int TabCount { get; set; } = 4;

        [DisplayName("Tab width (mm)")]
        [Description("Width of the material left standing at the tab.")]
        public double TabWidth { get; set; } = 1.5;

        [DisplayName("Tab thickness (mm)")]
        [Description("Material thickness below the tab. Thin is easy to break; the full material thickness gives a solid tab.")]
        public double TabHeight { get; set; } = 0.5;

        [DisplayName("Feed rate (mm/min)")]
        public int Feed { get; set; } = 120;

        [DisplayName("Plunge feed rate (mm/min)")]
        public int PlungeFeed { get; set; } = 50;

        [DisplayName("Safe height (mm)")]
        public double TravelHeight { get; set; } = 2;

        [DisplayName("Travel feed rate (mm/min)")]
        public int TravelFeed { get; set; } = 900;

        public OutlineSettings Clone() => (OutlineSettings)MemberwiseClone();
    }
}
