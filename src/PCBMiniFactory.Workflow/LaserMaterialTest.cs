using PCBMiniFactory.Core;
using PCBMiniFactory.Machine;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace PCBMiniFactory.Workflow
{
    public enum MaterialTestKind
    {
        [Description("Engrave: feed rate × power, filled squares")]
        Engrave,

        [Description("Cut: feed rate × passes, full power, outlines")]
        Cut,

        [Description("Focus: lines, each with the laser at a different height")]
        Focus,
    }

    /// <summary>Settings for a laser test; they are saved permanently.</summary>
    public sealed class LaserMaterialTestSettings
    {
        [DisplayName("Kind")]
        public MaterialTestKind Kind { get; set; } = MaterialTestKind.Engrave;

        [DisplayName("Height from (mm)")]
        [Description("Distance from the set focus height: − is closer to the material, + further away, 0 as it is now. Not below −5.")]
        [ShowWhen(nameof(Kind), MaterialTestKind.Focus)]
        public double FocusMin { get; set; } = -3;

        [DisplayName("Height to (mm)")]
        [ShowWhen(nameof(Kind), MaterialTestKind.Focus)]
        public double FocusMax { get; set; } = 3;

        [DisplayName("Height step per line (mm)")]
        [ShowWhen(nameof(Kind), MaterialTestKind.Focus)]
        public double FocusStep { get; set; } = 0.25;

        [DisplayName("Spacing of the lines (mm)")]
        [ShowWhen(nameof(Kind), MaterialTestKind.Focus)]
        public double LineSpacing { get; set; } = 1;

        [DisplayName("Length of the lines (mm)")]
        [ShowWhen(nameof(Kind), MaterialTestKind.Focus)]
        public double LineLength { get; set; } = 20;

        [DisplayName("Feed rate of the lines (mm/min)")]
        [ShowWhen(nameof(Kind), MaterialTestKind.Focus)]
        public int LineFeed { get; set; } = 1500;

        [DisplayName("Power of the lines (%)")]
        [Description("Rather low: this shows best which line is the narrowest and darkest.")]
        [ShowWhen(nameof(Kind), MaterialTestKind.Focus)]
        public double LinePower { get; set; } = 40;

        [DisplayName("Rows: number of feed rates")]
        [Description("One row per feed rate, the lowest at the top.")]
        public int SpeedCount { get; set; } = 5;

        [DisplayName("Feed rate min. (mm/min)")]
        public int SpeedMin { get; set; } = 600;

        [DisplayName("Feed rate max. (mm/min)")]
        public int SpeedMax { get; set; } = 3000;

        [DisplayName("Columns: number of power levels")]
        [Description("One column per power level, the lowest on the left.")]
        [ShowWhen(nameof(Kind), MaterialTestKind.Engrave)]
        public int PowerCount { get; set; } = 5;

        [DisplayName("Power min. (%)")]
        [ShowWhen(nameof(Kind), MaterialTestKind.Engrave)]
        public double PowerMin { get; set; } = 20;

        [DisplayName("Power max. (%)")]
        [ShowWhen(nameof(Kind), MaterialTestKind.Engrave)]
        public double PowerMax { get; set; } = 100;

        [DisplayName("Line spacing of the fill (mm)")]
        [Description("Spacing of the lines in the filled squares, roughly the width of the laser spot.")]
        [ShowWhen(nameof(Kind), MaterialTestKind.Engrave)]
        public double FillInterval { get; set; } = 0.1;

        [DisplayName("Columns: passes from")]
        [Description("Each square is traced this many times, at full power (100 %).")]
        [ShowWhen(nameof(Kind), MaterialTestKind.Cut)]
        public int PassesMin { get; set; } = 1;

        [DisplayName("Passes to")]
        [ShowWhen(nameof(Kind), MaterialTestKind.Cut)]
        public int PassesMax { get; set; } = 5;

        [DisplayName("Size of a field (mm)")]
        public double CellSize { get; set; } = 8;

        [DisplayName("Spacing between fields (mm)")]
        public double Gap { get; set; } = 3;

        [DisplayName("Energy band: from (%)")]
        [Description("Leaves out the corners that are certainly useless. Energy per millimetre = power ÷ feed rate (cutting: passes ÷ feed rate), 0 % is the weakest field of the matrix, 100 % the strongest. Fields outside the band are not lasered. 0 to 100 = all fields.")]
        public double EnergyMin { get; set; }

        [DisplayName("Energy band: to (%)")]
        public double EnergyMax { get; set; } = 100;

        [DisplayName("Add labels")]
        [Description("Engrave the values as digits on rows and columns: the feed rate on the left, the power or the passes at the top.")]
        public bool Labels { get; set; } = true;

        [DisplayName("Digit height (mm)")]
        [ShowWhen(nameof(Labels), true)]
        public double LabelHeight { get; set; } = 3;

        [DisplayName("Labels: feed rate (mm/min)")]
        [ShowWhen(nameof(Labels), true)]
        public int LabelFeed { get; set; } = 1500;

        [DisplayName("Labels: power (%)")]
        [ShowWhen(nameof(Labels), true)]
        public double LabelPower { get; set; } = 40;

        [DisplayName("Material thickness (mm)")]
        [Description("For the focus height; when cutting, the focus moves deeper with each pass. Only for machines with a focus height.")]
        public double MaterialHeight { get; set; } = 3;

        [DisplayName("Position X (mm)")]
        [Description("Lower left corner of the test, relative to the origin.")]
        public double OffsetX { get; set; }

        [DisplayName("Position Y (mm)")]
        public double OffsetY { get; set; }

        private static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions
        {
            WriteIndented = true,
            Converters = { new JsonStringEnumConverter() },
        };

        public string ToJson() => JsonSerializer.Serialize(this, JsonOptions);

        public LaserMaterialTestSettings Clone() => JsonSerializer.Deserialize<LaserMaterialTestSettings>(ToJson(), JsonOptions);

        public void Save(string path)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path)));
            File.WriteAllText(path, ToJson());
        }

        /// <summary>Missing entries get the defaults; an unreadable file yields the defaults.</summary>
        public static LaserMaterialTestSettings LoadOrDefault(string path)
        {
            try
            {
                return File.Exists(path)
                    ? JsonSerializer.Deserialize<LaserMaterialTestSettings>(File.ReadAllText(path), JsonOptions) ?? new LaserMaterialTestSettings()
                    : new LaserMaterialTestSettings();
            }
            catch (Exception ex) when (ex is IOException || ex is JsonException || ex is UnauthorizedAccessException)
            {
                return new LaserMaterialTestSettings();
            }
        }
    }

    /// <summary>
    /// Saved settings of the material test: separate values for each kind (engrave, cut, focus), plus the kind selected last.
    /// </summary>
    public sealed class LaserMaterialTestStore
    {
        public MaterialTestKind Kind { get; set; } = MaterialTestKind.Engrave;

        public LaserMaterialTestSettings Engrave { get; set; } = new LaserMaterialTestSettings { Kind = MaterialTestKind.Engrave };

        public LaserMaterialTestSettings Cut { get; set; } = new LaserMaterialTestSettings { Kind = MaterialTestKind.Cut, SpeedMin = 100, SpeedMax = 500 };

        public LaserMaterialTestSettings Focus { get; set; } = new LaserMaterialTestSettings { Kind = MaterialTestKind.Focus };

        [JsonIgnore]
        public LaserMaterialTestSettings Active => Kind switch { MaterialTestKind.Cut => Cut, MaterialTestKind.Focus => Focus, _ => Engrave };

        private static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions
        {
            WriteIndented = true,
            Converters = { new JsonStringEnumConverter() },
        };

        public string ToJson() => JsonSerializer.Serialize(this, JsonOptions);

        public void Save(string path)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path)));
            File.WriteAllText(path, ToJson());
        }

        /// <summary>
        /// Reads the file. An older file with only one set of settings applies to both kinds so that no input is lost.
        /// </summary>
        public static LaserMaterialTestStore FromJson(string json)
        {
            bool separate;
            using (var doc = JsonDocument.Parse(json))
                separate = doc.RootElement.ValueKind == JsonValueKind.Object
                    && (doc.RootElement.TryGetProperty(nameof(Engrave), out _) || doc.RootElement.TryGetProperty(nameof(Cut), out _));
            LaserMaterialTestStore store;
            if (separate)
            {
                store = JsonSerializer.Deserialize<LaserMaterialTestStore>(json, JsonOptions) ?? new LaserMaterialTestStore();
                store.Engrave ??= new LaserMaterialTestStore().Engrave;
                store.Cut ??= new LaserMaterialTestStore().Cut;
            }
            else
            {
                var old = JsonSerializer.Deserialize<LaserMaterialTestSettings>(json, JsonOptions) ?? new LaserMaterialTestSettings();
                store = new LaserMaterialTestStore { Kind = old.Kind, Engrave = old.Clone(), Cut = old.Clone() };
            }
            store.Focus ??= new LaserMaterialTestStore().Focus;
            store.Focus.Kind = MaterialTestKind.Focus;
            store.Engrave.Kind = MaterialTestKind.Engrave;
            store.Cut.Kind = MaterialTestKind.Cut;
            return store;
        }

        public static LaserMaterialTestStore LoadOrDefault(string path)
        {
            try
            {
                return File.Exists(path) ? FromJson(File.ReadAllText(path)) : new LaserMaterialTestStore();
            }
            catch (Exception ex) when (ex is IOException || ex is JsonException || ex is UnauthorizedAccessException)
            {
                return new LaserMaterialTestStore();
            }
        }
    }

    /// <summary>One field of the test matrix.</summary>
    /// <param name="Energy">Position in the energy band of the matrix: 0 = weakest field, 100 = strongest.</param>
    /// <param name="Enabled">Lies within the set energy band and is lasered.</param>
    /// <param name="FocusOffset">For the focus test, the height above (+) or below (-) the focus; the field is then a horizontal line.</param>
    public sealed record MaterialTestCell(int Row, int Column, int Feed, double Power, int Passes, Bounds2D Bounds, double Energy = 0, bool Enabled = true, double FocusOffset = 0);

    /// <summary>Result: the fields and the jobs in the order in which they run (first the labels, then the fields).</summary>
    public sealed record MaterialTestPlan(IReadOnlyList<MaterialTestCell> Cells, IReadOnlyList<StepOutput> Outputs, IReadOnlyList<Polyline> Labels, Bounds2D Bounds)
    {
        public GCodeFile BuildGCode(MachineProfile profile) => StepOutput.BuildGCode(Outputs, profile);
    }

    /// <summary>
    /// Laser test as a matrix. Engrave: rows feed rate, columns power, filled squares. Cut: rows
    /// feed rate, columns passes, outlines at 100 % power. Every field is a job of its own with its own power.
    /// Focus: identical lines one below the other, each with the laser at a different height.
    /// </summary>
    public static class LaserMaterialTest
    {
        public const int MaxCount = 20;

        public static MaterialTestPlan Plan(LaserMaterialTestSettings s, MachineProfile profile)
        {
            if (s == null) throw new ArgumentNullException(nameof(s));
            if (s.Labels)
            {
                Check(s.LabelHeight > 0, "The digit height must be greater than 0.");
                Check(s.LabelFeed > 0 && s.LabelPower > 0 && s.LabelPower <= 100, "Check feed rate and power of the labels.");
            }
            if (s.Kind == MaterialTestKind.Focus) return PlanFocus(s, profile ?? MachineProfile.Default);
            bool cut = s.Kind == MaterialTestKind.Cut;
            Check(s.SpeedCount >= 1 && s.SpeedCount <= MaxCount, "The number of feed rates must be between 1 and " + MaxCount + ".");
            Check(s.SpeedMin > 0 && s.SpeedMax >= s.SpeedMin, "The feed rate must be greater than 0, and max. at least as large as min.");
            Check(s.CellSize > 0, "The field size must be greater than 0.");
            Check(s.Gap >= 0, "The spacing must not be negative.");
            int columns;
            if (cut)
            {
                Check(s.PassesMin >= 1 && s.PassesMax >= s.PassesMin, "The passes must be at least 1, and “to” at least as large as “from”.");
                columns = s.PassesMax - s.PassesMin + 1;
                Check(columns <= MaxCount, "At most " + MaxCount + " columns.");
            }
            else
            {
                Check(s.PowerCount >= 1 && s.PowerCount <= MaxCount, "The number of power levels must be between 1 and " + MaxCount + ".");
                Check(s.PowerMin > 0 && s.PowerMax >= s.PowerMin && s.PowerMax <= 100, "The power must be between 0 and 100 %, and max. at least as large as min.");
                Check(s.FillInterval > 0 && s.FillInterval <= s.CellSize, "The line spacing must be greater than 0 and smaller than a field.");
                columns = s.PowerCount;
            }
            Check(s.EnergyMin >= 0 && s.EnergyMax <= 100 && s.EnergyMin <= s.EnergyMax, "The energy band must be between 0 and 100 %, “to” at least as large as “from”.");

            var feeds = Enumerable.Range(0, s.SpeedCount).Select(i => (int)Math.Round(Lerp(s.SpeedMin, s.SpeedMax, i, s.SpeedCount))).ToList();
            var powers = Enumerable.Range(0, columns).Select(i => cut ? 100 : Math.Round(Lerp(s.PowerMin, s.PowerMax, i, columns), MidpointRounding.AwayFromZero)).ToList();
            var passes = Enumerable.Range(0, columns).Select(i => cut ? s.PassesMin + i : 1).ToList();
            var rowTexts = feeds.Select(f => f.ToString(CultureInfo.InvariantCulture)).ToList();
            var columnTexts = cut ? passes.Select(p => p.ToString(CultureInfo.InvariantCulture)).ToList() : powers.Select(Format).ToList();

            double h = s.Labels ? s.LabelHeight : 0;
            double rowLabelWidth = s.Labels ? rowTexts.Max(t => StrokeDigits.Width(t, h)) + h * 0.6 : 0;
            double headerHeight = s.Labels ? h * 1.6 : 0;
            double step = s.CellSize + s.Gap;
            double left = s.OffsetX + rowLabelWidth;
            double gridHeight = s.SpeedCount * s.CellSize + (s.SpeedCount - 1) * s.Gap;
            double bottom = s.OffsetY;
            double top = bottom + gridHeight;

            // Row 0 (lowest feed rate) at the top, as in a table.
            var cells = new List<MaterialTestCell>();
            for (int r = 0; r < s.SpeedCount; r++)
            {
                for (int c = 0; c < columns; c++)
                {
                    double x = left + c * step;
                    double y = top - r * step - s.CellSize;
                    cells.Add(new MaterialTestCell(r, c, feeds[r], powers[c], passes[c], new Bounds2D(x, y, x + s.CellSize, y + s.CellSize)));
                }
            }

            // Energy per millimetre, spread logarithmically over 0…100 % of the matrix: twice the power acts like half the feed rate.
            var logs = cells.Select(c => Math.Log((cut ? c.Passes : c.Power) / c.Feed)).ToList();
            double lo = logs.Min(), hi = logs.Max();
            cells = cells.Select((c, i) =>
            {
                double energy = hi - lo < 1e-12 ? 50 : (logs[i] - lo) / (hi - lo) * 100;
                return c with { Energy = energy, Enabled = energy >= s.EnergyMin - 1e-6 && energy <= s.EnergyMax + 1e-6 };
            }).ToList();
            Check(cells.Any(c => c.Enabled), "There is no field in the energy band. Widen the band.");

            var labels = new List<Polyline>();
            if (s.Labels)
            {
                for (int r = 0; r < s.SpeedCount; r++)
                {
                    if (!cells.Any(c => c.Row == r && c.Enabled)) continue;
                    double y = top - r * step - s.CellSize / 2 - h / 2;
                    double w = StrokeDigits.Width(rowTexts[r], h);
                    labels.AddRange(StrokeDigits.Render(rowTexts[r], left - h * 0.6 - w, y, h));
                }
                for (int c = 0; c < columns; c++)
                {
                    if (!cells.Any(x => x.Column == c && x.Enabled)) continue;
                    double w = StrokeDigits.Width(columnTexts[c], h);
                    labels.AddRange(StrokeDigits.Render(columnTexts[c], left + c * step + (s.CellSize - w) / 2, top + h * 0.6, h));
                }
            }

            var squares = cells.Where(c => c.Enabled).Select(c => Square(c.Bounds)).ToList();
            double material = s.MaterialHeight;
            var outputs = new List<StepOutput>();
            if (labels.Count > 0)
            {
                var labelPaths = labels.ToList();
                outputs.Add(SvgPlanner.Laser(labelPaths, squares, 0.1, s.LabelFeed, s.LabelPower,
                    m => LaserJob.Run(m, labelPaths, s.LabelFeed, material, (profile ?? MachineProfile.Default).EngraveConstantPower)));
            }
            foreach (var cell in cells.Where(c => c.Enabled))
            {
                if (cut)
                {
                    var outline = new[] { Square(cell.Bounds) };
                    double thickness = profile?.LaserFocusHeight != null ? Math.Max(0, material) : 0;
                    var focus = SvgPlanner.FocusPasses(outline, cell.Passes, cell.Passes > 1 ? thickness : 0, material);
                    var all = Enumerable.Repeat((IReadOnlyList<Polyline>)outline, cell.Passes).SelectMany(p => p).ToList();
                    outputs.Add(SvgPlanner.Laser(all, squares, 0.1, cell.Feed, 100, m => LaserJob.Run(m, focus, cell.Feed, (profile ?? MachineProfile.Default).CutConstantPower)));
                }
                else
                {
                    var fill = Hatch(cell.Bounds, s.FillInterval);
                    outputs.Add(SvgPlanner.Laser(fill, squares, s.FillInterval, cell.Feed, cell.Power,
                        m => LaserJob.Run(m, fill, cell.Feed, material, (profile ?? MachineProfile.Default).EngraveConstantPower)));
                }
            }

            return Finish(cells, outputs, labels);
        }

        /// <summary>
        /// Horizontal lines one below the other, the highest setting at the top. Labelled are 0 and, from there, as many as fit;
        /// these are longer on the left so that the number clearly belongs to its line.
        /// </summary>
        private static MaterialTestPlan PlanFocus(LaserMaterialTestSettings s, MachineProfile profile)
        {
            const int maxLines = 100;
            Check(profile.CanMoveLaserFocus(), "This machine profile cannot adjust the height of the laser: enter “Focus height above bed” or connect directly to the Snapmaker.");
            Check(s.FocusMin >= SvgPlanner.MinFocusOffset && s.FocusMax <= SvgPlanner.MaxFocusOffset && s.FocusMax > s.FocusMin,
                "The height must be between " + SvgPlanner.MinFocusOffset + " and " + SvgPlanner.MaxFocusOffset + " mm, and “to” greater than “from”.");
            Check(s.FocusStep >= 0.01, "The height step must be at least 0.01 mm.");
            // Counted from 0 so that the current focus height always has a line of its own if it lies within the range.
            int first = (int)Math.Ceiling(s.FocusMin / s.FocusStep - 1e-6), last = (int)Math.Floor(s.FocusMax / s.FocusStep + 1e-6);
            int count = last - first + 1;
            Check(count >= 2 && count <= maxLines, "There must be 2 to " + maxLines + " lines, but the settings give " + Math.Max(0, count) + ". Adjust the height step.");
            Check(s.LineSpacing > 0 && s.LineLength > 0, "Spacing and length of the lines must be greater than 0.");
            Check(s.LineFeed > 0 && s.LinePower > 0 && s.LinePower <= 100, "Check feed rate and power of the lines.");

            double h = s.LabelHeight, tick = s.Labels ? h * 0.8 : 0;
            int every = Math.Max(1, (int)Math.Ceiling(h * 1.4 / s.LineSpacing - 1e-9));
            // If 0 is not within the range, the labels count from the topmost line.
            int anchor = first <= 0 && last >= 0 ? 0 : last;
            bool Labelled(int i) => s.Labels && (i - anchor) % every == 0;
            string Text(int i) => Math.Round(i * s.FocusStep, 2).ToString("0.##", CultureInfo.InvariantCulture);
            var steps = Enumerable.Range(first, count).Reverse().ToList();
            double labelWidth = s.Labels ? steps.Where(Labelled).Max(i => StrokeDigits.Width(Text(i), h)) + h * 0.6 : 0;
            double left = s.OffsetX + labelWidth + tick, bottom = s.OffsetY + (Labelled(first) ? h / 2 : 0);

            var cells = new List<MaterialTestCell>();
            var labels = new List<Polyline>();
            foreach (int i in steps)
            {
                double y = bottom + (i - first) * s.LineSpacing;
                cells.Add(new MaterialTestCell(cells.Count, 0, s.LineFeed, s.LinePower, 1, new Bounds2D(Labelled(i) ? left - tick : left, y, left + s.LineLength, y),
                    FocusOffset: Math.Round(i * s.FocusStep, 4)));
                if (Labelled(i)) labels.AddRange(StrokeDigits.Render(Text(i), s.OffsetX + labelWidth - h * 0.6 - StrokeDigits.Width(Text(i), h), y - h / 2, h));
            }

            var context = cells.Select(c => Line(c.Bounds)).ToList();
            var outputs = new List<StepOutput>();
            void Add(IReadOnlyList<Polyline> paths, int feed, double power, double height) =>
                outputs.Add(SvgPlanner.Laser(paths, context, 0.1, feed, power, m => LaserJob.Run(m, paths, feed, s.MaterialHeight + height, profile.EngraveConstantPower)));
            if (labels.Count > 0) Add(labels.ToList(), s.LabelFeed, s.LabelPower, 0);
            foreach (var cell in cells) Add(new[] { Line(cell.Bounds) }, cell.Feed, cell.Power, cell.FocusOffset);
            return Finish(cells, outputs, labels);
        }

        private static Polyline Line(Bounds2D b) => new Polyline(new List<Point2D> { new Point2D(b.MinX, b.MinY), new Point2D(b.MaxX, b.MinY) });

        private static MaterialTestPlan Finish(List<MaterialTestCell> cells, List<StepOutput> outputs, List<Polyline> labels)
        {
            var bounds = Bounds2D.Empty;
            foreach (var c in cells) bounds = bounds.Include(c.Bounds);
            foreach (var p in labels.SelectMany(l => l.Points)) bounds = bounds.Include(p);
            string origin = bounds.MinX >= -1e-6 && bounds.MinY >= -1e-6 ? "bottom-left" : "center";
            foreach (var o in outputs) o.Origin = origin;
            return new MaterialTestPlan(cells, outputs, labels, bounds);
        }

        /// <summary>Colour of the labels and the fields in the drawing.</summary>
        public const string LabelColor = "#E8C56A", CellColor = "#F08A24";

        /// <summary>
        /// The test as an ordinary drawing: digits as one object made of lines, every field an object of its own, filled (engrave)
        /// or as an outline (cut). Feed rate, power and passes are given for each object, as custom values for a laser step.
        /// The material thickness comes from the drawing.
        /// </summary>
        /// <param name="material">The selected material; the focus test takes feed rate and power from it, even if they change later.</param>
        public static (VectorDrawing Drawing, IReadOnlyList<SvgObjectSetting> Objects) ToDrawing(LaserMaterialTestSettings settings, MachineProfile profile, SvgMaterial material = null)
        {
            settings = WithMaterial(settings, material);
            var plan = PlanWith(settings, profile, 0, 0, settings.MaterialHeight);
            bool cut = settings.Kind == MaterialTestKind.Cut, focus = settings.Kind == MaterialTestKind.Focus;
            var paths = new List<DrawingPath>();
            var objects = new List<SvgObjectSetting>();
            void Add(DrawingPath path, ISvgLaserSection values)
            {
                var o = SvgObjectSetting.Default(path);
                values.OwnValues = !(focus && material != null);
                (o.Work, o.Fill, o.Lines) = (SvgObjectWork.Custom, values as SvgLaserFillSettings, values as SvgLaserLineSettings);
                paths.Add(path);
                objects.Add(o);
            }
            if (plan.Labels.Count > 0)
                Add(new DrawingPath(false, LabelColor, plan.Labels), new SvgLaserLineSettings { Work = SvgLaserWork.Engrave, HatchRest = false, Feed = settings.LabelFeed, Power = settings.LabelPower });
            double spacing = Math.Round(settings.FillInterval / StepPlanner.SpotWidth(profile ?? MachineProfile.Default) * 100, 1);
            foreach (var cell in plan.Cells.Where(c => c.Enabled))
                if (focus) Add(new DrawingPath(false, CellColor, new[] { Line(cell.Bounds) }),
                    new SvgLaserLineSettings { Work = SvgLaserWork.Engrave, HatchRest = false, Feed = cell.Feed, Power = cell.Power, FocusOffset = cell.FocusOffset });
                else Add(new DrawingPath(!cut, CellColor, new[] { Square(cell.Bounds) }), cut
                    ? new SvgLaserLineSettings { Work = SvgLaserWork.Cut, Feed = cell.Feed, Power = 100, Passes = cell.Passes, FocusThrough = true }
                    : new SvgLaserFillSettings { Feed = cell.Feed, Power = cell.Power, HatchSpacing = spacing });
            return (new VectorDrawing(NameOf(settings.Kind), paths), objects);
        }

        /// <summary>For the focus test, lines and digits use the engraving values of the material. The entered ones are left alone.</summary>
        public static LaserMaterialTestSettings WithMaterial(LaserMaterialTestSettings settings, SvgMaterial material)
        {
            if (settings.Kind != MaterialTestKind.Focus || material == null) return settings;
            var s = settings.Clone();
            var (feed, power) = (material.For(SvgLaserWork.Engrave).Feed, material.For(SvgLaserWork.Engrave).Power);
            (s.LineFeed, s.LinePower, s.LabelFeed, s.LabelPower) = (feed, power, feed, power);
            return s;
        }

        /// <summary>Name of the drawing and the file.</summary>
        public static string NameOf(MaterialTestKind kind) => kind switch
        {
            MaterialTestKind.Cut => "MaterialTest_Cut",
            MaterialTestKind.Focus => "FocusTest",
            _ => "MaterialTest_Engrave",
        };

        private static MaterialTestPlan PlanWith(LaserMaterialTestSettings settings, MachineProfile profile, double x, double y, double material)
        {
            var s = settings.Clone();
            (s.OffsetX, s.OffsetY, s.MaterialHeight) = (x, y, material);
            return Plan(s, profile);
        }

        /// <summary>Filled square: horizontal lines in zigzag, the first half a row above the edge.</summary>
        public static IReadOnlyList<Polyline> Hatch(Bounds2D b, double interval)
        {
            var lines = new List<Polyline>();
            bool forward = true;
            for (double y = b.MinY + interval / 2; y < b.MaxY - 1e-9; y += interval)
            {
                var a = new Point2D(b.MinX, y);
                var e = new Point2D(b.MaxX, y);
                lines.Add(new Polyline(forward ? new List<Point2D> { a, e } : new List<Point2D> { e, a }));
                forward = !forward;
            }
            return lines;
        }

        private static Polyline Square(Bounds2D b) => new Polyline(new List<Point2D>
        {
            new Point2D(b.MinX, b.MinY), new Point2D(b.MaxX, b.MinY), new Point2D(b.MaxX, b.MaxY), new Point2D(b.MinX, b.MaxY), new Point2D(b.MinX, b.MinY),
        });

        private static double Lerp(double min, double max, int i, int count) => count == 1 ? min : min + (max - min) * i / (count - 1);

        private static string Format(double value) => Math.Round(value, MidpointRounding.AwayFromZero).ToString("0", CultureInfo.InvariantCulture);

        private static void Check(bool ok, string message)
        {
            if (!ok) throw new ArgumentException(message);
        }
    }

    /// <summary>Simple stroke digits like a seven-segment display, for engraving numbers without a font.</summary>
    public static class StrokeDigits
    {
        // Segments: a top, b top right, c bottom right, d bottom, e bottom left, f top left, g middle.
        private static readonly Dictionary<char, string> Segments = new Dictionary<char, string>
        {
            ['0'] = "abcdef", ['1'] = "bc", ['2'] = "abged", ['3'] = "abgcd", ['4'] = "fgbc",
            ['5'] = "afgcd", ['6'] = "afgedc", ['7'] = "abc", ['8'] = "abcdefg", ['9'] = "abcdfg", ['-'] = "g",
        };

        private const double CharWidth = 0.55;
        private const double Spacing = 0.3;

        public static double Width(string text, double height)
        {
            if (string.IsNullOrEmpty(text)) return 0;
            double w = 0;
            foreach (char ch in text) w += (ch == '.' ? 0.2 : CharWidth) * height + Spacing * height;
            return w - Spacing * height;
        }

        /// <summary>Lines for the text; (x, y) is the lower left corner.</summary>
        public static IReadOnlyList<Polyline> Render(string text, double x, double y, double height)
        {
            var lines = new List<Polyline>();
            double w = CharWidth * height;
            foreach (char ch in text)
            {
                if (ch == '.')
                {
                    double d = height * 0.08;
                    lines.Add(new Polyline(new List<Point2D> { new Point2D(x, y), new Point2D(x + d, y), new Point2D(x + d, y + d), new Point2D(x, y + d), new Point2D(x, y) }));
                    x += 0.2 * height + Spacing * height;
                    continue;
                }
                if (Segments.TryGetValue(ch, out var segs))
                {
                    Point2D P(double fx, double fy) => new Point2D(x + fx * w, y + fy * height);
                    foreach (char seg in segs)
                    {
                        var (a, b) = seg switch
                        {
                            'a' => (P(0, 1), P(1, 1)),
                            'b' => (P(1, 1), P(1, 0.5)),
                            'c' => (P(1, 0.5), P(1, 0)),
                            'd' => (P(1, 0), P(0, 0)),
                            'e' => (P(0, 0), P(0, 0.5)),
                            'f' => (P(0, 0.5), P(0, 1)),
                            _ => (P(0, 0.5), P(1, 0.5)),
                        };
                        lines.Add(new Polyline(new List<Point2D> { a, b }));
                    }
                }
                x += w + Spacing * height;
            }
            return Join(lines);
        }

        /// <summary>Joins segments that connect to each other into one polyline; saves switching on and off.</summary>
        private static IReadOnlyList<Polyline> Join(List<Polyline> segments)
        {
            var result = new List<List<Point2D>>();
            foreach (var s in segments)
            {
                var pts = s.Points.ToList();
                var last = result.Count > 0 ? result[^1] : null;
                if (last != null && Near(last[^1], pts[0])) last.AddRange(pts.Skip(1));
                else if (last != null && Near(last[^1], pts[^1])) { pts.Reverse(); last.AddRange(pts.Skip(1)); }
                else result.Add(pts);
            }
            return result.Select(p => new Polyline(p)).ToList();
        }

        private static bool Near(Point2D a, Point2D b) => Math.Abs(a.X - b.X) < 1e-9 && Math.Abs(a.Y - b.Y) < 1e-9;
    }
}
