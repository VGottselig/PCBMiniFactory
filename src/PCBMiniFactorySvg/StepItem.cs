using PCBMiniFactory.Machine;
using PCBMiniFactory.Workflow;
using PCBMiniFactory.Wpf;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Media;

namespace PCBMiniFactorySvg
{
    /// <summary>A line below the title: section or tool, colour and preset.</summary>
    public sealed record StepDetail(string Text, Brush Swatch, Visibility SwatchVisibility);

    /// <summary>An entry in the list: the overview (Artwork and placement) or a step.</summary>
    public sealed class StepItem : INotifyPropertyChanged
    {
        private string _summary = "";
        private bool _isBusy;
        private string _error;
        private bool _isSaved;
        private int _number;

        private readonly System.Func<string> _material;
        private readonly System.Func<SvgStep, IReadOnlyList<SvgObjectSetting>> _objects;

        private StepItem(SvgStep step, System.Func<string> material = null, System.Func<SvgStep, IReadOnlyList<SvgObjectSetting>> objects = null)
        {
            _material = material ?? (() => SvgMaterial.None);
            _objects = objects ?? (_ => System.Array.Empty<SvgObjectSetting>());
            Step = step;
        }

        public static StepItem Overview() => new StepItem(null);

        /// <param name="material">Name of the selected material, for the lines below the title.</param>
        /// <param name="objects">Processing per object of the drawing in a laser step.</param>
        public static StepItem For(SvgStep step, System.Func<string> material, System.Func<SvgStep, IReadOnlyList<SvgObjectSetting>> objects) => new StepItem(step, material, objects);

        public event PropertyChangedEventHandler PropertyChanged;

        /// <summary>Null for the overview.</summary>
        public SvgStep Step { get; }

        public SvgOperation? Operation => Step?.Operation;
        public bool IsOverview => Step == null;

        public static string NameOf(SvgOperation operation) => operation switch
        {
            SvgOperation.Laser => "Laser",
            SvgOperation.MillEngrave => "Engrave",
            SvgOperation.MillPocket => "Clear pockets",
            _ => "Cut out",
        };

        public static string GroupOf(SvgOperation operation) => SvgPlanner.ToolOf(operation) == Tool.Laser ? "Laser" : "Mill";

        public static string NameOf(ISvgLaserSection section) => section.Work == SvgLaserWork.Cut ? "Cut" : "Engrave";

        public string Title => Operation is SvgOperation op ? NameOf(op) : "Artwork and placement";

        public ImageSource Icon => Operation switch
        {
            null => Icons.Vector,
            SvgOperation.Laser => Icons.Laser,
            SvgOperation.MillEngrave => Icons.MillEngrave,
            SvgOperation.MillPocket => Icons.MillPocket,
            _ => Icons.Outline,
        };

        public ImageSource IconSelected => Icons.Selected(Icon);

        /// <summary>Colour of the paths in the preview.</summary>
        public Color Color => Operation switch
        {
            null => Color.FromRgb(0x5B, 0x63, 0x70),
            SvgOperation.Laser => FillColor,
            SvgOperation.MillEngrave => Color.FromRgb(0x2F, 0xB3, 0x6B),
            SvgOperation.MillPocket => Color.FromRgb(0x3A, 0x9B, 0xF0),
            _ => Color.FromRgb(0xE5, 0x4B, 0x4B),
        };

        private static readonly Color FillColor = Color.FromRgb(0xF0, 0x8A, 0x24);
        private static readonly Color CutColor = Color.FromRgb(0xF5, 0xC2, 0x3A);

        /// <summary>Colour of the paths: different for engraving and cutting in the laser step.</summary>
        public Color ColorOf(ISvgStepSettings section) => section is ISvgLaserSection { Work: SvgLaserWork.Cut } ? CutColor : Color;

        /// <summary>Position in the order, from 1.</summary>
        public int Number
        {
            get => _number;
            set { _number = value; OnChanged(); OnChanged(nameof(NumberText)); OnChanged(nameof(FileStem)); }
        }

        public string NumberText => IsOverview ? "" : Number + ".";

