using PCBMiniFactory.Core;
using PCBMiniFactory.Machine;
using PCBMiniFactory.Workflow;
using PCBMiniFactory.Wpf;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Windows.Media;

namespace PCBMiniFactoryGUI
{
    /// <summary>An entry in the step list: either the overview of the board or a machining step.</summary>
    public sealed class StepItem : INotifyPropertyChanged
    {
        private string _summary = "";
        private bool _isBusy;
        private string _error;
        private bool _isSaved;

        private StepItem(ProcessStep step, string title, string group, ImageSource icon, Color color)
        {
            Step = step;
            Title = title;
            Group = group;
            Icon = icon;
            NumberText = step == null || step.IsPreparation ? "" : step.Number.ToString();
            Color = color;
            Brush = new SolidColorBrush(color);
            Brush.Freeze();
        }

        public static StepItem Overview() => new StepItem(null, "Board and placement", "", Icons.Board, Color.FromRgb(0x5B, 0x63, 0x70));

        public static StepItem For(ProcessStep step)
        {
            string name = step.Kind switch
            {
                StepKind.Copper => "Copper",
                StepKind.PasteStencil => "Solder paste stencil",
                _ => step.Title,
            };
            string group = step.Kind switch
            {
                StepKind.TableHoles or StepKind.BlankHoles => "PREPARATION",
                StepKind.Copper => "EXPOSE AND ETCH",
                StepKind.SolderMask or StepKind.Silk => "SURFACE",
                _ => "FINISHING",
            };
            return new StepItem(step, name + (step.SideText.Length > 0 ? " " + step.SideText : ""), group, Icons.For(step.Kind), ColorOf(step.Kind));
        }

        public event PropertyChangedEventHandler PropertyChanged;

        /// <summary>Null for the overview.</summary>
        public ProcessStep Step { get; }

        public bool IsOverview => Step == null;
        public string Title { get; }

        /// <summary>Heading of the group in the list, empty for the overview.</summary>
        public string Group { get; }

        public ImageSource Icon { get; }
        public ImageSource IconSelected => Icons.Selected(Icon);
        public string NumberText { get; }
        public Color Color { get; }
        public SolidColorBrush Brush { get; }

        public string SideText => Step?.SideText ?? "";
        public bool HasSide => SideText.Length > 0;

        public string ToolText(ProcessSettings settings)
        {
            if (Step == null) return "";
            Tool tool = Output?.Tool ?? Step.ToolFor(settings);
            if (tool == Tool.Laser) return "Laser";
            return Step.Kind is StepKind.Outline or StepKind.SolderMask ? "Cutter" : "Drill bit";
        }

        public StepOutput Output { get; set; }

        /// <summary>Moves of the simulated machine, for playback.</summary>
        public System.Collections.Generic.IReadOnlyList<SimulatedMove> Moves { get; set; }

        /// <summary>Duration in seconds up to the end of the respective move.</summary>
        public double[] MoveTimes { get; set; }
        public GCodeFile GCode { get; set; }

        public string Summary
        {
            get => _summary;
            set { _summary = value; OnChanged(); }
        }

        public bool IsBusy
        {
            get => _isBusy;
            set { _isBusy = value; OnChanged(); }
        }

        public string Error
        {
            get => _error;
            set { _error = value; OnChanged(); OnChanged(nameof(HasError)); }
        }

        public bool HasError => !string.IsNullOrEmpty(_error);

