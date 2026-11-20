using PCBMiniFactory.Machine;
using PCBMiniFactory.Workflow;
using PCBMiniFactory.Wpf;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Media;

namespace PCBMiniFactorySvg
{
    /// <summary>Ein Eintrag in der Liste: die Übersicht (Motiv und Lage) oder eine Bearbeitung.</summary>
    public sealed class OperationItem : INotifyPropertyChanged
    {
        private string _summary = "";
        private bool _isBusy;
        private string _error;
        private bool _isSaved;
        private bool _enabled;

        private OperationItem(SvgOperation? operation, string title, string group, Geometry icon, Color color, string fileStem)
        {
            Operation = operation;
            Title = title;
            Group = group;
            Icon = icon;
            Color = color;
            FileStem = fileStem;
        }

        public static OperationItem Overview() =>
            new OperationItem(null, "Motiv und Lage", "", Icons.Vector, Color.FromRgb(0x5B, 0x63, 0x70), "");

        public static OperationItem For(SvgOperation operation) => operation switch
        {
            SvgOperation.LaserFill => new OperationItem(operation, "Flächen füllen", "LASER", Icons.Hatch, Color.FromRgb(0xF0, 0x8A, 0x24), "1_Laser_Flaechen"),
            SvgOperation.LaserLines => new OperationItem(operation, "Linien und Konturen", "LASER", Icons.Laser, Color.FromRgb(0xF5, 0xC2, 0x3A), "2_Laser_Linien"),
            SvgOperation.MillEngrave => new OperationItem(operation, "Gravieren", "FRÄSEN", Icons.Silk, Color.FromRgb(0x2F, 0xB3, 0x6B), "3_Fraesen_Gravur"),
            SvgOperation.MillPocket => new OperationItem(operation, "Taschen ausräumen", "FRÄSEN", Icons.Pocket, Color.FromRgb(0x3A, 0x9B, 0xF0), "4_Fraesen_Taschen"),
            _ => new OperationItem(operation, "Ausschneiden", "FRÄSEN", Icons.Outline, Color.FromRgb(0xE5, 0x4B, 0x4B), "5_Fraesen_Ausschneiden"),
        };

        public event PropertyChangedEventHandler PropertyChanged;

        /// <summary>Null bei der Übersicht.</summary>
        public SvgOperation? Operation { get; }

        public bool IsOverview => Operation == null;
        public string Title { get; }
        public string Group { get; }
        public Geometry Icon { get; }
        public Color Color { get; }

        /// <summary>Dateiname ohne Motivname und Endung.</summary>
        public string FileStem { get; }

        public string AutomationName => Title;
        public bool CanBeDisabled => Operation != null;
        public Tool Tool => Operation is SvgOperation op ? SvgPlanner.ToolOf(op) : Tool.Laser;
        public string ToolText => Operation == null ? "" : Tool == Tool.Laser ? "Laser" : "Fräser";

        public bool Enabled
        {
            get => _enabled;
            set { if (_enabled == value) return; _enabled = value; OnChanged(); }
        }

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

        /// <summary>Was vor dem Start an der Maschine zu tun ist.</summary>
        public string Instructions => Operation switch
        {
            null => "SVG öffnen: über den Knopf oben oder per Ziehen und Ablegen. Gefüllte Flächen und Linien werden mit ihrer Farbe gelesen; "
                + "jede Bearbeitung kann sich auf eine Farbe beschränken. Das Motiv lässt sich in der Vorschau verschieben.",
            SvgOperation.LaserFill => "Laser montieren und auf das Material scharf stellen, oder die Fokushöhe im Maschinenprofil eintragen. Graviert die gefüllten Flächen.",
            SvgOperation.LaserLines => "Laser montieren. Fährt jede Linie und jeden Flächenrand ab; mit mehreren Durchgängen auch zum Schneiden.",
            SvgOperation.MillEngrave => "Gravierfräser montieren und die Höhe auf die Unterlage einmessen. Fräst entlang der Linien bis zur eingestellten Tiefe.",
            SvgOperation.MillPocket => "Fräser montieren und die Höhe auf die Unterlage einmessen. Räumt die gefüllten Flächen Lage für Lage bis zur Tiefe aus.",
            _ => "Fräser montieren, eine Opferplatte unterlegen und die Höhe auf die Unterlage einmessen. Schneidet die Teile aus; sie bleiben an den Haltestegen hängen.",
        };

        private void OnChanged([CallerMemberName] string name = null) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}
