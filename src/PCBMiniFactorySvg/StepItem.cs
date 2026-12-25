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
    /// <summary>Eine Zeile unter dem Titel: Bereich oder Werkzeug, Farbe und Vorlage.</summary>
    public sealed record StepDetail(string Text, Brush Swatch, Visibility SwatchVisibility);

    /// <summary>Ein Eintrag in der Liste: die Übersicht (Motiv und Lage) oder ein Schritt.</summary>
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

        /// <param name="material">Name des gewählten Materials, für die Zeilen unter dem Titel.</param>
        /// <param name="objects">Bearbeitung je Objekt der Zeichnung in einem Laserschritt.</param>
        public static StepItem For(SvgStep step, System.Func<string> material, System.Func<SvgStep, IReadOnlyList<SvgObjectSetting>> objects) => new StepItem(step, material, objects);

        public event PropertyChangedEventHandler PropertyChanged;

        /// <summary>Null bei der Übersicht.</summary>
        public SvgStep Step { get; }

        public SvgOperation? Operation => Step?.Operation;
        public bool IsOverview => Step == null;

        public static string NameOf(SvgOperation operation) => operation switch
        {
            SvgOperation.Laser => "Laser",
            SvgOperation.MillEngrave => "Gravieren",
            SvgOperation.MillPocket => "Taschen ausräumen",
            _ => "Ausschneiden",
        };

        public static string GroupOf(SvgOperation operation) => SvgPlanner.ToolOf(operation) == Tool.Laser ? "Laser" : "Fräsen";

        public static string NameOf(ISvgLaserSection section) => section.Work == SvgLaserWork.Cut ? "Schneiden" : "Gravieren";

        public string Title => Operation is SvgOperation op ? NameOf(op) : "Motiv und Lage";

        public ImageSource Icon => Operation switch
        {
            null => Icons.Vector,
            SvgOperation.Laser => Icons.Laser,
            SvgOperation.MillEngrave => Icons.MillEngrave,
            SvgOperation.MillPocket => Icons.MillPocket,
            _ => Icons.Outline,
        };

        public ImageSource IconSelected => Icons.Selected(Icon);

        /// <summary>Farbe der Bahnen in der Vorschau.</summary>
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

        /// <summary>Farbe der Bahnen: im Laserschritt Gravieren und Schneiden verschieden.</summary>
        public Color ColorOf(ISvgStepSettings section) => section is ISvgLaserSection { Work: SvgLaserWork.Cut } ? CutColor : Color;

        /// <summary>Position in der Reihenfolge, ab 1.</summary>
        public int Number
        {
            get => _number;
            set { _number = value; OnChanged(); OnChanged(nameof(NumberText)); OnChanged(nameof(FileStem)); }
        }

        public string NumberText => IsOverview ? "" : Number + ".";

        /// <summary>Dateiname ohne Motivname und Endung.</summary>
        public string FileStem => Operation switch
        {
            null => "",
            SvgOperation.Laser => Number + "_Laser",
            SvgOperation.MillEngrave => Number + "_Fraesen_Gravur",
            SvgOperation.MillPocket => Number + "_Fraesen_Taschen",
            _ => Number + "_Fraesen_Ausschneiden",
        };

        public string AutomationName => IsOverview ? Title : NumberText + " " + Title;
        public Tool Tool => Operation is SvgOperation op ? SvgPlanner.ToolOf(op) : Tool.Laser;
        public string ToolText => IsOverview ? "" : Tool == Tool.Laser ? "Laser" : "Fräser";

        /// <summary>Beim Laser je Bearbeitung eine Zeile mit der Zahl ihrer Objekte, beim Fräser Farbe und Vorlage.</summary>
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
                    if (groups.Count == 0) return new[] { Line("Kein Objekt wird gelasert") };
                    string material = _material();
                    return groups.Select(g => Line(ObjectRow.WorkNames[(int)g.Key] + " · " + g.Count() + (g.Count() == 1 ? " Objekt" : " Objekte")
                        + (g.Key == SvgObjectWork.Custom || material == SvgMaterial.None ? "" : " · " + material))).ToList();
                }
                return Step.Sections.OfType<ISvgMillSection>().Select(s =>
                {
                    bool all = s.Color == SvgSettings.AllColors;
                    return new StepDetail(ToolText + " · " + (all ? "alle Farben" : s.Color) + " · " + (s.Preset == SvgPreset.Custom ? "eigene Werte" : s.Preset),
                        all ? Brushes.Transparent : BrushOf(s.Color), all ? Visibility.Collapsed : Visibility.Visible);
                }).ToList();
            }
        }

        private static Brush BrushOf(string color)
        {
            try { return new SolidColorBrush((Color)ColorConverter.ConvertFromString(color)); }
            catch (System.FormatException) { return Brushes.Transparent; }
        }

        /// <summary>Schon einmal angeklickt: Seine Bahnen folgen dann jeder Änderung an Lage und Material.</summary>
        public bool WasOpened { get; set; }

        /// <summary>Werkzeugwege je Gruppe gleicher Werte; leer, wenn es nichts zu tun gibt, null vor der Berechnung.</summary>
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

        /// <summary>Nach einer Änderung der Einstellungen: Farbe und Vorlage neu anzeigen.</summary>
        public void Refresh()
        {
            OnChanged(nameof(Details));
        }

        /// <summary>Was vor dem Start an der Maschine zu tun ist.</summary>
        public string Instructions => Operation switch
        {
            null => "SVG öffnen (Knopf oben oder Ziehen und Ablegen) oder mit „Neu“ selbst zeichnen. Werkzeuge über der Vorschau: "
                + "Verschieben bewegt das ganze Motiv, Auswählen greift einzelne Formen, Linie bis Oval zeichnen neue. "
                + "Links einen Schritt wählen, um ihn einzustellen, zu speichern oder zu starten; im Laserschritt bekommt jedes Objekt seine eigene Bearbeitung.",
            SvgOperation.Laser => "Laser montieren. Unten für jedes Objekt wählen, was mit ihm passiert. Gravieren füllt Flächen und fährt Linien nach, Schneiden folgt dem Rand. "
                + "Alles läuft in einem Durchlauf, Gravieren immer zuerst. Ohne Fokushöhe im Maschinenprofil vorher auf das Material scharf stellen.",
            SvgOperation.MillEngrave => "Gravierfräser montieren und die Höhe auf die Unterlage einmessen. Fräst entlang der Linien bis zur eingestellten Tiefe.",
            SvgOperation.MillPocket => "Fräser montieren und die Höhe auf die Unterlage einmessen. Räumt die gefüllten Flächen Lage für Lage bis zur Tiefe aus.",
            _ => "Fräser montieren, eine Opferplatte unterlegen und die Höhe auf die Unterlage einmessen. Schneidet die Teile aus; sie bleiben an den Haltestegen hängen.",
        };

        private void OnChanged([CallerMemberName] string name = null) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}
