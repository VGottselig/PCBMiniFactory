using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace PCBMiniFactory.Workflow
{
    /// <summary>Bearbeitungen einer SVG-Grafik, in der Reihenfolge der Liste.</summary>
    public enum SvgOperation
    {
        LaserFill,
        LaserLines,
        MillEngrave,
        MillPocket,
        MillCut,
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
    public sealed class SvgLaserFillSettings
    {
        [DisplayName("Farbe")]
        [Description("Nur Flächen dieser Farbe. „Alle“: jede Füllung.")]
        public string Color { get; set; } = SvgSettings.AllColors;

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

        [DisplayName("Durchgänge")]
        public int Passes { get; set; } = 1;

        [DisplayName("Vorschub (mm/min)")]
        public int Feed { get; set; } = 1000;

        [DisplayName("Leistung (%)")]
        public double Power { get; set; } = 100;
    }

    /// <summary>Entlang von Linien und Flächenkonturen lasern: schneiden oder Linien gravieren.</summary>
    public sealed class SvgLaserLineSettings
    {
        [DisplayName("Farbe")]
        [Description("Nur Linien und Flächen dieser Farbe. „Alle“: alles.")]
        public string Color { get; set; } = SvgSettings.AllColors;

        [DisplayName("Lage der Bahn")]
        [Description("Außen oder innen: Die Bahn liegt um die halbe Schnittbreite neben geschlossenen Konturen, damit das Teil sein Maß behält. Offene Linien liegen immer auf der Linie.")]
        public CutSide Side { get; set; } = CutSide.OnLine;

        [DisplayName("Schnittbreite (mm)")]
        [ShowWhen(nameof(Side), CutSide.Outside, CutSide.Inside)]
        public double Kerf { get; set; } = 0.1;

        [DisplayName("Durchgänge")]
        [Description("Wie oft alles abgefahren wird, z. B. bis das Material durch ist.")]
        public int Passes { get; set; } = 1;

        [DisplayName("Vorschub (mm/min)")]
        public int Feed { get; set; } = 300;

        [DisplayName("Leistung (%)")]
        public double Power { get; set; } = 100;
    }

    /// <summary>Mit dem Fräser auf der Linie gravieren.</summary>
    public sealed class SvgEngraveSettings
    {
        [DisplayName("Farbe")]
        [Description("Nur Linien und Flächenkonturen dieser Farbe. „Alle“: alles.")]
        public string Color { get; set; } = SvgSettings.AllColors;

        [DisplayName("Fräserbreite (mm)")]
        [Description("Nur für die Vorschau: so breit wird die Gravur.")]
        public double ToolDiameter { get; set; } = 0.3;

        [DisplayName("Tiefe (mm)")]
        public double Depth { get; set; } = 0.3;

        [DisplayName("Zustellung (mm)")]
        [Description("Tiefe pro Durchgang.")]
        public double DepthPerPass { get; set; } = 0.3;

        [DisplayName("Vorschub (mm/min)")]
        public int Feed { get; set; } = 200;

        [DisplayName("Eintauchvorschub (mm/min)")]
        public int PlungeFeed { get; set; } = 50;

        [DisplayName("Sicherheitsabstand (mm)")]
        public double TravelHeight { get; set; } = 2;
    }

    /// <summary>Gefüllte Flächen als Tasche ausräumen.</summary>
    public sealed class SvgPocketSettings
    {
        [DisplayName("Farbe")]
        [Description("Nur Flächen dieser Farbe. „Alle“: jede Füllung.")]
        public string Color { get; set; } = SvgSettings.AllColors;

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
        public int Feed { get; set; } = 300;

        [DisplayName("Eintauchvorschub (mm/min)")]
        public int PlungeFeed { get; set; } = 50;

        [DisplayName("Sicherheitsabstand (mm)")]
        public double TravelHeight { get; set; } = 2;
    }

    /// <summary>Teile ausschneiden: durch das ganze Material, mit Haltestegen.</summary>
    public sealed class SvgCutSettings
    {
        [DisplayName("Farbe")]
        [Description("Nur Linien und Flächen dieser Farbe. „Alle“: alles.")]
        public string Color { get; set; } = SvgSettings.AllColors;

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
        public int Feed { get; set; } = 300;

        [DisplayName("Eintauchvorschub (mm/min)")]
        public int PlungeFeed { get; set; } = 50;

        [DisplayName("Sicherheitsabstand (mm)")]
        public double TravelHeight { get; set; } = 2;
    }

    /// <summary>Alle Einstellungen der SVG-App. Alles wird gespeichert, auch welche Bearbeitungen aktiv sind.</summary>
    public sealed class SvgSettings
    {
        public const string AllColors = "Alle";

        private static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions
        {
            WriteIndented = true,
            Converters = { new JsonStringEnumConverter() },
        };

        public SvgPlacementSettings Placement { get; set; } = new SvgPlacementSettings();
        public SvgLaserFillSettings LaserFill { get; set; } = new SvgLaserFillSettings();
        public SvgLaserLineSettings LaserLines { get; set; } = new SvgLaserLineSettings();
        public SvgEngraveSettings MillEngrave { get; set; } = new SvgEngraveSettings();
        public SvgPocketSettings MillPocket { get; set; } = new SvgPocketSettings();
        public SvgCutSettings MillCut { get; set; } = new SvgCutSettings();

        /// <summary>Aktive Bearbeitungen. Fehlt ein Eintrag, ist nur „Laser: Flächen füllen“ aktiv.</summary>
        public Dictionary<SvgOperation, bool> Enabled { get; set; } = new Dictionary<SvgOperation, bool>();

        public bool IsEnabled(SvgOperation operation) =>
            Enabled.TryGetValue(operation, out bool on) ? on : operation == SvgOperation.LaserFill;

        public object For(SvgOperation operation) => operation switch
        {
            SvgOperation.LaserFill => LaserFill,
            SvgOperation.LaserLines => LaserLines,
            SvgOperation.MillEngrave => MillEngrave,
            SvgOperation.MillPocket => MillPocket,
            SvgOperation.MillCut => MillCut,
            _ => throw new ArgumentOutOfRangeException(nameof(operation)),
        };

        public string ToJson() => JsonSerializer.Serialize(this, JsonOptions);

        /// <summary>Unabhängige Kopie für eine Berechnung im Hintergrund.</summary>
        public SvgSettings Clone() => FromJson(ToJson());

        public static SvgSettings FromJson(string json)
        {
            var s = JsonSerializer.Deserialize<SvgSettings>(json, JsonOptions) ?? new SvgSettings();
            s.Placement ??= new SvgPlacementSettings();
            s.LaserFill ??= new SvgLaserFillSettings();
            s.LaserLines ??= new SvgLaserLineSettings();
            s.MillEngrave ??= new SvgEngraveSettings();
            s.MillPocket ??= new SvgPocketSettings();
            s.MillCut ??= new SvgCutSettings();
            s.Enabled ??= new Dictionary<SvgOperation, bool>();
            return s;
        }

        public void Save(string path)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path)));
            File.WriteAllText(path, ToJson());
        }

        /// <summary>Lädt die Einstellungen, oder liefert die Vorgaben, wenn die Datei fehlt oder nicht lesbar ist.</summary>
        public static SvgSettings LoadOrDefault(string path)
        {
            try
            {
                return File.Exists(path) ? FromJson(File.ReadAllText(path)) : new SvgSettings();
            }
            catch (Exception ex) when (ex is IOException || ex is JsonException || ex is UnauthorizedAccessException)
            {
                return new SvgSettings();
            }
        }
    }
}
