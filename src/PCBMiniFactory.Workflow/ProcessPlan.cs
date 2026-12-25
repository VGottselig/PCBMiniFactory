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
        /// <summary>Once only: drill holes for the alignment pins into the table.</summary>
        TableHoles,

        /// <summary>Drill alignment holes into a blank, at a free place on the table.</summary>
        BlankHoles,

        Copper,
        SolderMask,
        Silk,
        Drill,

        /// <summary>Solder paste stencil made of foil, cut with the laser.</summary>
        PasteStencil,

        Outline,
    }

    /// <summary>A machining step that yields a G-code program of its own.</summary>
    public sealed class ProcessStep
    {
        internal ProcessStep(int number, StepKind kind, BoardSide side, double drillDiameter = 0)
        {
            DrillDiameter = drillDiameter;
            Number = number;
            Kind = kind;
            Side = side;
        }

        /// <summary>Order on the board from 1; 0 for the preparation.</summary>
        public int Number { get; }
        public StepKind Kind { get; }

        /// <summary>Which side faces up. With <see cref="BoardSide.Bottom"/> it is mirrored at the pin axis.</summary>
        public BoardSide Side { get; }

        /// <summary>For drilling, the diameter of the drill bit in mm, otherwise 0.</summary>
        public double DrillDiameter { get; }

        /// <summary>
        /// Drill bit for a hole: rounded to 0.01 mm so that conversions from inches do not result in a separate bit.
        /// </summary>
        public static double BitFor(Drill hole) => Math.Round(hole.Diameter, 2, MidpointRounding.AwayFromZero);

        /// <summary>Identifier for remembering settings per step, e.g. "Copper_Top".</summary>
        public string Key => Kind + "_" + Side + (DrillDiameter > 0 ? "_" + DrillDiameter.ToString("0.##", CultureInfo.InvariantCulture) : "");

        /// <summary>Preparation that does not belong to the individual board.</summary>
        public bool IsPreparation => Kind is StepKind.TableHoles or StepKind.BlankHoles;

        /// <summary>Tool with the defaults; depending on the method the mask can also be milled, see <see cref="ToolFor"/>.</summary>
        public Tool Tool => Kind is StepKind.TableHoles or StepKind.BlankHoles or StepKind.Drill or StepKind.Outline ? Tool.Spindle : Tool.Laser;

        public Tool ToolFor(ProcessSettings settings) =>
            Kind == StepKind.SolderMask && settings?.Mask.Mode == MaskMode.ScrapeOpenings ? Tool.Spindle : Tool;

        /// <summary>Thickness of what lies below the tool, in mm: the foil for the stencil, otherwise the board.</summary>
        public double MaterialHeightFor(ProcessSettings settings) =>
            Kind switch
            {
                StepKind.PasteStencil => settings.Paste.FoilThickness,
                StepKind.TableHoles => settings.TableHoles.MaterialHeight,
                _ => settings.Job.MaterialHeight,
            };

        public string Title => Kind switch
        {
            StepKind.TableHoles => "Pin holes in the table",
            StepKind.BlankHoles => "Pre-drill blank",
            StepKind.Copper => "Expose copper",
            StepKind.SolderMask => "Solder mask",
            StepKind.Silk => "Silkscreen",
            StepKind.Drill => "Drill" + (DrillDiameter > 0 ? " " + DrillDiameter.ToString("0.0#", CultureInfo.InvariantCulture) + " mm" : ""),
            StepKind.PasteStencil => "Solder paste stencil",
            StepKind.Outline => "Cut out",
            _ => Kind.ToString(),
        };

        public string SideText => Side switch
        {
            BoardSide.Top => "top",
            BoardSide.Bottom => "bottom",
            _ => "",
        };

        /// <summary>File name without extension, e.g. "02_Copper_top".</summary>
        public string FileStem
        {
            get
            {
                string name = Kind switch
                {
                    StepKind.TableHoles => "Pin_holes_table",
                    StepKind.BlankHoles => "Pre-drill_blank",
                    StepKind.Copper => "Copper",
                    StepKind.SolderMask => "Mask",
                    StepKind.Silk => "Silkscreen",
                    StepKind.Drill => "Drill" + (DrillDiameter > 0 ? "_" + DrillDiameter.ToString("0.0#", CultureInfo.InvariantCulture) + "mm" : ""),
                    StepKind.PasteStencil => "Stencil",
                    StepKind.Outline => "Cut out",
                    _ => Kind.ToString(),
                };
                string side = Side switch { BoardSide.Top => "_top", BoardSide.Bottom => "_bottom", _ => "" };
                return Number.ToString("00") + "_" + name + side;
            }
        }

        public override string ToString() =>
            (IsPreparation ? "" : Number + ". ") + Title + (SideText.Length > 0 ? " " + SideText : "");
    }

    /// <summary>
    /// Position of the board on the fixed alignment pins. The board is centred on the pin axis;
    /// the bottom side is mirrored at this axis. Because the holes of the blank are exactly at the pin distance,
    /// it lies on the same pins again after flipping, with the bottom side exactly below the top side.
    /// </summary>
    public sealed class Placement
    {
        /// <param name="margin">Margin around the board, e.g. the cutter radius when cutting out.</param>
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
            // Rectangle of the board on the blank, relative to the pin centre, as it lies on top.
            BoardArea = new Bounds2D(Job.OffsetX - BoardWidth / 2, Job.OffsetY - BoardLength / 2, Job.OffsetX + BoardWidth / 2, Job.OffsetY + BoardLength / 2);
            FitProblem = pins.FitProblem(Blank, BoardArea);
        }

        public BoardData Board { get; }
        public JobSettings Job { get; }
        public PinLayout Pins { get; }

        /// <summary>The selected blank, null if the name is not in the profile.</summary>
        public Blank Blank { get; }

        /// <summary>Centre of the board in Gerber coordinates; it ends up at the centre of the pins.</summary>
        public Point2D BoardCenter { get; }

        /// <summary>Board including margin across the axis, after rotating.</summary>
        public double BoardWidth { get; }

        /// <summary>Board including margin along the axis, after rotating.</summary>
        public double BoardLength { get; }

        /// <summary>Board including margin on the blank, relative to the pin centre, with the top side facing up.</summary>
        public Bounds2D BoardArea { get; }

        /// <summary>Why the board does not fit on the blank, or null.</summary>
        public string FitProblem { get; }

        /// <summary>X of the mirror axis in the G-code.</summary>
        public double MirrorAxisX => Pins.Center.X;

        /// <summary>The blank as it lies on the pins. Empty without a blank.</summary>
        public Bounds2D BlankBounds => Blank == null ? Bounds2D.Empty : BlankAt(Pins.Center);

        public Bounds2D BlankAt(Point2D center) => Blank == null ? Bounds2D.Empty
            : new Bounds2D(center.X - Blank.Width / 2, center.Y - Blank.Length / 2, center.X + Blank.Width / 2, center.Y + Blank.Length / 2);

        public Point2D Map(Point2D p, BoardSide side)
        {
            double x = p.X - BoardCenter.X, y = p.Y - BoardCenter.Y;
            if (Job.Rotate) (x, y) = (-y, x);
            // First move on the blank, then flip: when flipping, the offset also moves to the other side of the axis.
            x += Job.OffsetX;
            y += Job.OffsetY;
            if (side == BoardSide.Bottom) x = -x;
            return new Point2D(Pins.Center.X + x, Pins.Center.Y + y);
        }

        public Polyline Map(Polyline line, BoardSide side) => new Polyline(line.Points.Select(p => Map(p, side)).ToList());

        public IReadOnlyList<Polyline> Map(IEnumerable<Polyline> lines, BoardSide side) => lines.Select(l => Map(l, side)).ToList();

        /// <summary>Area the preview should show: blank, pins and board.</summary>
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

    /// <summary>The steps for a board, in the order of machining.</summary>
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

        /// <summary>Position on the pins. The margin is the cutter radius so that the milling path fits on the blank as well.</summary>
        public Placement Placement => For(Board, Settings, Pins);

        public static Placement For(BoardData board, ProcessSettings settings, PinLayout pins) =>
            new Placement(board, settings.Job, pins, settings.Outline.ToolDiameter / 2);

        /// <summary>
        /// Creates the steps for which there is data: first the preparation (pin holes in the table, pre-drill blank,
        /// both deselected), then copper, mask and silkscreen for each side, then drilling (one step per drill bit), solder paste stencil for each side and cutting out (deselected).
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
            // One step per drill bit, the smallest first: the bit is changed by hand in between.
            foreach (double diameter in board.Drills.Select(ProcessStep.BitFor).Distinct().OrderBy(d => d))
                Add(StepKind.Drill, BoardSide.Both, drillDiameter: diameter);
            // The stencil comes while the board is still held by the tabs in the blank on the pins.
            foreach (var side in new[] { BoardSide.Top, BoardSide.Bottom })
            {
                if (board.HasLayer(LayerKind.Paste, side)) Add(StepKind.PasteStencil, side);
            }
            if (!board.Bounds.IsEmpty) Add(StepKind.Outline, BoardSide.Both);
            return new ProcessPlan(board, settings, pins, steps);
        }

        /// <summary>
        /// Keeps the selected blank and its rotation if the board fits on it; otherwise like <see cref="ChooseBlank"/>.
        /// </summary>
        public static bool KeepOrChooseBlank(BoardData board, ProcessSettings settings, PinLayout pins)
        {
            if (For(board, settings, pins).FitProblem == null) return true;
            // If it does not fit at its current place, first try centred on the same blank.
            settings.Job.OffsetX = 0;
            settings.Job.OffsetY = 0;
            if (For(board, settings, pins).FitProblem == null) return true;
            return ChooseBlank(board, settings, pins);
        }

        /// <summary>
        /// Chooses the smallest blank the board fits on, and whether it is rotated for that.
        /// Returns false and leaves the settings alone if none fits.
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
