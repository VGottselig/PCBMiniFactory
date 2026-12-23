using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace PCBMiniFactory.Workflow
{
    /// <summary>Verfahren eines Schritts.</summary>
    public enum SvgOperation
    {
        /// <summary>Flächen füllen und danach Linien und Konturen, jeder Bereich mit eigenen Werten und abschaltbar.</summary>
        Laser,
        MillEngrave,
        MillPocket,
        MillCut,

        // Frühere Form: zwei Laserschritte. Kommen nur beim Lesen alter Dateien vor und werden dort zu „Laser“.
        LaserFill,
        LaserLines,
    }

    public enum SvgOrigin
    {
        [Description("Linke untere Ecke des Motivs")]
        BottomLeft,

        [Description("Mitte des Motivs")]
        Center,

        [Description("Nullpunkt der SVG-Datei")]
        Document,
    }

    public enum CutSide
    {
        [Description("Auf der Linie")]
        OnLine,

        [Description("Außen um die Fläche")]
        Outside,

        [Description("Innen in der Fläche")]
        Inside,
    }

    /// <summary>Wo das Motiv auf der Maschine liegt und wie dick das Material ist.</summary>
    public sealed class SvgPlacementSettings
    {
        [DisplayName("Bezugspunkt")]
        [Description("Dieser Punkt des Motivs liegt auf dem Versatz unten.")]
        public SvgOrigin Origin { get; set; } = SvgOrigin.BottomLeft;

        [DisplayName("Versatz X (mm)")]
        [Description("In der Vorschau per Ziehen verschieben.")]
        public double OffsetX { get; set; }

        [DisplayName("Versatz Y (mm)")]
        public double OffsetY { get; set; }

        [DisplayName("Größe (%)")]
        [Description("100: wie in der SVG-Datei.")]
        public double Scale { get; set; } = 100;

        [DisplayName("Materialstärke (mm)")]
        [Description("Ab der Unterlage. Daraus ergeben sich die Fokushöhe des Lasers und die Frästiefen.")]
        public double MaterialHeight { get; set; } = 3;

        public SvgPlacementSettings Clone() => (SvgPlacementSettings)MemberwiseClone();
    }

    /// <summary>Gefüllte Flächen gravieren: Konturbahnen, innen wahlweise Schraffur.</summary>
    public sealed class SvgLaserFillSettings : ISvgLaserSection
    {
        /// <summary>Ob dieser Bereich des Laserschritts gefahren wird. Die Werte bleiben auch abgeschaltet erhalten.</summary>
        public bool Enabled { get; set; } = true;

        [DisplayName("Farbe")]
        [Description("Nur Flächen dieser Farbe. „Alle“: jede Füllung.")]
        public string Color { get; set; } = SvgSettings.AllColors;

        [DisplayName("Vorlage")]
        [Description("Vorschub und Leistung aus einer Vorlage. „Eigene Werte“: die Felder unten.")]
        public string Preset { get; set; } = SvgPreset.Custom;

        [DisplayName("Linienbreite (mm)")]
        public double LineWidth { get; set; } = 0.1;

        [DisplayName("Konturbahnen")]
        [Description("So viele Bahnen laufen innen am Rand entlang.")]
        public int ContourPasses { get; set; } = 1;

        [DisplayName("Rest schraffieren")]
        [Description("Ohne: nur die Konturbahnen, innen bleibt die Fläche stehen.")]
        public bool HatchRest { get; set; } = true;

        [DisplayName("Schraffurwinkel (°)")]
        [ShowWhen(nameof(HatchRest), true)]
        public double HatchAngle { get; set; }

        [DisplayName("Linienabstand (% der Breite)")]
        [ShowWhen(nameof(HatchRest), true)]
        public double HatchSpacing { get; set; } = 100;

        [DisplayName("Konstante Leistung")]
        [Description("Aus: Die Leistung folgt der Geschwindigkeit, Ecken und Zeilenenden werden nicht dunkler – besser zum Gravieren. Nur bei Maschinen, die das unterscheiden (z. B. Snapmaker: M3 statt M4).")]
        public bool ConstantPower { get; set; }

        [DisplayName("Durchgänge")]
        public int Passes { get; set; } = 1;

        [DisplayName("Vorschub (mm/min)")]
        [ShowWhen(nameof(Preset), SvgPreset.Custom)]
        public int Feed { get; set; } = 1000;

        [DisplayName("Leistung (%)")]
        [ShowWhen(nameof(Preset), SvgPreset.Custom)]
        public double Power { get; set; } = 100;
    }

    /// <summary>Entlang von Linien und Flächenkonturen lasern: schneiden oder Linien gravieren.</summary>
    public sealed class SvgLaserLineSettings : ISvgLaserSection
    {
        /// <summary>Ob dieser Bereich des Laserschritts gefahren wird. Die Werte bleiben auch abgeschaltet erhalten.</summary>
        public bool Enabled { get; set; } = true;

        [DisplayName("Farbe")]
        [Description("Nur Linien und Flächen dieser Farbe. „Alle“: alles.")]
        public string Color { get; set; } = SvgSettings.AllColors;

        [DisplayName("Vorlage")]
        [Description("Vorschub und Leistung aus einer Vorlage. „Eigene Werte“: die Felder unten.")]
        public string Preset { get; set; } = SvgPreset.Custom;

        [DisplayName("Lage der Bahn")]
        [Description("Außen oder innen: Die Bahn liegt um die halbe Schnittbreite neben geschlossenen Konturen, damit das Teil sein Maß behält. Offene Linien liegen immer auf der Linie.")]
        public CutSide Side { get; set; } = CutSide.OnLine;

        [DisplayName("Schnittbreite (mm)")]
        [ShowWhen(nameof(Side), CutSide.Outside, CutSide.Inside)]
        public double Kerf { get; set; } = 0.1;

        [DisplayName("Durchgänge")]
        [Description("Wie oft alles abgefahren wird, z. B. bis das Material durch ist.")]
        public int Passes { get; set; } = 1;

        [DisplayName("Materialdicke (mm)")]
        [Description("Der Fokus wandert je Durchgang um Materialdicke ÷ Durchgänge tiefer ins Material; der erste Durchgang liegt auf der Oberfläche. 0: Fokus bleibt oben. Wirkt nur mit Fokushöhe im Maschinenprofil oder beim Start aus der App („Laser starten“).")]
        [ShowWhenAbove(nameof(Passes), 1)]
        public double Thickness { get; set; } = 3;

        [DisplayName("Konstante Leistung")]
        [Description("An: immer die volle eingestellte Leistung, gleichmäßig tief – besser zum Schneiden. Nur bei Maschinen, die das unterscheiden (z. B. Snapmaker: M3 statt M4).")]
        public bool ConstantPower { get; set; } = true;

        [DisplayName("Vorschub (mm/min)")]
        [ShowWhen(nameof(Preset), SvgPreset.Custom)]
        public int Feed { get; set; } = 300;

        [DisplayName("Leistung (%)")]
        [ShowWhen(nameof(Preset), SvgPreset.Custom)]
        public double Power { get; set; } = 100;
    }

    /// <summary>Mit dem Fräser auf der Linie gravieren.</summary>
    public sealed class SvgEngraveSettings : ISvgStepSettings
    {
        [DisplayName("Farbe")]
        [Description("Nur Linien und Flächenkonturen dieser Farbe. „Alle“: alles.")]
        public string Color { get; set; } = SvgSettings.AllColors;

        [DisplayName("Vorlage")]
        [Description("Vorschub und Eintauchvorschub aus einer Vorlage. „Eigene Werte“: die Felder unten.")]
        public string Preset { get; set; } = SvgPreset.Custom;

        [DisplayName("Fräserbreite (mm)")]
        [Description("Nur für die Vorschau: so breit wird die Gravur.")]
        public double ToolDiameter { get; set; } = 0.3;

        [DisplayName("Tiefe (mm)")]
        public double Depth { get; set; } = 0.3;

        [DisplayName("Zustellung (mm)")]
        [Description("Tiefe pro Durchgang.")]
        public double DepthPerPass { get; set; } = 0.3;

        [DisplayName("Vorschub (mm/min)")]
        [ShowWhen(nameof(Preset), SvgPreset.Custom)]
        public int Feed { get; set; } = 200;

        [DisplayName("Eintauchvorschub (mm/min)")]
        [ShowWhen(nameof(Preset), SvgPreset.Custom)]
        public int PlungeFeed { get; set; } = 50;

        [DisplayName("Sicherheitsabstand (mm)")]
        public double TravelHeight { get; set; } = 2;
    }

    /// <summary>Gefüllte Flächen als Tasche ausräumen.</summary>
    public sealed class SvgPocketSettings : ISvgStepSettings
    {
        [DisplayName("Farbe")]
        [Description("Nur Flächen dieser Farbe. „Alle“: jede Füllung.")]
        public string Color { get; set; } = SvgSettings.AllColors;

        [DisplayName("Vorlage")]
        [Description("Vorschub und Eintauchvorschub aus einer Vorlage. „Eigene Werte“: die Felder unten.")]
        public string Preset { get; set; } = SvgPreset.Custom;

        [DisplayName("Fräserdurchmesser (mm)")]
        public double ToolDiameter { get; set; } = 2;

        [DisplayName("Tiefe (mm)")]
        public double Depth { get; set; } = 1;

        [DisplayName("Zustellung (mm)")]
        [Description("Tiefe pro Durchgang; jede Lage wird ganz ausgeräumt, bevor es tiefer geht.")]
        public double DepthPerPass { get; set; } = 0.5;

        [DisplayName("Konturbahnen")]
        [Description("So viele Bahnen laufen innen am Rand entlang, der Rest wird schraffiert.")]
        public int ContourPasses { get; set; } = 1;

        [DisplayName("Schraffurwinkel (°)")]
        public double HatchAngle { get; set; }

        [DisplayName("Bahnabstand (% des Durchmessers)")]
        [Description("Unter 100 überlappen die Bahnen, damit keine Stege stehen bleiben.")]
        public double Stepover { get; set; } = 60;

        [DisplayName("Vorschub (mm/min)")]
        [ShowWhen(nameof(Preset), SvgPreset.Custom)]
        public int Feed { get; set; } = 300;

        [DisplayName("Eintauchvorschub (mm/min)")]
        [ShowWhen(nameof(Preset), SvgPreset.Custom)]
        public int PlungeFeed { get; set; } = 50;

        [DisplayName("Sicherheitsabstand (mm)")]
        public double TravelHeight { get; set; } = 2;
    }

    /// <summary>Teile ausschneiden: durch das ganze Material, mit Haltestegen.</summary>
    public sealed class SvgCutSettings : ISvgStepSettings
    {
        [DisplayName("Farbe")]
        [Description("Nur Linien und Flächen dieser Farbe. „Alle“: alles.")]
        public string Color { get; set; } = SvgSettings.AllColors;

        [DisplayName("Vorlage")]
        [Description("Vorschub und Eintauchvorschub aus einer Vorlage. „Eigene Werte“: die Felder unten.")]
        public string Preset { get; set; } = SvgPreset.Custom;

        [DisplayName("Lage der Bahn")]
        [Description("Außen: das Teil behält sein Maß. Innen: das Loch behält sein Maß. Offene Linien liegen immer auf der Linie.")]
        public CutSide Side { get; set; } = CutSide.Outside;

        [DisplayName("Fräserdurchmesser (mm)")]
        public double ToolDiameter { get; set; } = 2;

        [DisplayName("Zustellung (mm)")]
        [Description("Tiefe pro Durchgang.")]
        public double DepthPerPass { get; set; } = 1;

        [DisplayName("Durchfräsen (mm)")]
        [Description("Wie tief unter die Unterseite des Materials gefräst wird.")]
        public double ExtraDepth { get; set; } = 0.2;

        [DisplayName("Haltestege")]
        [Description("Je äußerer Kontur, gleichmäßig verteilt. 0: keine.")]
        public int TabCount { get; set; } = 4;

        [DisplayName("Stegbreite (mm)")]
        public double TabWidth { get; set; } = 3;

        [DisplayName("Stegstärke (mm)")]
        [Description("Materialstärke unter dem Steg.")]
        public double TabHeight { get; set; } = 1;

        [DisplayName("Vorschub (mm/min)")]
        [ShowWhen(nameof(Preset), SvgPreset.Custom)]
        public int Feed { get; set; } = 300;

        [DisplayName("Eintauchvorschub (mm/min)")]
        [ShowWhen(nameof(Preset), SvgPreset.Custom)]
        public int PlungeFeed { get; set; } = 50;

        [DisplayName("Sicherheitsabstand (mm)")]
        public double TravelHeight { get; set; } = 2;
    }

    /// <summary>Gemeinsames aller Schritt-Einstellungen: welche Farbe bearbeitet wird und aus welcher Vorlage die Geschwindigkeiten kommen.</summary>
    public interface ISvgStepSettings
    {
        string Color { get; set; }
        string Preset { get; set; }
    }

    /// <summary>Ein Bereich des Laserschritts, einzeln abschaltbar.</summary>
    public interface ISvgLaserSection : ISvgStepSettings
    {
        bool Enabled { get; set; }
    }

    public enum SvgPresetTool
    {
        [Description("Laser")]
        Laser,

        [Description("Fräser")]
        Mill,
    }

    /// <summary>Eine benannte Kombination aus Vorschub und Leistung, die Schritte statt eigener Werte verwenden können.</summary>
    public sealed class SvgPreset
    {
        public const string Custom = "Eigene Werte";

        [DisplayName("Name")]
        [Description("Unter diesem Namen steht die Vorlage in den Schritten zur Auswahl.")]
        public string Name { get; set; } = "Neue Vorlage";

        [DisplayName("Werkzeug")]
        public SvgPresetTool Tool { get; set; }

        [DisplayName("Vorschub (mm/min)")]
        public int Feed { get; set; } = 1000;

        [DisplayName("Leistung (%)")]
        [ShowWhen(nameof(Tool), SvgPresetTool.Laser)]
        public double Power { get; set; } = 100;

        [DisplayName("Eintauchvorschub (mm/min)")]
        [ShowWhen(nameof(Tool), SvgPresetTool.Mill)]
        public int PlungeFeed { get; set; } = 50;

        [DisplayName("Notiz")]
        [Description("Zum Beispiel Material und Stärke.")]
        public string Note { get; set; } = "";

        public SvgPreset Clone() => (SvgPreset)MemberwiseClone();

        public static List<SvgPreset> Defaults() => new List<SvgPreset>
        {
            new SvgPreset { Name = "Gravieren", Tool = SvgPresetTool.Laser, Feed = 1500, Power = 60, Note = "Holz, Karton, eloxiertes Aluminium" },
            new SvgPreset { Name = "Linien gravieren", Tool = SvgPresetTool.Laser, Feed = 800, Power = 80 },
            new SvgPreset { Name = "Schneiden", Tool = SvgPresetTool.Laser, Feed = 200, Power = 100, Note = "Sperrholz 3 mm mit mehreren Durchgängen" },
            new SvgPreset { Name = "Holz", Tool = SvgPresetTool.Mill, Feed = 400, PlungeFeed = 80 },
            new SvgPreset { Name = "Kunststoff", Tool = SvgPresetTool.Mill, Feed = 300, PlungeFeed = 50 },
        };
    }

    /// <summary>Ein Bearbeitungsschritt: Verfahren und Einstellungen (mit Farbe und Vorlage). Jeder Schritt wird einzeln gespeichert und gestartet.</summary>
    public sealed class SvgStep
    {
        public SvgOperation Operation { get; set; }

        /// <summary>Früher ein Haken je Schritt. Wird nur noch aus alten Dateien gelesen.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public bool? Enabled { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public SvgLaserFillSettings LaserFill { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public SvgLaserLineSettings LaserLines { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public SvgEngraveSettings MillEngrave { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public SvgPocketSettings MillPocket { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public SvgCutSettings MillCut { get; set; }

        /// <summary>
        /// Die Einstellungen des Verfahrens, in der Reihenfolge, in der sie gefahren werden: beim Laser beide Bereiche,
        /// auch abgeschaltete, sonst genau eine. Fehlen sie, werden die Vorgaben angelegt.
        /// </summary>
        [JsonIgnore]
        public IReadOnlyList<ISvgStepSettings> Sections => Operation switch
        {
            // Ein fehlender Linienbereich bleibt aus, damit nichts unerwartet geschnitten wird.
            SvgOperation.Laser => new ISvgStepSettings[] { LaserFill ??= new SvgLaserFillSettings(), LaserLines ??= new SvgLaserLineSettings { Enabled = false } },
            SvgOperation.MillEngrave => new ISvgStepSettings[] { MillEngrave ??= new SvgEngraveSettings() },
            SvgOperation.MillPocket => new ISvgStepSettings[] { MillPocket ??= new SvgPocketSettings() },
            SvgOperation.MillCut => new ISvgStepSettings[] { MillCut ??= new SvgCutSettings() },
            _ => throw new ArgumentOutOfRangeException(nameof(Operation)),
        };

        /// <summary>Was wirklich gefahren wird: ohne abgeschaltete Bereiche.</summary>
        [JsonIgnore]
        public IReadOnlyList<ISvgStepSettings> ActiveSections => Sections.Where(s => s is not ISvgLaserSection { Enabled: false }).ToList();

        [JsonIgnore]
        public SvgPresetTool Tool => Operation == SvgOperation.Laser ? SvgPresetTool.Laser : SvgPresetTool.Mill;

        /// <summary>Alle Verfahren, die es als Schritt gibt.</summary>
        public static IReadOnlyList<SvgOperation> Operations { get; } =
            new[] { SvgOperation.Laser, SvgOperation.MillEngrave, SvgOperation.MillPocket, SvgOperation.MillCut };

        /// <summary>Neuer Schritt mit den Vorgaben; beim Laser ist nur „Flächen füllen“ eingeschaltet.</summary>
        public static SvgStep Create(SvgOperation operation) => new SvgStep { Operation = operation }.Normalize();

        public SvgStep Clone() => JsonSerializer.Deserialize<SvgStep>(JsonSerializer.Serialize(this, SvgSettings.JsonOptions), SvgSettings.JsonOptions).Normalize();

        /// <summary>Nur die Einstellungen des eigenen Verfahrens behalten, leere Vorlage als „Eigene Werte“.</summary>
        internal SvgStep Normalize()
        {
            if (Operation != SvgOperation.Laser) { LaserFill = null; LaserLines = null; }
            if (Operation != SvgOperation.MillEngrave) MillEngrave = null;
            if (Operation != SvgOperation.MillPocket) MillPocket = null;
            if (Operation != SvgOperation.MillCut) MillCut = null;
            Enabled = null;
            foreach (var section in Sections)
            {
                if (string.IsNullOrEmpty(section.Preset)) section.Preset = SvgPreset.Custom;
                if (string.IsNullOrEmpty(section.Color)) section.Color = SvgSettings.AllColors;
            }
            return this;
        }
    }

    /// <summary>
    /// Alle Einstellungen der SVG-App: Lage, die Schritte in ihrer Reihenfolge und die Vorlagen. Alles wird gespeichert.
    /// </summary>
    public sealed class SvgSettings
    {
        public const string AllColors = "Alle";

        internal static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions
        {
            WriteIndented = true,
            Converters = { new JsonStringEnumConverter() },
        };

        public SvgPlacementSettings Placement { get; set; } = new SvgPlacementSettings();

        /// <summary>Schritte in der Reihenfolge, in der sie gefahren werden.</summary>
        public List<SvgStep> Steps { get; set; } = SvgStep.Operations.Select(SvgStep.Create).ToList();

        public List<SvgPreset> Presets { get; set; } = SvgPreset.Defaults();

        // Frühere Form: je Verfahren genau ein Satz Einstellungen und ein Schalter. Wird beim Laden in Schritte übernommen.
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public SvgLaserFillSettings LaserFill { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public SvgLaserLineSettings LaserLines { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public SvgEngraveSettings MillEngrave { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public SvgPocketSettings MillPocket { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public SvgCutSettings MillCut { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public Dictionary<SvgOperation, bool> Enabled { get; set; }

        /// <summary>Beim Laden aus einer früheren Form übernommen; die alte Datei wird dann aufgehoben.</summary>
        [JsonIgnore] public bool WasMigrated { get; private set; }

        /// <summary>Die älteste Form (je Verfahren ein Satz Einstellungen und ein Schalter) als Schritte mit zwei Laserschritten.</summary>
        private static List<SvgStep> OldSteps(SvgSettings old)
        {
            bool IsOn(SvgOperation operation) =>
                old.Enabled != null && old.Enabled.TryGetValue(operation, out bool on) ? on : operation == SvgOperation.LaserFill;
            return new List<SvgStep>
            {
                new SvgStep { Operation = SvgOperation.LaserFill, Enabled = IsOn(SvgOperation.LaserFill), LaserFill = old.LaserFill },
                new SvgStep { Operation = SvgOperation.LaserLines, Enabled = IsOn(SvgOperation.LaserLines), LaserLines = old.LaserLines },
                new SvgStep { Operation = SvgOperation.MillEngrave, MillEngrave = old.MillEngrave },
                new SvgStep { Operation = SvgOperation.MillPocket, MillPocket = old.MillPocket },
                new SvgStep { Operation = SvgOperation.MillCut, MillCut = old.MillCut },
            };
        }

        /// <summary>
        /// Aus „Flächen füllen“ und direkt danach „Linien und Konturen“ wird ein Laserschritt; die Haken werden zu den
        /// Schaltern der Bereiche. Ein einzelner alter Laserschritt wird ein Laserschritt, in dem nur sein Bereich an ist.
        /// </summary>
        private static List<SvgStep> MergeLaserSteps(List<SvgStep> old)
        {
            var steps = new List<SvgStep>();
            for (int i = 0; i < old.Count; i++)
            {
                var step = old[i];
                if (step.Operation is not (SvgOperation.LaserFill or SvgOperation.LaserLines))
                {
                    steps.Add(step);
                    continue;
                }
                var fill = step.Operation == SvgOperation.LaserFill ? step : null;
                var lines = fill == null ? step : i + 1 < old.Count && old[i + 1].Operation == SvgOperation.LaserLines ? old[++i] : null;
                bool fillOn = fill != null && fill.Enabled != false, linesOn = lines != null && lines.Enabled != false;
                // Kein Haken gesetzt: Der Schritt wird jetzt einzeln gewählt, seine Bereiche sollen dann nicht leer sein.
                if (!fillOn && !linesOn) (fillOn, linesOn) = (fill != null, lines != null);
                var merged = new SvgStep
                {
                    Operation = SvgOperation.Laser,
                    LaserFill = fill?.LaserFill ?? new SvgLaserFillSettings(),
                    LaserLines = lines?.LaserLines ?? new SvgLaserLineSettings(),
                };
                merged.LaserFill.Enabled = fillOn;
                merged.LaserLines.Enabled = linesOn;
                steps.Add(merged);
            }
            return steps;
        }

        /// <summary>Vorlage mit diesem Namen für das Werkzeug, oder null.</summary>
        public SvgPreset FindPreset(string name, SvgPresetTool tool) =>
            Presets.FirstOrDefault(p => p.Tool == tool && p.Name == name);

        /// <summary>Einstellungen, die diese Vorlage verwenden, auch in abgeschalteten Bereichen.</summary>
        public IReadOnlyList<ISvgStepSettings> UsersOf(SvgPresetTool tool, string name) =>
            Steps.Where(s => s.Tool == tool).SelectMany(s => s.Sections).Where(s => s.Preset == name).ToList();

        /// <summary>Schritte, die die Vorlage verwenden, folgen dem neuen Namen.</summary>
        public void RenamePreset(SvgPresetTool tool, string oldName, string newName)
        {
            foreach (var section in UsersOf(tool, oldName))
                section.Preset = newName;
        }

        /// <summary>
        /// Schritte, die die Vorlage verwenden, übernehmen ihre Werte als eigene, z. B. bevor sie gelöscht wird
        /// oder das Werkzeug wechselt. So ändert sich an den Schritten nichts.
        /// </summary>
        public void DetachPreset(SvgPreset preset, SvgPresetTool tool, string name)
        {
            foreach (var section in UsersOf(tool, name))
            {
                switch (section)
                {
                    case SvgLaserFillSettings s: s.Feed = preset.Feed; s.Power = preset.Power; break;
                    case SvgLaserLineSettings s: s.Feed = preset.Feed; s.Power = preset.Power; break;
                    case SvgEngraveSettings s: s.Feed = preset.Feed; s.PlungeFeed = preset.PlungeFeed; break;
                    case SvgPocketSettings s: s.Feed = preset.Feed; s.PlungeFeed = preset.PlungeFeed; break;
                    case SvgCutSettings s: s.Feed = preset.Feed; s.PlungeFeed = preset.PlungeFeed; break;
                }
                section.Preset = SvgPreset.Custom;
            }
        }

        /// <summary>Ein Name, den noch keine Vorlage hat: „Name“, sonst „Name 2“, „Name 3“ …</summary>
        public string UniquePresetName(string name, SvgPreset except = null)
        {
            string baseName = string.IsNullOrWhiteSpace(name) || name == SvgPreset.Custom ? "Vorlage" : name.Trim();
            string candidate = baseName;
            for (int i = 2; Presets.Any(p => p != except && p.Name == candidate); i++)
                candidate = baseName + " " + i;
            return candidate;
        }

        public string ToJson() => JsonSerializer.Serialize(this, JsonOptions);

        /// <summary>Unabhängige Kopie für eine Berechnung im Hintergrund.</summary>
        public SvgSettings Clone() => FromJson(ToJson());

        public static SvgSettings FromJson(string json)
        {
            var s = JsonSerializer.Deserialize<SvgSettings>(json, JsonOptions) ?? new SvgSettings();
            bool hasSteps;
            using (var doc = JsonDocument.Parse(json))
                hasSteps = doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty(nameof(Steps), out _);
            s.Placement ??= new SvgPlacementSettings();
            if (!hasSteps || s.Steps == null) s.Steps = OldSteps(s);
            s.Steps = s.Steps.Where(step => step != null && Enum.IsDefined(typeof(SvgOperation), step.Operation)).ToList();
            s.WasMigrated = s.Steps.Any(step => step.Enabled != null || step.Operation is SvgOperation.LaserFill or SvgOperation.LaserLines);
            s.Steps = MergeLaserSteps(s.Steps).Select(step => step.Normalize()).ToList();
            s.Presets = (s.Presets ?? SvgPreset.Defaults()).Where(p => p != null).ToList();
            foreach (var p in s.Presets) { p.Name ??= ""; p.Note ??= ""; }
            s.LaserFill = null;
            s.LaserLines = null;
            s.MillEngrave = null;
            s.MillPocket = null;
            s.MillCut = null;
            s.Enabled = null;
            return s;
        }

        public void Save(string path)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path)));
            File.WriteAllText(path, ToJson());
        }

        /// <summary>Hier liegt die Datei, wie sie vor der Umstellung auf einen Laserschritt war.</summary>
        public static string BackupPath(string path) => Path.ChangeExtension(path, ".vor-laserschritt.json");

        /// <summary>
        /// Lädt die Einstellungen, oder liefert die Vorgaben, wenn die Datei fehlt oder nicht lesbar ist.
        /// Eine Datei in früherer Form wird vor der Übernahme einmal unter <see cref="BackupPath"/> aufgehoben.
        /// </summary>
        public static SvgSettings LoadOrDefault(string path)
        {
            try
            {
                if (!File.Exists(path)) return new SvgSettings();
                var settings = FromJson(File.ReadAllText(path));
                if (settings.WasMigrated && !File.Exists(BackupPath(path)))
                {
                    try { File.Copy(path, BackupPath(path)); }
                    catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
                }
                return settings;
            }
            catch (Exception ex) when (ex is IOException || ex is JsonException || ex is UnauthorizedAccessException)
            {
                return new SvgSettings();
            }
        }
    }
}
