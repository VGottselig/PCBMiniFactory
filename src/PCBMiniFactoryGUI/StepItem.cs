using PCBMiniFactory.Core;
using PCBMiniFactory.Machine;
using PCBMiniFactory.Workflow;
using PCBMiniFactory.Wpf;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Media;

namespace PCBMiniFactoryGUI
{
    /// <summary>Ein Eintrag in der Schrittliste: entweder die Übersicht der Platine oder ein Bearbeitungsschritt.</summary>
    public sealed class StepItem : INotifyPropertyChanged
    {
        private string _summary = "";
        private bool _isBusy;
        private string _error;
        private bool _isSaved;

        private StepItem(ProcessStep step, string title, string group, Geometry icon, Color color)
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

        public static StepItem Overview() => new StepItem(null, "Platine und Lage", "", Icons.Board, Color.FromRgb(0x5B, 0x63, 0x70));

        public static StepItem For(ProcessStep step)
        {
            string name = step.Kind switch
            {
                StepKind.Copper => "Kupfer",
                StepKind.PasteStencil => "Lötpastenschablone",
                _ => step.Title,
            };
            string group = step.Kind switch
            {
                StepKind.TableHoles or StepKind.BlankHoles => "VORBEREITUNG",
                StepKind.Copper => "BELICHTEN UND ÄTZEN",
                StepKind.SolderMask or StepKind.Silk => "OBERFLÄCHE",
                _ => "ABSCHLUSS",
            };
            return new StepItem(step, name + (step.SideText.Length > 0 ? " " + step.SideText : ""), group, Icons.For(step.Kind), ColorOf(step.Kind));
        }

        public event PropertyChangedEventHandler PropertyChanged;

        /// <summary>Null bei der Übersicht.</summary>
        public ProcessStep Step { get; }

        public bool IsOverview => Step == null;
        public string Title { get; }

        /// <summary>Überschrift der Gruppe in der Liste, leer bei der Übersicht.</summary>
        public string Group { get; }

        public Geometry Icon { get; }
        public string NumberText { get; }
        public Color Color { get; }
        public SolidColorBrush Brush { get; }

        public string AutomationName => Step?.ToString() ?? Title;

        public string SideText => Step?.SideText ?? "";
        public bool HasSide => SideText.Length > 0;

        public string ToolText(ProcessSettings settings)
        {
            if (Step == null) return "";
            Tool tool = Output?.Tool ?? Step.ToolFor(settings);
            if (tool == Tool.Laser) return "Laser";
            return Step.Kind is StepKind.Outline or StepKind.SolderMask ? "Fräser" : "Bohrer";
        }

        public bool CanBeDisabled => Step != null;

        public bool Enabled
        {
            get => Step?.Enabled ?? true;
            set
            {
                if (Step == null || Step.Enabled == value) return;
                Step.Enabled = value;
                OnChanged();
            }
        }

        public StepOutput Output { get; set; }

        /// <summary>Bewegungen der simulierten Maschine, für die Wiedergabe.</summary>
        public System.Collections.Generic.IReadOnlyList<SimulatedMove> Moves { get; set; }

        /// <summary>Laufzeit in Sekunden bis zum Ende der jeweiligen Bewegung.</summary>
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

        /// <summary>Der aktuelle G-Code wurde gespeichert. Wird bei jeder Neuberechnung zurückgesetzt.</summary>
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

        /// <summary>Was vor dem Start an der Maschine zu tun ist.</summary>
        public string Instructions(ProcessSettings settings)
        {
            if (Step == null)
                return "Die Platine liegt mittig zwischen den Passstiften. Die Unterseite wird an der Stiftachse gespiegelt; "
                    + "der Rohling wird zum Wenden links-rechts umgedreht und wieder auf dieselben Stifte gelegt.";
            const string place = " und auf die Passstifte legen.";
            return Step.Kind switch
            {
                StepKind.TableHoles => "Nur einmal nötig. Bohrer im Durchmesser der Stifte montieren, Opferplatte festschrauben. "
                    + "Danach die Stifte in die Löcher setzen; ab dann sitzen sie genau an den Koordinaten aus dem Maschinenprofil.",
                StepKind.BlankHoles => "Bohrer montieren. Rohling an der Vorbohr-Stelle ausrichten und festklemmen, eine Opferplatte unterlegen. "
                    + "Es kommt auf den Lochabstand an, nicht auf die genaue Mitte. Mehrere Rohlinge können auf Vorrat gebohrt werden.",
                StepKind.Copper when Step.Side == BoardSide.Bottom => "Laser montieren. Platine links-rechts wenden" + place,
                StepKind.Copper => "Laser montieren. Platine mit der Oberseite nach oben" + place,
                StepKind.SolderMask when settings.Mask.Mode == MaskMode.ScrapeOpenings =>
                    "Lötstopplack vollflächig auftragen und mit der UV-Lampe aushärten. Gravier- oder Kratzfräser montieren und die Höhe auf die Oberfläche einmessen. Platine "
                    + (Step.Side == BoardSide.Bottom ? "links-rechts gewendet" : "mit der Oberseite nach oben") + place,
                StepKind.PasteStencil =>
                    "Laser montieren. Folie für die Schablone (z. B. Kapton) auf Rohlingsgröße zuschneiden, auf die Stifte legen und flach fixieren. "
                    + "Danach die Schablone auf die Platine legen, die noch an den Stegen im Rohling auf den Stiften liegt"
                    + (Step.Side == BoardSide.Bottom ? "; für die Unterseite den Rohling links-rechts wenden." : "."),
                StepKind.SolderMask when Step.Side == BoardSide.Bottom => "Lötstopplack auf die Unterseite auftragen, Platine links-rechts wenden" + place,
                StepKind.SolderMask => "Nach dem Ätzen: Lötstopplack auftragen. Platine mit der Oberseite nach oben" + place,
                StepKind.Silk when Step.Side == BoardSide.Bottom => "Platine links-rechts wenden" + place,
                StepKind.Silk => "Platine mit der Oberseite nach oben" + place,
                StepKind.Drill => "Bohrer montieren. Platine mit der Oberseite nach oben" + place,
                StepKind.Outline => "Fräser montieren. Platine mit der Oberseite nach oben" + place + " Die Platine wird zuletzt ausgeschnitten.",
                _ => "",
            };
        }

        private void OnChanged([CallerMemberName] string name = null) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}
