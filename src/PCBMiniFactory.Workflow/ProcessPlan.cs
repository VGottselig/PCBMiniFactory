using PCBMiniFactory.Core;
using PCBMiniFactory.Machine;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace PCBMiniFactory.Workflow
{
    public enum StepKind
    {
        /// <summary>Einmalig: Löcher für die Passstifte in den Tisch bohren.</summary>
        TableHoles,

        /// <summary>Passlöcher in einen Rohling bohren, an einer freien Stelle des Tischs.</summary>
        BlankHoles,

        Copper,
        SolderMask,
        Silk,
        Drill,

        /// <summary>Lötpastenschablone aus Folie, mit dem Laser geschnitten.</summary>
        PasteStencil,

        Outline,
    }

    /// <summary>Ein Bearbeitungsschritt, der ein eigenes G-Code-Programm ergibt.</summary>
    public sealed class ProcessStep
    {
        internal ProcessStep(int number, StepKind kind, BoardSide side, double drillDiameter = 0)
        {
            DrillDiameter = drillDiameter;
            Number = number;
            Kind = kind;
            Side = side;
        }

        /// <summary>Reihenfolge an der Platine ab 1; 0 bei der Vorbereitung.</summary>
        public int Number { get; }
        public StepKind Kind { get; }

        /// <summary>Welche Seite oben liegt. Bei <see cref="BoardSide.Bottom"/> wird an der Stiftachse gespiegelt.</summary>
        public BoardSide Side { get; }

        /// <summary>Beim Bohren der Durchmesser des Bohrers in mm, sonst 0.</summary>
        public double DrillDiameter { get; }

        /// <summary>
        /// Bohrer für ein Loch: auf 0,01 mm gerundet, damit Umrechnungen aus Zoll keinen eigenen Bohrer ergeben.
        /// </summary>
        public static double BitFor(Drill hole) => Math.Round(hole.Diameter, 2, MidpointRounding.AwayFromZero);

        /// <summary>Kennung zum Merken von Einstellungen je Schritt, z. B. „Copper_Top“.</summary>
        public string Key => Kind + "_" + Side + (DrillDiameter > 0 ? "_" + DrillDiameter.ToString("0.##", CultureInfo.InvariantCulture) : "");

        /// <summary>Vorbereitung, die nicht zur einzelnen Platine gehört.</summary>
        public bool IsPreparation => Kind is StepKind.TableHoles or StepKind.BlankHoles;

        /// <summary>Werkzeug mit den Vorgaben; die Maske kann je nach Verfahren auch gefräst werden, siehe <see cref="ToolFor"/>.</summary>
        public Tool Tool => Kind is StepKind.TableHoles or StepKind.BlankHoles or StepKind.Drill or StepKind.Outline ? Tool.Spindle : Tool.Laser;

        public Tool ToolFor(ProcessSettings settings) =>
            Kind == StepKind.SolderMask && settings?.Mask.Mode == MaskMode.ScrapeOpenings ? Tool.Spindle : Tool;

        /// <summary>Stärke dessen, was unter dem Werkzeug liegt, in mm: bei der Schablone die Folie, sonst die Platine.</summary>
        public double MaterialHeightFor(ProcessSettings settings) =>
            Kind switch
            {
                StepKind.PasteStencil => settings.Paste.FoilThickness,
                StepKind.TableHoles => settings.TableHoles.MaterialHeight,
                _ => settings.Job.MaterialHeight,
            };

        public string Title => Kind switch
        {
            StepKind.TableHoles => "Stiftlöcher in den Tisch",
            StepKind.BlankHoles => "Rohling vorbohren",
            StepKind.Copper => "Kupfer belichten",
            StepKind.SolderMask => "Lötstoppmaske",
            StepKind.Silk => "Beschriftung",
            StepKind.Drill => "Bohren" + (DrillDiameter > 0 ? " " + DrillDiameter.ToString("0.0#", CultureInfo.GetCultureInfo("de-DE")) + " mm" : ""),
            StepKind.PasteStencil => "Lötpastenschablone",
            StepKind.Outline => "Ausschneiden",
            _ => Kind.ToString(),
        };

        public string SideText => Side switch
        {
            BoardSide.Top => "oben",
            BoardSide.Bottom => "unten",
            _ => "",
        };

        /// <summary>Dateiname ohne Endung, z. B. „02_Kupfer_oben“.</summary>
        public string FileStem
        {
            get
            {
                string name = Kind switch
                {
                    StepKind.TableHoles => "Stiftloecher_Tisch",
                    StepKind.BlankHoles => "Rohling_vorbohren",
                    StepKind.Copper => "Kupfer",
                    StepKind.SolderMask => "Maske",
                    StepKind.Silk => "Beschriftung",
                    StepKind.Drill => "Bohren" + (DrillDiameter > 0 ? "_" + DrillDiameter.ToString("0.0#", CultureInfo.InvariantCulture) + "mm" : ""),
                    StepKind.PasteStencil => "Schablone",
                    StepKind.Outline => "Ausschneiden",
                    _ => Kind.ToString(),
                };
                string side = Side switch { BoardSide.Top => "_oben", BoardSide.Bottom => "_unten", _ => "" };
                return Number.ToString("00") + "_" + name + side;
            }
        }

        public override string ToString() =>
            (IsPreparation ? "" : Number + ". ") + Title + (SideText.Length > 0 ? " " + SideText : "");
    }

    /// <summary>
    /// Lage der Platine auf den fest montierten Passstiften. Die Platine liegt mittig auf der Stiftachse;
    /// die Unterseite wird an dieser Achse gespiegelt. Weil der Rohling seine Löcher genau im Stiftabstand hat,
    /// liegt er nach dem Wenden wieder auf denselben Stiften und die Unterseite genau unter der Oberseite.
    /// </summary>
    public sealed class Placement
    {
        /// <param name="margin">Rand um die Platine, z. B. der Fräserradius beim Ausschneiden.</param>
        public Placement(BoardData board, JobSettings job, PinLayout pins, double margin = 0)
        {
            Board = board ?? throw new ArgumentNullException(nameof(board));
            Job = job ?? new JobSettings();
            Pins = pins ?? throw new ArgumentNullException(nameof(pins));
            Blank = pins.Find(Job.Blank);
            Bounds2D b = board.Bounds.IsEmpty ? new Bounds2D(0, 0, 0, 0) : board.Bounds;
            BoardCenter = b.Center;
            double m = Math.Max(0, margin);
            BoardWidth = (Job.Rotate ? b.Height : b.Width) + 2 * m;
            BoardLength = (Job.Rotate ? b.Width : b.Height) + 2 * m;
            // Rechteck der Platine auf dem Rohling, relativ zur Stiftmitte, wie es oben liegt.
            BoardArea = new Bounds2D(Job.OffsetX - BoardWidth / 2, Job.OffsetY - BoardLength / 2, Job.OffsetX + BoardWidth / 2, Job.OffsetY + BoardLength / 2);
            FitProblem = pins.FitProblem(Blank, BoardArea);
        }

        public BoardData Board { get; }
        public JobSettings Job { get; }
        public PinLayout Pins { get; }

        /// <summary>Der gewählte Rohling, null wenn der Name nicht im Profil steht.</summary>
        public Blank Blank { get; }

        /// <summary>Mitte der Platine in Gerber-Koordinaten; sie landet auf der Mitte der Stifte.</summary>
        public Point2D BoardCenter { get; }

        /// <summary>Platine samt Rand quer zur Achse, nach dem Drehen.</summary>
        public double BoardWidth { get; }

        /// <summary>Platine samt Rand entlang der Achse, nach dem Drehen.</summary>
        public double BoardLength { get; }

        /// <summary>Platine samt Rand auf dem Rohling, relativ zur Stiftmitte, mit der Oberseite nach oben.</summary>
        public Bounds2D BoardArea { get; }

        /// <summary>Warum die Platine nicht auf den Rohling passt, oder null.</summary>
        public string FitProblem { get; }

        /// <summary>X der Spiegelachse im G-Code.</summary>
        public double MirrorAxisX => Pins.Center.X;

        /// <summary>Der Rohling, wie er auf den Stiften liegt. Leer ohne Rohling.</summary>
        public Bounds2D BlankBounds => Blank == null ? Bounds2D.Empty : BlankAt(Pins.Center);

        public Bounds2D BlankAt(Point2D center) => Blank == null ? Bounds2D.Empty
            : new Bounds2D(center.X - Blank.Width / 2, center.Y - Blank.Length / 2, center.X + Blank.Width / 2, center.Y + Blank.Length / 2);

        public Point2D Map(Point2D p, BoardSide side)
        {
            double x = p.X - BoardCenter.X, y = p.Y - BoardCenter.Y;
            if (Job.Rotate) (x, y) = (-y, x);
            // Erst auf dem Rohling verschieben, dann wenden: Beim Wenden wandert auch der Versatz auf die andere Seite der Achse.
            x += Job.OffsetX;
            y += Job.OffsetY;
            if (side == BoardSide.Bottom) x = -x;
            return new Point2D(Pins.Center.X + x, Pins.Center.Y + y);
        }

        public Polyline Map(Polyline line, BoardSide side) => new Polyline(line.Points.Select(p => Map(p, side)).ToList());

        public IReadOnlyList<Polyline> Map(IEnumerable<Polyline> lines, BoardSide side) => lines.Select(l => Map(l, side)).ToList();

        /// <summary>Bereich, den die Vorschau zeigen sollte: Rohling, Stifte und Platine.</summary>
        public Bounds2D ViewBounds
        {
            get
            {
                var b = Bounds2D.Of(Pins.Pins).Include(BlankBounds);
                var board = Board.Bounds;
                if (!board.IsEmpty)
                {
                    b = b.Include(Map(new Point2D(board.MinX, board.MinY), BoardSide.Top))
                         .Include(Map(new Point2D(board.MaxX, board.MaxY), BoardSide.Top));
                }
                return b;
            }
        }
    }

    /// <summary>Die Schritte für eine Platine, in der Reihenfolge der Bearbeitung.</summary>
    public sealed class ProcessPlan
    {
        private ProcessPlan(BoardData board, ProcessSettings settings, PinLayout pins, IReadOnlyList<ProcessStep> steps)
        {
            Board = board;
            Settings = settings;
            Pins = pins;
            Steps = steps;
        }

        public BoardData Board { get; }
        public ProcessSettings Settings { get; }
        public PinLayout Pins { get; }
        public IReadOnlyList<ProcessStep> Steps { get; }

        /// <summary>Lage auf den Stiften. Der Rand ist der Fräserradius, damit auch die Fräsbahn auf den Rohling passt.</summary>
        public Placement Placement => For(Board, Settings, Pins);

        public static Placement For(BoardData board, ProcessSettings settings, PinLayout pins) =>
            new Placement(board, settings.Job, pins, settings.Outline.ToolDiameter / 2);

        /// <summary>
        /// Legt die Schritte an, für die es Daten gibt: zuerst die Vorbereitung (Stiftlöcher im Tisch, Rohling vorbohren,
        /// beide abgewählt), dann je Seite Kupfer, Maske und Beschriftung, dann Bohren (je Bohrer ein Schritt), Lötpastenschablone je Seite und Ausschneiden (abgewählt).
        /// </summary>
        public static ProcessPlan Create(BoardData board, ProcessSettings settings, PinLayout pins)
        {
            if (board == null) throw new ArgumentNullException(nameof(board));
            if (pins == null) throw new ArgumentNullException(nameof(pins));
            settings ??= new ProcessSettings();
            var steps = new List<ProcessStep>();
            int number = 0;
            void Add(StepKind kind, BoardSide side, bool preparation = false, double drillDiameter = 0)
            {
                steps.Add(new ProcessStep(preparation ? 0 : ++number, kind, side, drillDiameter));
            }

            Add(StepKind.TableHoles, BoardSide.Both, preparation: true);
            Add(StepKind.BlankHoles, BoardSide.Both, preparation: true);

            foreach (var (kind, layer) in new[] { (StepKind.Copper, LayerKind.Copper), (StepKind.SolderMask, LayerKind.SolderMask), (StepKind.Silk, LayerKind.Silk) })
            {
                foreach (var side in new[] { BoardSide.Top, BoardSide.Bottom })
                {
                    if (board.HasLayer(layer, side)) Add(kind, side);
                }
            }
            // Je Bohrer ein Schritt, der kleinste zuerst: Dazwischen wird der Bohrer von Hand gewechselt.
            foreach (double diameter in board.Drills.Select(ProcessStep.BitFor).Distinct().OrderBy(d => d))
                Add(StepKind.Drill, BoardSide.Both, drillDiameter: diameter);
            // Die Schablone kommt, solange die Platine noch an den Stegen im Rohling auf den Stiften liegt.
            foreach (var side in new[] { BoardSide.Top, BoardSide.Bottom })
            {
                if (board.HasLayer(LayerKind.Paste, side)) Add(StepKind.PasteStencil, side);
            }
            if (!board.Bounds.IsEmpty) Add(StepKind.Outline, BoardSide.Both);
            return new ProcessPlan(board, settings, pins, steps);
        }

        /// <summary>
        /// Behält den gewählten Rohling samt Drehung, wenn die Platine darauf passt; sonst wie <see cref="ChooseBlank"/>.
        /// </summary>
        public static bool KeepOrChooseBlank(BoardData board, ProcessSettings settings, PinLayout pins)
        {
            if (For(board, settings, pins).FitProblem == null) return true;
            // Passt sie an der bisherigen Stelle nicht, zuerst mittig auf demselben Rohling versuchen.
            settings.Job.OffsetX = 0;
            settings.Job.OffsetY = 0;
            if (For(board, settings, pins).FitProblem == null) return true;
            return ChooseBlank(board, settings, pins);
        }

        /// <summary>
        /// Wählt den kleinsten Rohling, auf den die Platine passt, und ob sie dafür gedreht wird.
        /// Liefert false und lässt die Einstellungen, wenn keiner passt.
        /// </summary>
        public static bool ChooseBlank(BoardData board, ProcessSettings settings, PinLayout pins)
        {
            double margin = settings.Outline.ToolDiameter;
            var b = board.Bounds;
            var best = pins.BestFit(b.Width + margin, b.Height + margin);
            if (best == null) return false;
            settings.Job.Blank = best.Value.Blank.Name;
            settings.Job.Rotate = best.Value.Rotate;
            settings.Job.OffsetX = 0;
            settings.Job.OffsetY = 0;
            return true;
        }
    }
}
