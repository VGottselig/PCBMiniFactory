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
        /// <summary>Flächen und Konturen, jeder Bereich graviert oder schneidet und ist abschaltbar.</summary>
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

        [DisplayName("Material")]
        [Description("Bestimmt Vorschub, Leistung und Durchgänge beim Lasern, getrennt für Gravieren und Schneiden. „Kein Material“: Es gelten die eigenen Werte im Laserschritt.")]
        public string Material { get; set; } = SvgMaterial.None;

        [DisplayName("Materialstärke (mm)")]
        [Description("Ab der Unterlage. Daraus ergeben sich die Fokushöhe des Lasers und die Frästiefen.")]
        public double MaterialHeight { get; set; } = 3;

        public SvgPlacementSettings Clone() => (SvgPlacementSettings)MemberwiseClone();
    }

    /// <summary>Gefüllte Flächen: gravieren (Konturbahnen, innen wahlweise Schraffur) oder am Rand ausschneiden.</summary>
    public sealed class SvgLaserFillSettings : ISvgLaserSection
    {
        /// <summary>Ob dieser Bereich des Laserschritts gefahren wird. Die Werte bleiben auch abgeschaltet erhalten.</summary>
        public bool Enabled { get; set; } = true;

        [DisplayName("Farbe")]
        [Description("Nur Flächen dieser Farbe. „Alle“: jede Füllung.")]
        public string Color { get; set; } = SvgSettings.AllColors;

        [DisplayName("Bearbeitung")]
        [Description("Gravieren: die Fläche füllen. Schneiden: am Rand der Fläche entlang.")]
        public SvgLaserWork Work { get; set; } = SvgLaserWork.Engrave;

        /// <summary>Frühere Auswahl der Werte und frühere Vorlage. Werden nur noch aus alten Dateien gelesen.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string Values { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string Preset { get; set; }

        [DisplayName("Konturbahnen")]
        [Description("So viele Bahnen laufen innen am Rand entlang.")]
        [ShowWhen(nameof(Work), SvgLaserWork.Engrave)]
        public int ContourPasses { get; set; } = 1;

        [DisplayName("Rest schraffieren")]
        [Description("Ohne: nur die Konturbahnen, innen bleibt die Fläche stehen.")]
        [ShowWhen(nameof(Work), SvgLaserWork.Engrave)]
        public bool HatchRest { get; set; } = true;

        [DisplayName("Linienabstand (%)")]
        [Description("Abstand der Schraffurlinien in Prozent der Laserpunkt-Breite aus dem Maschinenprofil. Unter 100 % überlappen sie, darüber bleiben Lücken.")]
        [ShowWhen(nameof(Work), SvgLaserWork.Engrave)]
        [ShowWhen(nameof(HatchRest), true)]
        public double HatchSpacing { get; set; } = 100;

        [DisplayName("Eigene Laserwerte")]
        [Description("Aus: Vorschub, Leistung und Durchgänge kommen aus dem gewählten Material.")]
        public bool OwnValues { get; set; }

        [DisplayName("Durchgänge")]
        [Description("Wie oft alles abgefahren wird, z. B. bis das Material durch ist.")]
        public int Passes { get; set; } = 1;

        [DisplayName("Fokus durch die ganze Materialstärke")]
        [Description("Der Fokus wandert je Durchgang tiefer, bis zur Unterlage. Aus: nur durch die Materialdicke unten.")]
        [ShowWhen(nameof(Work), SvgLaserWork.Cut)]
        public bool FocusThrough { get; set; }

        [DisplayName("Materialdicke (mm)")]
        [Description("Der Fokus wandert je Durchgang um Materialdicke ÷ Durchgänge tiefer ins Material; der erste Durchgang liegt auf der Oberfläche. 0: Fokus bleibt oben. Wirkt nur mit Fokushöhe im Maschinenprofil oder beim Start aus der App („Laser starten“).")]
        [ShowWhen(nameof(Work), SvgLaserWork.Cut)]
        [ShowWhen(nameof(FocusThrough), false)]
        public double Thickness { get; set; } = 3;

        [DisplayName("Vorschub (mm/min)")]
        public int Feed { get; set; } = 1000;

        [DisplayName("Leistung (%)")]
        public double Power { get; set; } = 100;

        [DisplayName("Höhenversatz (mm)")]
        [Description("Der Laser steht um so viel höher (+) oder tiefer (-) als scharf auf der Oberfläche. 0: scharf. Wirkt nur mit Fokushöhe im Maschinenprofil oder beim Start aus der App („Laser starten“).")]
        public double FocusOffset { get; set; }
    }

    /// <summary>Linien, geschlossen oder offen: gravieren (geschlossene wahlweise schraffiert) oder schneiden.</summary>
    public sealed class SvgLaserLineSettings : ISvgLaserSection
    {
        /// <summary>Ob dieser Bereich des Laserschritts gefahren wird. Die Werte bleiben auch abgeschaltet erhalten.</summary>
        public bool Enabled { get; set; } = true;

        [DisplayName("Farbe")]
        [Description("Nur Linien dieser Farbe. „Alle“: jede Linie. Gefüllte Flächen gehören zum Bereich „Flächen“.")]
        public string Color { get; set; } = SvgSettings.AllColors;

        [DisplayName("Bearbeitung")]
        [Description("Schneiden: genau auf der Linie. Gravieren: ebenso, geschlossene Linien lassen sich dabei füllen.")]
        public SvgLaserWork Work { get; set; } = SvgLaserWork.Cut;

        /// <summary>Frühere Auswahl der Werte und frühere Vorlage. Werden nur noch aus alten Dateien gelesen.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string Values { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string Preset { get; set; }

        [DisplayName("Geschlossene Linien schraffieren")]
        [Description("Füllt das Innere geschlossener Linien; liegt eine in der anderen, bleibt die innere frei. Offene Linien werden nachgefahren. Aus: Alle Linien werden nur nachgefahren.")]
        [ShowWhen(nameof(Work), SvgLaserWork.Engrave)]
        public bool HatchRest { get; set; } = true;

        [DisplayName("Konturbahnen")]
        [Description("So viele Bahnen laufen innen am Rand entlang, der Rest wird schraffiert.")]
        [ShowWhen(nameof(Work), SvgLaserWork.Engrave)]
        [ShowWhen(nameof(HatchRest), true)]
        public int ContourPasses { get; set; } = 1;

        [DisplayName("Linienabstand (%)")]
        [Description("Abstand der Schraffurlinien in Prozent der Laserpunkt-Breite aus dem Maschinenprofil. Unter 100 % überlappen sie, darüber bleiben Lücken.")]
        [ShowWhen(nameof(Work), SvgLaserWork.Engrave)]
        [ShowWhen(nameof(HatchRest), true)]
        public double HatchSpacing { get; set; } = 100;

        [DisplayName("Eigene Laserwerte")]
        [Description("Aus: Vorschub, Leistung und Durchgänge kommen aus dem gewählten Material.")]
        public bool OwnValues { get; set; }

        [DisplayName("Durchgänge")]
        [Description("Wie oft alles abgefahren wird, z. B. bis das Material durch ist.")]
        public int Passes { get; set; } = 1;

        [DisplayName("Fokus durch die ganze Materialstärke")]
        [Description("Der Fokus wandert je Durchgang tiefer, bis zur Unterlage. Aus: nur durch die Materialdicke unten.")]
        [ShowWhen(nameof(Work), SvgLaserWork.Cut)]
        public bool FocusThrough { get; set; }

        [DisplayName("Materialdicke (mm)")]
        [Description("Der Fokus wandert je Durchgang um Materialdicke ÷ Durchgänge tiefer ins Material; der erste Durchgang liegt auf der Oberfläche. 0: Fokus bleibt oben. Wirkt nur mit Fokushöhe im Maschinenprofil oder beim Start aus der App („Laser starten“).")]
        [ShowWhen(nameof(Work), SvgLaserWork.Cut)]
        [ShowWhen(nameof(FocusThrough), false)]
        public double Thickness { get; set; } = 3;

        [DisplayName("Vorschub (mm/min)")]
        public int Feed { get; set; } = 300;

        [DisplayName("Leistung (%)")]
        public double Power { get; set; } = 100;

        [DisplayName("Höhenversatz (mm)")]
        [Description("Der Laser steht um so viel höher (+) oder tiefer (-) als scharf auf der Oberfläche. 0: scharf. Wirkt nur mit Fokushöhe im Maschinenprofil oder beim Start aus der App („Laser starten“).")]
        public double FocusOffset { get; set; }
    }

    /// <summary>Mit dem Fräser auf der Linie gravieren.</summary>
    public sealed class SvgEngraveSettings : ISvgMillSection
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
    public sealed class SvgPocketSettings : ISvgMillSection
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

        [DisplayName("Bahnabstand (% des Durchmessers)")]
        [Description("Unter 100 überlappen die Bahnen, damit keine Stege stehen bleiben. Über 100 bleiben Stege.")]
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
    public sealed class SvgCutSettings : ISvgMillSection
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

    /// <summary>Gemeinsames aller Schritt-Einstellungen: welche Farbe bearbeitet wird.</summary>
    public interface ISvgStepSettings
    {
        string Color { get; set; }
    }

    /// <summary>Ein Frässchritt; die Geschwindigkeiten können aus einer Vorlage kommen.</summary>
    public interface ISvgMillSection : ISvgStepSettings
    {
        string Preset { get; set; }
    }

    /// <summary>Ein Bereich des Laserschritts, einzeln abschaltbar.</summary>
    public interface ISvgLaserSection : ISvgStepSettings
    {
        bool Enabled { get; set; }

        /// <summary>Gravieren oder schneiden; danach richten sich auch die Werte aus dem Material.</summary>
        SvgLaserWork Work { get; set; }

        double Thickness { get; set; }

        /// <summary>Der Fokus wandert über die ganze Materialstärke statt über <see cref="Thickness"/>.</summary>
        bool FocusThrough { get; set; }

        /// <summary>Wie viel höher (+) oder tiefer (-) der Laser steht als scharf auf der Oberfläche, in mm.</summary>
        double FocusOffset { get; set; }

        /// <summary>Vorschub, Leistung und Durchgänge von hier, auch wenn ein Material gewählt ist.</summary>
        bool OwnValues { get; set; }

        int Feed { get; set; }
        double Power { get; set; }
        int Passes { get; set; }
        string Values { get; set; }
        string Preset { get; set; }
    }

    public enum SvgPresetTool
    {
        // Nur noch in alten Dateien: Laserwerte stehen jetzt beim Material.
        [Description("Laser")]
        Laser,

        [Description("Fräser")]
        Mill,
    }

    /// <summary>Eine benannte Kombination aus Vorschub und Eintauchvorschub, die Frässchritte statt eigener Werte verwenden können.</summary>
    public sealed class SvgPreset
    {
        public const string Custom = "Eigene Werte";

        [DisplayName("Name")]
        [Description("Unter diesem Namen steht die Vorlage in den Schritten zur Auswahl.")]
        public string Name { get; set; } = "Neue Vorlage";

        public SvgPresetTool Tool { get; set; }

        [DisplayName("Vorschub (mm/min)")]
        public int Feed { get; set; } = 1000;

        /// <summary>Nur bei früheren Laservorlagen.</summary>
        public double Power { get; set; } = 100;

        [DisplayName("Eintauchvorschub (mm/min)")]
        public int PlungeFeed { get; set; } = 50;

        [DisplayName("Notiz")]
        [Description("Zum Beispiel Material und Stärke.")]
        public string Note { get; set; } = "";

        public SvgPreset Clone() => (SvgPreset)MemberwiseClone();

        public static List<SvgPreset> Defaults() => new List<SvgPreset>
        {
            new SvgPreset { Name = "Holz", Tool = SvgPresetTool.Mill, Feed = 400, PlungeFeed = 80 },
            new SvgPreset { Name = "Kunststoff", Tool = SvgPresetTool.Mill, Feed = 300, PlungeFeed = 50 },
        };

        /// <summary>Die früher mitgelieferten Laservorlagen. Unverändert sind sie keine Eingabe des Nutzers.</summary>
        internal static readonly IReadOnlyList<SvgPreset> OldLaserDefaults = new[]
        {
            new SvgPreset { Name = "Gravieren", Tool = SvgPresetTool.Laser, Feed = 1500, Power = 60, Note = "Holz, Karton, eloxiertes Aluminium" },
            new SvgPreset { Name = "Linien gravieren", Tool = SvgPresetTool.Laser, Feed = 800, Power = 80 },
            new SvgPreset { Name = "Schneiden", Tool = SvgPresetTool.Laser, Feed = 200, Power = 100, Note = "Sperrholz 3 mm mit mehreren Durchgängen" },
        };
    }

    /// <summary>Ein Bearbeitungsschritt: Verfahren und Einstellungen (mit Farbe und Vorlage). Jeder Schritt wird einzeln gespeichert und gestartet.</summary>
    public sealed class SvgStep
    {
        public SvgOperation Operation { get; set; }

        /// <summary>Bleibende Nummer; darüber findet ein Laserschritt seine Auswahl in der Datei neben der SVG wieder.</summary>
        public int Id { get; set; }

        /// <summary>Früher ein Haken je Schritt. Wird nur noch aus alten Dateien gelesen.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public bool? Enabled { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public SvgLaserFillSettings LaserFill { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public SvgLaserLineSettings LaserLines { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public SvgEngraveSettings MillEngrave { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public SvgPocketSettings MillPocket { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public SvgCutSettings MillCut { get; set; }

        /// <summary>
        /// Beim Laser: die Bearbeitung der Objekte der offenen Zeichnung (<see cref="SvgObjectFile"/>); was hier fehlt, bekommt den Vorschlag. <see cref="LaserFill"/> und
        /// <see cref="LaserLines"/> liefern dann nur noch die Werte zum Gravieren und Schneiden ohne Material.
        /// Null: Der Schritt ist aus einer früheren Datei, dort galten sie für alle Flächen und Linien (siehe <see cref="SvgObjects.Bind"/>).
        /// </summary>
        [JsonIgnore] public List<SvgObjectSetting> Objects { get; set; }

        /// <summary>
        /// Auswahl, die noch bei keiner SVG liegt: aus der Zeit, als alle Dateien sich eine teilten, oder weil neben der SVG nicht
        /// geschrieben werden konnte. Null: Es gelten noch die Bereiche.
        /// </summary>
        [JsonPropertyName("Objects")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public List<SvgObjectSetting> StoredObjects { get; set; }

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

        /// <summary>Neuer Schritt mit den Vorgaben; beim Laser bekommt jedes Objekt den Vorschlag.</summary>
        public static SvgStep Create(SvgOperation operation) => new SvgStep { Operation = operation, StoredObjects = operation == SvgOperation.Laser ? new List<SvgObjectSetting>() : null }.Normalize();

        public SvgStep Clone()
        {
            var copy = SvgObjects.Copy(this).Normalize();
            (copy.Id, copy.Objects) = (0, SvgObjects.Copy(Objects));
            return copy;
        }

        /// <summary>Nur die Einstellungen des eigenen Verfahrens behalten, leere Vorlage als „Eigene Werte“.</summary>
        internal SvgStep Normalize()
        {
            if (Operation != SvgOperation.Laser) { LaserFill = null; LaserLines = null; StoredObjects = null; }
            StoredObjects?.RemoveAll(o => o == null);
            if (StoredObjects != null) Objects ??= new List<SvgObjectSetting>();
            if (Operation != SvgOperation.MillEngrave) MillEngrave = null;
            if (Operation != SvgOperation.MillPocket) MillPocket = null;
            if (Operation != SvgOperation.MillCut) MillCut = null;
            Enabled = null;
            foreach (var section in Sections)
            {
                if (section is ISvgMillSection mill && string.IsNullOrEmpty(mill.Preset)) mill.Preset = SvgPreset.Custom;
                if (string.IsNullOrEmpty(section.Color)) section.Color = SvgSettings.AllColors;
                if (section is ISvgLaserSection { Values: not null } laser)
                {
                    // Früher stand die Bearbeitung in der Auswahl „Werte“. Gravierte Linien wurden dabei nur nachgefahren.
                    if (Enum.TryParse(laser.Values, out SvgLaserWork work)) laser.Work = work;
                    if (laser is SvgLaserLineSettings { Work: SvgLaserWork.Engrave } lines) lines.HatchRest = false;
                    laser.Values = null;
                }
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

        /// <summary>Vorlagen für Frässchritte.</summary>
        public List<SvgPreset> Presets { get; set; } = SvgPreset.Defaults();

        /// <summary>Materialien mit ihren Laserwerten.</summary>
        public List<SvgMaterial> Materials { get; set; } = SvgMaterial.Defaults();

        /// <summary>Das gewählte Material, oder null ohne Auswahl.</summary>
        [JsonIgnore]
        public SvgMaterial SelectedMaterial => Placement.Material == SvgMaterial.None ? null
            : Materials.FirstOrDefault(m => m.Name == Placement.Material)
                ?? throw new InvalidOperationException("Das Material „" + Placement.Material + "“ gibt es nicht mehr. Bitte unter „Motiv und Lage“ ein anderes wählen.");

        /// <summary>Höchste je vergebene Schrittnummer. Die eines entfernten Schritts kommt nicht wieder, sonst bekäme ein neuer dessen Auswahl.</summary>
        public int LastStepId { get; set; }

        /// <summary>Gibt neuen Laserschritten eine Nummer.</summary>
        internal void NumberSteps()
        {
            var laser = Steps.Where(s => s.Operation == SvgOperation.Laser).ToList();
            LastStepId = laser.Select(s => s.Id).Append(LastStepId).Max();
            foreach (var step in laser.Where(s => s.Id == 0)) step.Id = ++LastStepId;
        }

        /// <summary>Ein Name, den noch kein Material hat.</summary>
        public string UniqueMaterialName(string name, SvgMaterial except = null) =>
            Unique(string.IsNullOrWhiteSpace(name) || name.Trim() == SvgMaterial.None ? "Material" : name.Trim(), n => Materials.Any(m => m != except && m.Name == n));

        /// <summary>Neuer, noch freier Name; die Auswahl folgt ihm.</summary>
        public void RenameMaterial(SvgMaterial material, string oldName)
        {
            material.Name = UniqueMaterialName(material.Name, material);
            if (Placement.Material == oldName) Placement.Material = material.Name;
        }

        /// <summary>Löscht das Material. War es gewählt, gelten wieder die eigenen Werte der Schritte.</summary>
        public void RemoveMaterial(SvgMaterial material)
        {
            Materials.Remove(material);
            if (Placement.Material == material.Name) Placement.Material = SvgMaterial.None;
        }

        private static string Unique(string baseName, Func<string, bool> taken)
        {
            string candidate = baseName;
            for (int i = 2; taken(candidate); i++) candidate = baseName + " " + i;
            return candidate;
        }

        // Frühere Form: je Verfahren genau ein Satz Einstellungen und ein Schalter. Wird beim Laden in Schritte übernommen.
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public SvgLaserFillSettings LaserFill { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public SvgLaserLineSettings LaserLines { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public SvgEngraveSettings MillEngrave { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public SvgPocketSettings MillPocket { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public SvgCutSettings MillCut { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public Dictionary<SvgOperation, bool> Enabled { get; set; }

        /// <summary>Beim Laden aus einer früheren Form übernommen; die alte Datei wird dann aufgehoben.</summary>
        [JsonIgnore] public bool WasMigrated { get; private set; }

        /// <summary>Beim Laden standen noch Laservorlagen statt Materialien darin; die alte Datei wird dann aufgehoben.</summary>
        [JsonIgnore] public bool HadLaserPresets { get; private set; }

        /// <summary>Beim Laden galten die Laserwerte noch für alle Flächen und Linien statt je Objekt; die alte Datei wird dann aufgehoben.</summary>
        [JsonIgnore] public bool HadLaserSections { get; private set; }

        /// <summary>
        /// Laservorlagen werden zu Materialien. Kein Schritt lasert danach anders: Es ist noch kein Material gewählt, und wer eine
        /// Vorlage verwendet hat, bekommt ihre Werte als eigene. Was dabei überschrieben würde, steht im Material „Frühere Werte“.
        /// </summary>
        private void PresetsToMaterials()
        {
            Materials = SvgMaterial.Defaults();
            var laser = Presets.Where(p => p.Tool == SvgPresetTool.Laser).ToList();
            foreach (var p in laser.Where(p => !SvgPreset.OldLaserDefaults.Any(d => (d.Name, d.Feed, d.Power, d.Note) == (p.Name, p.Feed, p.Power, p.Note))))
                Materials.Add(new SvgMaterial { Name = UniqueMaterialName(p.Name), EngraveFeed = p.Feed, EngravePower = p.Power, CutFeed = p.Feed, CutPower = p.Power, Note = p.Note });
            foreach (var step in Steps.Where(s => s.Operation == SvgOperation.Laser))
            {
                var before = (step.LaserFill.Feed, step.LaserFill.Power, step.LaserLines.Feed, step.LaserLines.Power);
                foreach (var section in step.Sections.OfType<ISvgLaserSection>())
                {
                    if (laser.FirstOrDefault(p => p.Name == section.Preset) is not { } preset) continue;
                    (section.Feed, section.Power) = (preset.Feed, preset.Power);
                    if (section is SvgLaserLineSettings lines && preset.Name == "Linien gravieren") (lines.Work, lines.HatchRest) = (SvgLaserWork.Engrave, false);
                }
                if (before != (step.LaserFill.Feed, step.LaserFill.Power, step.LaserLines.Feed, step.LaserLines.Power))
                    Materials.Add(new SvgMaterial
                    {
                        Name = UniqueMaterialName("Frühere Werte"), EngraveFeed = before.Item1, EngravePower = before.Item2, CutFeed = before.Item3, CutPower = before.Item4,
                        EngravePasses = step.LaserFill.Passes, CutPasses = step.LaserLines.Passes,
                        Note = "Eigene Werte eines Laserschritts, der zuletzt eine Vorlage verwendet hat",
                    });
            }
            Presets.RemoveAll(p => p.Tool == SvgPresetTool.Laser);
        }

        /// <summary>
        /// Durchgänge standen früher immer im Schritt. Das gewählte Material bekommt sie von den Bereichen, die seine Werte verwenden;
        /// bei verschiedenen Zahlen gilt die größte. Im Schritt bleiben sie als eigener Wert stehen.
        /// </summary>
        private void PassesToMaterial()
        {
            if (Materials.FirstOrDefault(m => m.Name == Placement.Material) is not { } material) return;
            int Most(SvgLaserWork work) => Steps.SelectMany(s => s.ActiveSections).OfType<ISvgLaserSection>().Where(s => s.Work == work).Select(s => s.Passes).DefaultIfEmpty(1).Max();
            (material.EngravePasses, material.CutPasses) = (Most(SvgLaserWork.Engrave), Most(SvgLaserWork.Cut));
        }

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

        /// <summary>Fräservorlage mit diesem Namen, oder null.</summary>
        public SvgPreset FindPreset(string name) => Presets.FirstOrDefault(p => p.Name == name);

        /// <summary>Frässchritte, die diese Vorlage verwenden.</summary>
        public IReadOnlyList<ISvgMillSection> UsersOf(string name) =>
            Steps.SelectMany(s => s.Sections).OfType<ISvgMillSection>().Where(s => s.Preset == name).ToList();

        /// <summary>Schritte, die die Vorlage verwenden, folgen dem neuen Namen.</summary>
        public void RenamePreset(string oldName, string newName)
        {
            foreach (var section in UsersOf(oldName))
                section.Preset = newName;
        }

        /// <summary>
        /// Schritte, die die Vorlage verwenden, übernehmen ihre Werte als eigene, bevor sie gelöscht wird. So ändert sich an den Schritten nichts.
        /// </summary>
        public void DetachPreset(SvgPreset preset)
        {
            foreach (var section in UsersOf(preset.Name))
            {
                switch (section)
                {
                    case SvgEngraveSettings s: s.Feed = preset.Feed; s.PlungeFeed = preset.PlungeFeed; break;
                    case SvgPocketSettings s: s.Feed = preset.Feed; s.PlungeFeed = preset.PlungeFeed; break;
                    case SvgCutSettings s: s.Feed = preset.Feed; s.PlungeFeed = preset.PlungeFeed; break;
                }
                section.Preset = SvgPreset.Custom;
            }
        }

        /// <summary>Ein Name, den noch keine Vorlage hat: „Name“, sonst „Name 2“, „Name 3“ …</summary>
        public string UniquePresetName(string name, SvgPreset except = null) =>
            Unique(string.IsNullOrWhiteSpace(name) || name == SvgPreset.Custom ? "Vorlage" : name.Trim(), n => Presets.Any(p => p != except && p.Name == n));

        public string ToJson()
        {
            NumberSteps();
            return JsonSerializer.Serialize(this, JsonOptions);
        }

        /// <summary>Unabhängige Kopie für eine Berechnung im Hintergrund.</summary>
        public SvgSettings Clone() => FromJson(ToJson());

        public static SvgSettings FromJson(string json)
        {
            var s = JsonSerializer.Deserialize<SvgSettings>(json, JsonOptions) ?? new SvgSettings();
            bool hasSteps, hasMaterials, hasPasses;
            using (var doc = JsonDocument.Parse(json))
            {
                bool Has(string name) => doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty(name, out _);
                (hasSteps, hasMaterials) = (Has(nameof(Steps)), Has(nameof(Materials)));
                hasPasses = !hasMaterials || doc.RootElement.GetProperty(nameof(Materials)) is not { ValueKind: JsonValueKind.Array } list
                    || list.EnumerateArray().Any(m => m.ValueKind == JsonValueKind.Object && m.TryGetProperty(nameof(SvgMaterial.CutPasses), out _));
            }
            s.Placement ??= new SvgPlacementSettings();
            if (!hasSteps || s.Steps == null) s.Steps = OldSteps(s);
            s.Steps = s.Steps.Where(step => step != null && Enum.IsDefined(typeof(SvgOperation), step.Operation)).ToList();
            s.WasMigrated = s.Steps.Any(step => step.Enabled != null || step.Operation is SvgOperation.LaserFill or SvgOperation.LaserLines);
            s.Steps = MergeLaserSteps(s.Steps).Select(step => step.Normalize()).ToList();
            s.HadLaserSections = s.Steps.Any(step => step.Operation == SvgOperation.Laser && step.StoredObjects == null);
            s.NumberSteps();
            s.Presets = (s.Presets ?? SvgPreset.Defaults()).Where(p => p != null).ToList();
            foreach (var p in s.Presets) { p.Name ??= ""; p.Note ??= ""; }
            if (!hasMaterials) s.PresetsToMaterials();
            s.HadLaserPresets = !hasMaterials;
            foreach (var section in s.Steps.SelectMany(step => step.Sections).OfType<ISvgLaserSection>()) section.Preset = null;
            s.Materials = (s.Materials ?? new List<SvgMaterial>()).Where(m => m != null).ToList();
            foreach (var m in s.Materials) { m.Name ??= ""; m.Note ??= ""; }
            if (string.IsNullOrEmpty(s.Placement.Material)) s.Placement.Material = SvgMaterial.None;
            if (!hasPasses) s.PassesToMaterial();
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

        /// <summary>Hier liegt die Datei, wie sie mit den Laservorlagen war.</summary>
        public static string PresetBackupPath(string path) => Path.ChangeExtension(path, ".vor-materialien.json");

        /// <summary>Hier liegt die Datei, wie sie vor der Einstellung je Objekt war.</summary>
        public static string SectionBackupPath(string path) => Path.ChangeExtension(path, ".vor-objekten.json");

        /// <summary>
        /// Lädt die Einstellungen, oder liefert die Vorgaben, wenn die Datei fehlt oder nicht lesbar ist.
        /// Eine Datei in früherer Form wird vor der Übernahme einmal unter <see cref="BackupPath"/> bzw. <see cref="PresetBackupPath"/> aufgehoben.
        /// </summary>
        public static SvgSettings LoadOrDefault(string path)
        {
            try
            {
                if (!File.Exists(path)) return new SvgSettings();
                var settings = FromJson(File.ReadAllText(path));
                foreach (var (old, backup) in new[] { (settings.WasMigrated, BackupPath(path)), (settings.HadLaserPresets, PresetBackupPath(path)), (settings.HadLaserSections, SectionBackupPath(path)) })
                {
                    if (!old || File.Exists(backup)) continue;
                    try { File.Copy(path, backup); }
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