        /// <summary>File name without artwork name and extension.</summary>
        public string FileStem => Operation switch
        {
            null => "",
            SvgOperation.Laser => Number + "_Laser",
            SvgOperation.MillEngrave => Number + "_Mill_engrave",
            SvgOperation.MillPocket => Number + "_Mill_pockets",
            _ => Number + "_Mill_cut_out",
        };

        public string AutomationName => IsOverview ? Title : NumberText + " " + Title;
        public Tool Tool => Operation is SvgOperation op ? SvgPlanner.ToolOf(op) : Tool.Laser;
        public string ToolText => IsOverview ? "" : Tool == Tool.Laser ? "Laser" : "Cutter";

        /// <summary>For the laser one line per kind of processing with the number of its objects, for the cutter colour and preset.</summary>
        public IReadOnlyList<StepDetail> Details
        {
            get
            {
                StepDetail Line(string text) => new StepDetail(text, Brushes.Transparent, Visibility.Collapsed);
                if (IsOverview) return System.Array.Empty<StepDetail>();
                if (Operation == SvgOperation.Laser)
                {
                    var objects = _objects(Step);
                    if (objects.Count == 0) return System.Array.Empty<StepDetail>();
                    var groups = objects.Where(o => o.Work != SvgObjectWork.Off).GroupBy(o => o.Work).OrderBy(g => g.Key).ToList();
                    if (groups.Count == 0) return new[] { Line("No object is lasered") };
                    string material = _material();
                    return groups.Select(g => Line(ObjectRow.WorkNames[(int)g.Key] + " · " + g.Count() + (g.Count() == 1 ? " object" : " objects")
                        + (g.Key == SvgObjectWork.Custom || material == SvgMaterial.None ? "" : " · " + material))).ToList();
                }
                return Step.Sections.OfType<ISvgMillSection>().Select(s =>
                {
                    bool all = s.Color == SvgSettings.AllColors;
                    return new StepDetail(ToolText + " · " + (all ? "all colours" : s.Color) + " · " + (s.Preset == SvgPreset.Custom ? "own values" : s.Preset),
                        all ? Brushes.Transparent : BrushOf(s.Color), all ? Visibility.Collapsed : Visibility.Visible);
                }).ToList();
            }
        }

        private static Brush BrushOf(string color)
        {
            try { return new SolidColorBrush((Color)ColorConverter.ConvertFromString(color)); }
            catch (System.FormatException) { return Brushes.Transparent; }
        }

        /// <summary>Clicked before: its paths then follow every change of position and material.</summary>
        public bool WasOpened { get; set; }

        /// <summary>Toolpaths per group of equal values; empty if there is nothing to do, null before the calculation.</summary>
        public IReadOnlyList<SvgSectionOutput> Outputs { get; set; }
        public IReadOnlyList<SimulatedMove> Moves { get; set; }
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

        public bool IsSaved
        {
            get => _isSaved;
            set { _isSaved = value; OnChanged(); }
        }

        /// <summary>After a change of the settings: show colour and preset again.</summary>
        public void Refresh()
        {
            OnChanged(nameof(Details));
        }

        /// <summary>What to do at the machine before starting.</summary>
        public string Instructions => Operation switch
        {
            null => "Open an SVG (button at the top or drag and drop) or draw your own with “New”. Tools above the preview: "
                + "Move moves the whole artwork, Select grabs individual shapes, Line to Oval draw new ones. "
                + "Select a step on the left to set it up, save or start it; in the laser step every object gets its own processing.",
            SvgOperation.Laser => "Mount the laser. Choose below what happens to each object. Engrave fills areas and traces lines, Cut follows the edge. "
                + "Everything runs in one go, engraving always first. Without a focus height in the machine profile, focus on the material first.",
            SvgOperation.MillEngrave => "Mount an engraving bit and set the height on the bed. Mills along the lines down to the set depth.",
            SvgOperation.MillPocket => "Mount a cutter and set the height on the bed. Clears the filled areas layer by layer down to the depth.",
            _ => "Mount a cutter, put a sacrificial board underneath and set the height on the bed. Cuts out the parts; they stay attached at the tabs.",
        };

        private void OnChanged([CallerMemberName] string name = null) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}
