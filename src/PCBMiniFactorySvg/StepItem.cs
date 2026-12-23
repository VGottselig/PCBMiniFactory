using PCBMiniFactory.Machine;
using PCBMiniFactory.Workflow;
using PCBMiniFactory.Wpf;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Media;

namespace PCBMiniFactorySvg
{
    /// <summary>Ein Eintrag in der Liste: die Übersicht (Motiv und Lage) oder ein Schritt.</summary>
    public sealed class StepItem : INotifyPropertyChanged
    {
        private string _summary = "";
        private bool _isBusy;
        private string _error;
        private bool _isSaved;
        private int _number;

        private StepItem(SvgStep step)
        {
            Step = step;
        }

        public static StepItem Overview() => new StepItem(null);

        public static StepItem For(SvgStep step) => new StepItem(step);

        public event PropertyChangedEventHandler PropertyChanged;

        /// <summary>Null bei der Übersicht.</summary>
        public SvgStep Step { get; }

        public SvgOperation? Operation => Step?.Operation;
        public bool IsOverview => Step == null;

        public static string NameOf(SvgOperation operation) => operation switch
        {
            SvgOperation.LaserFill => "Flächen füllen",
            SvgOperation.LaserLines => "Linien und Konturen",
            SvgOperation.MillEngrave => "Gravieren",
            SvgOperation.MillPocket => "Taschen ausräumen",
            _ => "Ausschneiden",
        };

        public static string GroupOf(SvgOperation operation) => SvgPlanner.ToolOf(operation) == Tool.Laser ? "Laser" : "Fräsen";

        public string Title => Operation is SvgOperation op ? NameOf(op) : "Motiv und Lage";

        public ImageSource Icon => Operation switch
        {
            null => Icons.Vector,
            SvgOperation.LaserFill => Icons.LaserFill,
            SvgOperation.LaserLines => Icons.LaserLines,
            SvgOperation.MillEngrave => Icons.MillEngrave,
            SvgOperation.MillPocket => Icons.MillPocket,
            _ => Icons.CutOut,
        };

        /// <summary>Farbe der Bahnen in der Vorschau.</summary>
        public Color Color => Operation switch
        {
            null => Color.FromRgb(0x5B, 0x63, 0x70),
            SvgOperation.LaserFill => Color.FromRgb(0xF0, 0x8A, 0x24),
            SvgOperation.LaserLines => Color.FromRgb(0xF5, 0xC2, 0x3A),
            SvgOperation.MillEngrave => Color.FromRgb(0x2F, 0xB3, 0x6B),
            SvgOperation.MillPocket => Color.FromRgb(0x3A, 0x9B, 0xF0),
            _ => Color.FromRgb(0xE5, 0x4B, 0x4B),
        };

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
            SvgOperation.LaserFill => Number + "_Laser_Flaechen",
            SvgOperation.LaserLines => Number + "_Laser_Linien",
            SvgOperation.MillEngrave => Number + "_Fraesen_Gravur",
            SvgOperation.MillPocket => Number + "_Fraesen_Taschen",
            _ => Number + "_Fraesen_Ausschneiden",
        };

        public string AutomationName => IsOverview ? Title : NumberText + " " + Title;
        public bool CanBeDisabled => !IsOverview;
        public Tool Tool => Operation is SvgOperation op ? SvgPlanner.ToolOf(op) : Tool.Laser;
        public string ToolText => IsOverview ? "" : Tool == Tool.Laser ? "Laser" : "Fräser";

        public bool Enabled
        {
            get => Step?.Enabled ?? true;
            set { if (Step == null || Step.Enabled == value) return; Step.Enabled = value; OnChanged(); }
        }

        /// <summary>Werkzeug, Farbe und Vorlage in einer Zeile.</summary>
        public string Detail
        {
            get
            {
                if (IsOverview) return "";
                var s = Step.Settings;
                string color = s.Color == SvgSettings.AllColors ? "alle Farben" : s.Color;
                string preset = s.Preset == SvgPreset.Custom ? "eigene Werte" : s.Preset;
                return ToolText + " · " + color + " · " + preset;
            }
        }

        /// <summary>Farbfeld der bearbeiteten SVG-Farbe; leer bei allen Farben.</summary>
        public Brush Swatch
        {
            get
            {
                if (IsOverview || Step.Settings.Color == SvgSettings.AllColors) return Brushes.Transparent;
                try { return new SolidColorBrush((Color)ColorConverter.ConvertFromString(Step.Settings.Color)); }
                catch (System.FormatException) { return Brushes.Transparent; }
            }
        }

        public Visibility SwatchVisibility => IsOverview || Step.Settings.Color == SvgSettings.AllColors ? Visibility.Collapsed : Visibility.Visible;

        public StepOutput Output { get; set; }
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
            OnChanged(nameof(Detail));
            OnChanged(nameof(Swatch));
            OnChanged(nameof(SwatchVisibility));
        }

        /// <summary>Was vor dem Start an der Maschine zu tun ist.</summary>
        public string Instructions => Operation switch
        {
            null => "SVG öffnen (Knopf oben oder Ziehen und Ablegen) oder mit „Neu“ selbst zeichnen. Werkzeuge über der Vorschau: "
                + "Verschieben bewegt das ganze Motiv, Auswählen greift einzelne Formen, Linie bis Oval zeichnen neue. "
                + "Schritte links laufen von oben nach unten; jeder kann sich auf eine Farbe beschränken.",
            SvgOperation.LaserFill => "Laser montieren und auf das Material scharf stellen, oder die Fokushöhe im Maschinenprofil eintragen. Graviert die gefüllten Flächen.",
            SvgOperation.LaserLines => "Laser montieren. Fährt jede Linie und jeden Flächenrand ab; mit mehreren Durchgängen auch zum Schneiden. Bei Maschinen mit Fokushöhe wandert der Fokus je Durchgang ins Material.",
            SvgOperation.MillEngrave => "Gravierfräser montieren und die Höhe auf die Unterlage einmessen. Fräst entlang der Linien bis zur eingestellten Tiefe.",
            SvgOperation.MillPocket => "Fräser montieren und die Höhe auf die Unterlage einmessen. Räumt die gefüllten Flächen Lage für Lage bis zur Tiefe aus.",
            _ => "Fräser montieren, eine Opferplatte unterlegen und die Höhe auf die Unterlage einmessen. Schneidet die Teile aus; sie bleiben an den Haltestegen hängen.",
        };

        private void OnChanged([CallerMemberName] string name = null) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}