        /// <summary>The current G-code has been saved. Reset with every recalculation.</summary>
        public bool IsSaved
        {
            get => _isSaved;
            set { _isSaved = value; OnChanged(); }
        }
        public static Color ColorOf(StepKind kind) => kind switch
        {
            StepKind.TableHoles => Color.FromRgb(0xA5, 0x6C, 0xF0),
            StepKind.BlankHoles => Color.FromRgb(0xA5, 0x6C, 0xF0),
            StepKind.Copper => Color.FromRgb(0xF0, 0x8A, 0x24),
            StepKind.SolderMask => Color.FromRgb(0x2F, 0xB3, 0x6B),
            StepKind.Silk => Color.FromRgb(0xE8, 0xE8, 0xE8),
            StepKind.Drill => Color.FromRgb(0x3A, 0x9B, 0xF0),
            StepKind.PasteStencil => Color.FromRgb(0xB4, 0xBC, 0xC8),
            StepKind.Outline => Color.FromRgb(0xE5, 0x4B, 0x4B),
            _ => Colors.Gray,
        };

        /// <summary>The tool to mount with its diameter, e.g. "Drill bit 0.8 mm".</summary>
        public string Bit(ProcessSettings settings)
        {
            double diameter = Step.Kind switch
            {
                StepKind.Drill => Step.DrillDiameter,
                StepKind.TableHoles or StepKind.BlankHoles => Output.Holes.Select(h => h.Diameter).FirstOrDefault(),
                _ => Output.LineWidth,
            };
            return ToolText(settings) + " " + diameter.ToString("0.0#", System.Globalization.CultureInfo.InvariantCulture) + " mm";
        }

        /// <summary>What to do at the machine before starting.</summary>
        public string Instructions(ProcessSettings settings)
        {
            if (Step == null)
                return "The board is centred between the alignment pins. The bottom side is mirrored at the pin axis; "
                    + "to flip it, turn the blank over left to right and put it back on the same pins.";
            const string place = " and put it on the alignment pins.";
            return Step.Kind switch
            {
                StepKind.TableHoles => "Only needed once. Mount a drill bit with the diameter of the pins, screw down a sacrificial board. "
                    + "Then put the pins into the holes; from then on they sit exactly at the coordinates from the machine profile.",
                StepKind.BlankHoles => "Mount the drill bit. Align the blank at the pre-drilling position and clamp it, with a sacrificial board underneath. "
                    + "The hole distance matters, not the exact centre. Several blanks can be drilled in advance.",
                StepKind.Copper when Step.Side == BoardSide.Bottom => "Mount the laser. Flip the board left to right" + place,
                StepKind.Copper => "Mount the laser. Place the board with the top side facing up" + place,
                StepKind.SolderMask when settings.Mask.Mode == MaskMode.ScrapeOpenings =>
                    "Apply solder mask to the whole area and cure it with the UV lamp. Mount an engraving or scraping bit and set the height (saved files: on the bed; start from the app: also on the surface). Place the board "
                    + (Step.Side == BoardSide.Bottom ? "flipped left to right" : "with the top side facing up") + place,
                StepKind.PasteStencil =>
                    "Mount the laser. Cut the foil for the stencil (e.g. Kapton) to the size of the blank, put it on the pins and fix it flat. "
                    + "Then put the stencil on the board, which is still held by the tabs in the blank on the pins"
                    + (Step.Side == BoardSide.Bottom ? "; for the bottom side flip the blank left to right." : "."),
                StepKind.SolderMask when Step.Side == BoardSide.Bottom => "Apply solder mask to the bottom side, flip the board left to right" + place,
                StepKind.SolderMask => "After etching: apply solder mask. Place the board with the top side facing up" + place,
                StepKind.Silk when Step.Side == BoardSide.Bottom => "Flip the board left to right" + place,
                StepKind.Silk => "Place the board with the top side facing up" + place,
                StepKind.Drill => (Step.DrillDiameter > 0 ? "Mount the drill bit " + Step.DrillDiameter.ToString("0.0#", System.Globalization.CultureInfo.InvariantCulture) + " mm" : "Drill bit")
                    + " and set the height again after every change (saved files: on the bed; start from the app: also on the surface). Place the board with the top side facing up" + place,
                StepKind.Outline => "Mount the cutter and set the height again, as for drilling. Place the board with the top side facing up" + place + " The board is cut out last.",
                _ => "",
            };
        }

        private void OnChanged([CallerMemberName] string name = null) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}
