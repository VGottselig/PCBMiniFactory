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

        private StepItem(SvgStep step, LaserMaterialTestSettings test = null, System.Func<string> material = null)
        {
            _material = material ?? (() => SvgMaterial.None);
            Step = step;
            Test = test;
        }

        public static StepItem ForTest(LaserMaterialTestSettings test) => new StepItem(null, test);

        public static StepItem Overview() => new StepItem(null);

        /// <param name="material">Name des gewählten Materials, für die Zeile unter dem Titel.</param>
        public static StepItem For(SvgStep step, System.Func<string> material) => new StepItem(step, null, material);

        private string ValuesText(ISvgStepSettings section) => section switch
        {
            ISvgMillSection mill => mill.Preset == SvgPreset.Custom ? "eigene Werte" : mill.Preset,
            ISvgLaserSection laser => (_material() == SvgMaterial.None ? "eigene Werte," : _material()) + " " + (laser.Work == SvgLaserWork.Cut ? "schneiden" : "gravieren"),
            _ => "eigene Werte",
        };

        public event PropertyChangedEventHandler PropertyChanged;

        /// <summary>Werte des Materialtests, wenn dieser Schritt einer ist; sonst null.</summary>
        public LaserMaterialTestSettings Test { get; }

        public bool IsTest => Test != null;

        /// <summary>Felder des berechneten Materialtests.</summary>
        public MaterialTestPlan TestPlan { get; set; }

        /// <summary>Null bei der Übersicht und beim Materialtest.</summary>
        public SvgStep Step { get; }

        public SvgOperation? Operation => Step?.Operation;
        public bool IsOverview => Step == null && Test == null;

        public static string NameOf(SvgOperation operation) => operation switch
        {
            SvgOperation.Laser => "Laser",
            SvgOperation.MillEngrave => "Gravieren",
            SvgOperation.MillPocket => "Taschen ausräumen",
            _ => "Ausschneiden",
        };

        public static string GroupOf(SvgOperation operation) => SvgPlanner.ToolOf(operation) == Tool.Laser ? "Laser" : "Fräsen";

        public static string NameOf(ISvgLaserSection section) => section is SvgLaserFillSettings ? "Flächen" : "Konturen";

        public string Title => IsTest ? "Materialtest" : Operation is SvgOperation op ? NameOf(op) : "Motiv und Lage";

        public ImageSource Icon => IsTest ? Icons.MaterialTest : Operation switch
        {
            null => Icons.Vector,
            SvgOperation.Laser => Icons.LaserFill,
            SvgOperation.MillEngrave => Icons.MillEngrave,
            SvgOperation.MillPocket => Icons.MillPocket,
            _ => Icons.CutOut,
        };

        /// <summary>Farbe der Bahnen in der Vorschau.</summary>
        public Color Color => IsTest ? FillColor : Operation switch
        {
            null => Color.FromRgb(0x5B, 0x63, 0x70),
            SvgOperation.Laser => FillColor,
            SvgOperation.MillEngrave => Color.FromRgb(0x2F, 0xB3, 0x6B),
            SvgOperation.MillPocket => Color.FromRgb(0x3A, 0x9B, 0xF0),
            _ => Color.FromRgb(0xE5, 0x4B, 0x4B),
        };

        private static readonly Color FillColor = Color.FromRgb(0xF0, 0x8A, 0x24);
        private static readonly Color LinesColor = Color.FromRgb(0xF5, 0xC2, 0x3A);

        /// <summary>Farbe der Bahnen eines Bereichs: im Laserschritt Flächen und Linien verschieden.</summary>
        public Color ColorOf(ISvgStepSettings section) => section is SvgLaserLineSettings ? LinesColor : Color;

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

        /// <summary>Je eingeschaltetem Bereich eine Zeile.</summary>
        public IReadOnlyList<StepDetail> Details
        {
            get
            {
                if (IsOverview) return System.Array.Empty<StepDetail>();
                if (IsTest)
                    return new[] { new StepDetail(Test.Kind == MaterialTestKind.Cut ? "Schneiden: Vorschub × Durchgänge" : "Gravieren: Vorschub × Leistung", Brushes.Transparent, Visibility.Collapsed) };
                var active = Step.ActiveSections;
                if (active.Count == 0) return new[] { new StepDetail("Beide Bereiche sind aus", Brushes.Transparent, Visibility.Collapsed) };
                return active.Select(s =>
                {
                    bool all = s.Color == SvgSettings.AllColors;
                    string what = s is ISvgLaserSection laser ? NameOf(laser) : ToolText;
                    return new StepDetail(what + " · " + (all ? "alle Farben" : s.Color) + " · " + ValuesText(s),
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

        /// <summary>Werkzeugwege je Bereich; leer, wenn es nichts zu tun gibt, null vor der Berechnung.</summary>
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
        public string Instructions => IsTest
            ? "Laser montieren und das Material auflegen. Lage und Materialstärke stellst du in „Motiv und Lage“ ein, dort auch auf dem Bettfoto. "
                + "Jedes Feld hat eigene Werte: Zeilen sind Vorschübe, Spalten " + (Test.Kind == MaterialTestKind.Cut ? "Durchgänge mit 100 %." : "Leistungen in %.")
                + " Mit „Neu“ oder „SVG öffnen …“ kommen deine eigenen Schritte wieder."
            : Operation switch
        {
            null => "SVG öffnen (Knopf oben oder Ziehen und Ablegen) oder mit „Neu“ selbst zeichnen. Werkzeuge über der Vorschau: "
                + "Verschieben bewegt das ganze Motiv, Auswählen greift einzelne Formen, Linie bis Oval zeichnen neue. "
                + "Links einen Schritt wählen, um ihn einzustellen, zu speichern oder zu starten; jeder kann sich auf eine Farbe beschränken.",
            SvgOperation.Laser => "Laser montieren. Flächen und Konturen lassen sich gravieren oder schneiden, alles in einem Durchlauf und Gravieren immer zuerst. "
                + "Was du nicht brauchst, schaltest du unten aus. Ohne Fokushöhe im Maschinenprofil vorher auf das Material scharf stellen.",
            SvgOperation.MillEngrave => "Gravierfräser montieren und die Höhe auf die Unterlage einmessen. Fräst entlang der Linien bis zur eingestellten Tiefe.",
            SvgOperation.MillPocket => "Fräser montieren und die Höhe auf die Unterlage einmessen. Räumt die gefüllten Flächen Lage für Lage bis zur Tiefe aus.",
            _ => "Fräser montieren, eine Opferplatte unterlegen und die Höhe auf die Unterlage einmessen. Schneidet die Teile aus; sie bleiben an den Haltestegen hängen.",
        };

        private void OnChanged([CallerMemberName] string name = null) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}
