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
        [Description("Gravieren: Vorschub × Leistung, gefüllte Quadrate")]
        Engrave,

        [Description("Schneiden: Vorschub × Durchgänge, volle Leistung, Umrisse")]
        Cut,

        [Description("Fokus: Linien, jede mit dem Laser auf einer anderen Höhe")]
        Focus,
    }

    /// <summary>Einstellungen für einen Lasertest; werden dauerhaft gespeichert.</summary>
    public sealed class LaserMaterialTestSettings
    {
        [DisplayName("Art")]
        public MaterialTestKind Kind { get; set; } = MaterialTestKind.Engrave;

        [DisplayName("Höhe von (mm)")]
        [Description("Abstand zur eingestellten Fokushöhe: − ist näher am Material, + weiter weg, 0 wie jetzt. Nicht unter −5.")]
        [ShowWhen(nameof(Kind), MaterialTestKind.Focus)]
        public double FocusMin { get; set; } = -3;

        [DisplayName("Höhe bis (mm)")]
        [ShowWhen(nameof(Kind), MaterialTestKind.Focus)]
        public double FocusMax { get; set; } = 3;

        [DisplayName("Höhenschritt je Linie (mm)")]
        [ShowWhen(nameof(Kind), MaterialTestKind.Focus)]
        public double FocusStep { get; set; } = 0.25;

        [DisplayName("Abstand der Linien (mm)")]
        [ShowWhen(nameof(Kind), MaterialTestKind.Focus)]
        public double LineSpacing { get; set; } = 1;

        [DisplayName("Länge der Linien (mm)")]
        [ShowWhen(nameof(Kind), MaterialTestKind.Focus)]
        public double LineLength { get; set; } = 20;

        [DisplayName("Vorschub der Linien (mm/min)")]
        [ShowWhen(nameof(Kind), MaterialTestKind.Focus)]
        public int LineFeed { get; set; } = 1500;

        [DisplayName("Leistung der Linien (%)")]
        [Description("Eher wenig: Dann sieht man am besten, welche Linie am schmalsten und dunkelsten ist.")]
        [ShowWhen(nameof(Kind), MaterialTestKind.Focus)]
        public double LinePower { get; set; } = 40;

        [DisplayName("Zeilen: Anzahl Vorschübe")]
        [Description("Eine Zeile je Vorschub, oben der kleinste.")]
        public int SpeedCount { get; set; } = 5;

        [DisplayName("Vorschub min. (mm/min)")]
        public int SpeedMin { get; set; } = 600;

        [DisplayName("Vorschub max. (mm/min)")]
        public int SpeedMax { get; set; } = 3000;

        [DisplayName("Spalten: Anzahl Leistungen")]
        [Description("Eine Spalte je Leistung, links die kleinste.")]
        [ShowWhen(nameof(Kind), MaterialTestKind.Engrave)]
        public int PowerCount { get; set; } = 5;

        [DisplayName("Leistung min. (%)")]
        [ShowWhen(nameof(Kind), MaterialTestKind.Engrave)]
        public double PowerMin { get; set; } = 20;

        [DisplayName("Leistung max. (%)")]
        [ShowWhen(nameof(Kind), MaterialTestKind.Engrave)]
        public double PowerMax { get; set; } = 100;

        [DisplayName("Zeilenabstand der Füllung (mm)")]
        [Description("Abstand der Linien in den gefüllten Quadraten, etwa die Breite des Laserpunkts.")]
        [ShowWhen(nameof(Kind), MaterialTestKind.Engrave)]
        public double FillInterval { get; set; } = 0.1;

        [DisplayName("Spalten: Durchgänge von")]
        [Description("Jedes Quadrat wird so oft umfahren, mit voller Leistung (100 %).")]
        [ShowWhen(nameof(Kind), MaterialTestKind.Cut)]
        public int PassesMin { get; set; } = 1;

        [DisplayName("Durchgänge bis")]
        [ShowWhen(nameof(Kind), MaterialTestKind.Cut)]
        public int PassesMax { get; set; } = 5;

        [DisplayName("Größe eines Felds (mm)")]
        public double CellSize { get; set; } = 8;

        [DisplayName("Abstand zwischen Feldern (mm)")]
        public double Gap { get; set; } = 3;

        [DisplayName("Energieband: von (%)")]
        [Description("Lässt die Ecken weg, die sicher nichts taugen. Energie je Millimeter = Leistung ÷ Vorschub (Schneiden: Durchgänge ÷ Vorschub), 0 % ist das schwächste Feld der Matrix, 100 % das stärkste. Felder außerhalb des Bands werden nicht gelasert. 0 bis 100 = alle Felder.")]
        public double EnergyMin { get; set; }

        [DisplayName("Energieband: bis (%)")]
        public double EnergyMax { get; set; } = 100;

        [DisplayName("Beschriften")]
        [Description("Werte als Ziffern an Zeilen und Spalten gravieren: links der Vorschub, oben die Leistung bzw. die Durchgänge.")]
        public bool Labels { get; set; } = true;

        [DisplayName("Ziffernhöhe (mm)")]
        [ShowWhen(nameof(Labels), true)]
        public double LabelHeight { get; set; } = 3;

        [DisplayName("Beschriftung: Vorschub (mm/min)")]
        [ShowWhen(nameof(Labels), true)]
        public int LabelFeed { get; set; } = 1500;

        [DisplayName("Beschriftung: Leistung (%)")]
        [ShowWhen(nameof(Labels), true)]
        public double LabelPower { get; set; } = 40;

        [DisplayName("Materialstärke (mm)")]
        [Description("Für die Fokushöhe; beim Schneiden wandert der Fokus je Durchgang tiefer. Nur bei Maschinen mit Fokushöhe.")]
        public double MaterialHeight { get; set; } = 3;

        [DisplayName("Lage X (mm)")]
        [Description("Linke untere Ecke des Tests, bezogen auf den Nullpunkt.")]
        public double OffsetX { get; set; }

        [DisplayName("Lage Y (mm)")]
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

        /// <summary>Fehlende Einträge erhalten die Vorgaben; eine unlesbare Datei ergibt die Vorgaben.</summary>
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
    /// Gespeicherte Einstellungen des Materialtests: je Art (Gravieren, Schneiden, Fokus) eigene Werte, dazu die zuletzt gewählte Art.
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
        /// Liest die Datei. Eine ältere Datei mit nur einem Satz Einstellungen gilt für beide Arten, damit keine Eingabe verloren geht.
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

    /// <summary>Ein Feld der Testmatrix.</summary>
    /// <param name="Energy">Lage im Energieband der Matrix: 0 = schwächstes Feld, 100 = stärkstes.</param>
    /// <param name="Enabled">Liegt im eingestellten Energieband und wird gelasert.</param>
    /// <param name="FocusOffset">Beim Fokustest die Höhe über (+) oder unter (-) dem Fokus; das Feld ist dann eine waagerechte Linie.</param>
    public sealed record MaterialTestCell(int Row, int Column, int Feed, double Power, int Passes, Bounds2D Bounds, double Energy = 0, bool Enabled = true, double FocusOffset = 0);

    /// <summary>Ergebnis: die Felder und die Jobs in Fahrreihenfolge (erst Beschriftung, dann die Felder).</summary>
    public sealed record MaterialTestPlan(IReadOnlyList<MaterialTestCell> Cells, IReadOnlyList<StepOutput> Outputs, IReadOnlyList<Polyline> Labels, Bounds2D Bounds)
    {
        public GCodeFile BuildGCode(MachineProfile profile) => StepOutput.BuildGCode(Outputs, profile);
    }

    /// <summary>
    /// Lasertest als Matrix. Gravieren: Zeilen Vorschub, Spalten Leistung, gefüllte Quadrate. Schneiden: Zeilen
    /// Vorschub, Spalten Durchgänge, Umrisse mit 100 % Leistung. Jedes Feld ist ein eigener Job mit eigener Leistung.
    /// Fokus: gleiche Linien untereinander, jede mit dem Laser auf einer anderen Höhe.
    /// </summary>
    public static class LaserMaterialTest
    {
        public const int MaxCount = 20;

        public static MaterialTestPlan Plan(LaserMaterialTestSettings s, MachineProfile profile)
        {
            if (s == null) throw new ArgumentNullException(nameof(s));
            if (s.Labels)
            {
                Check(s.LabelHeight > 0, "Die Ziffernhöhe muss größer als 0 sein.");
                Check(s.LabelFeed > 0 && s.LabelPower > 0 && s.LabelPower <= 100, "Vorschub und Leistung der Beschriftung prüfen.");
            }
            if (s.Kind == MaterialTestKind.Focus) return PlanFocus(s, profile ?? MachineProfile.Default);
            bool cut = s.Kind == MaterialTestKind.Cut;
            Check(s.SpeedCount >= 1 && s.SpeedCount <= MaxCount, "Die Anzahl der Vorschübe muss zwischen 1 und " + MaxCount + " liegen.");
            Check(s.SpeedMin > 0 && s.SpeedMax >= s.SpeedMin, "Der Vorschub muss größer als 0 sein, und max. mindestens so groß wie min.");
            Check(s.CellSize > 0, "Die Feldgröße muss größer als 0 sein.");
            Check(s.Gap >= 0, "Der Abstand darf nicht negativ sein.");
            int columns;
            if (cut)
            {
                Check(s.PassesMin >= 1 && s.PassesMax >= s.PassesMin, "Die Durchgänge müssen mindestens 1 sein, und „bis“ mindestens so groß wie „von“.");
                columns = s.PassesMax - s.PassesMin + 1;
                Check(columns <= MaxCount, "Höchstens " + MaxCount + " Spalten.");
            }
            else
            {
                Check(s.PowerCount >= 1 && s.PowerCount <= MaxCount, "Die Anzahl der Leistungen muss zwischen 1 und " + MaxCount + " liegen.");
                Check(s.PowerMin > 0 && s.PowerMax >= s.PowerMin && s.PowerMax <= 100, "Die Leistung muss zwischen 0 und 100 % liegen, und max. mindestens so groß wie min.");
                Check(s.FillInterval > 0 && s.FillInterval <= s.CellSize, "Der Zeilenabstand muss größer als 0 und kleiner als ein Feld sein.");
                columns = s.PowerCount;
            }
            Check(s.EnergyMin >= 0 && s.EnergyMax <= 100 && s.EnergyMin <= s.EnergyMax, "Das Energieband muss zwischen 0 und 100 % liegen, „bis“ mindestens so groß wie „von“.");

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

            // Zeile 0 (kleinster Vorschub) oben, wie in einer Tabelle.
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

            // Energie je Millimeter, logarithmisch auf 0…100 % der Matrix verteilt: doppelte Leistung wirkt wie halber Vorschub.
            var logs = cells.Select(c => Math.Log((cut ? c.Passes : c.Power) / c.Feed)).ToList();
            double lo = logs.Min(), hi = logs.Max();
            cells = cells.Select((c, i) =>
            {
                double energy = hi - lo < 1e-12 ? 50 : (logs[i] - lo) / (hi - lo) * 100;
                return c with { Energy = energy, Enabled = energy >= s.EnergyMin - 1e-6 && energy <= s.EnergyMax + 1e-6 };
            }).ToList();
            Check(cells.Any(c => c.Enabled), "Im Energieband liegt kein Feld. Band erweitern.");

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
        /// Waagerechte Linien untereinander, die höchste Stellung oben. Beschriftet sind 0 und von dort aus so viele, wie Platz haben;
        /// sie sind links länger, damit die Zahl eindeutig zu ihrer Linie gehört.
        /// </summary>
        private static MaterialTestPlan PlanFocus(LaserMaterialTestSettings s, MachineProfile profile)
        {
            const int maxLines = 100;
            Check(profile.CanMoveLaserFocus(), "Dieses Maschinenprofil kann die Höhe des Lasers nicht verstellen: „Fokushöhe über Unterlage“ eintragen oder direkt mit dem Snapmaker verbinden.");
            Check(s.FocusMin >= SvgPlanner.MinFocusOffset && s.FocusMax <= SvgPlanner.MaxFocusOffset && s.FocusMax > s.FocusMin,
                "Die Höhe muss zwischen " + SvgPlanner.MinFocusOffset + " und " + SvgPlanner.MaxFocusOffset + " mm liegen, und „bis“ größer sein als „von“.");
            Check(s.FocusStep >= 0.01, "Der Höhenschritt muss mindestens 0,01 mm sein.");
            // Von 0 aus gezählt, damit die bisherige Fokushöhe immer eine eigene Linie hat, wenn sie im Bereich liegt.
            int first = (int)Math.Ceiling(s.FocusMin / s.FocusStep - 1e-6), last = (int)Math.Floor(s.FocusMax / s.FocusStep + 1e-6);
            int count = last - first + 1;
            Check(count >= 2 && count <= maxLines, "Es müssen 2 bis " + maxLines + " Linien sein, eingestellt sind " + Math.Max(0, count) + ". Höhenschritt anpassen.");
            Check(s.LineSpacing > 0 && s.LineLength > 0, "Abstand und Länge der Linien müssen größer als 0 sein.");
            Check(s.LineFeed > 0 && s.LinePower > 0 && s.LinePower <= 100, "Vorschub und Leistung der Linien prüfen.");

            double h = s.LabelHeight, tick = s.Labels ? h * 0.8 : 0;
            int every = Math.Max(1, (int)Math.Ceiling(h * 1.4 / s.LineSpacing - 1e-9));
            // Liegt 0 nicht im Bereich, zählt die Beschriftung ab der obersten Linie.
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

        /// <summary>Farbe der Beschriftung und der Felder in der Zeichnung.</summary>
        public const string LabelColor = "#E8C56A", CellColor = "#F08A24";

        /// <summary>
        /// Der Test als gewöhnliche Zeichnung: Ziffern als ein Objekt aus Linien, jedes Feld ein eigenes Objekt, gefüllt (Gravieren)
        /// oder als Umriss (Schneiden). Vorschub, Leistung und Durchgänge stehen je Objekt dabei, als eigene Werte für einen Laserschritt.
        /// Die Materialstärke kommt aus der Zeichnung.
        /// </summary>
        /// <param name="material">Das gewählte Material; daraus nimmt der Fokustest Vorschub und Leistung, auch wenn sie sich später ändern.</param>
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

        /// <summary>Beim Fokustest gelten für Linien und Ziffern die Werte zum Gravieren aus dem Material. Die eingetragenen bleiben unberührt.</summary>
        public static LaserMaterialTestSettings WithMaterial(LaserMaterialTestSettings settings, SvgMaterial material)
        {
            if (settings.Kind != MaterialTestKind.Focus || material == null) return settings;
            var s = settings.Clone();
            var (feed, power) = (material.For(SvgLaserWork.Engrave).Feed, material.For(SvgLaserWork.Engrave).Power);
            (s.LineFeed, s.LinePower, s.LabelFeed, s.LabelPower) = (feed, power, feed, power);
            return s;
        }

        /// <summary>Name der Zeichnung und der Datei.</summary>
        public static string NameOf(MaterialTestKind kind) => kind switch
        {
            MaterialTestKind.Cut => "Materialtest_Schneiden",
            MaterialTestKind.Focus => "Fokustest",
            _ => "Materialtest_Gravieren",
        };

        private static MaterialTestPlan PlanWith(LaserMaterialTestSettings settings, MachineProfile profile, double x, double y, double material)
        {
            var s = settings.Clone();
            (s.OffsetX, s.OffsetY, s.MaterialHeight) = (x, y, material);
            return Plan(s, profile);
        }

        /// <summary>Gefülltes Quadrat: waagerechte Linien im Zickzack, die erste eine halbe Zeile über dem Rand.</summary>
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

    /// <summary>Einfache Strichziffern wie eine Siebensegmentanzeige, zum Gravieren von Zahlen ohne Schriftart.</summary>
    public static class StrokeDigits
    {
        // Segmente: a oben, b rechts oben, c rechts unten, d unten, e links unten, f links oben, g Mitte.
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

        /// <summary>Linien für den Text; (x, y) ist die linke untere Ecke.</summary>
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

        /// <summary>Fügt Segmente, die aneinander anschließen, zu einem Zug zusammen; spart Ein- und Ausschalten.</summary>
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
