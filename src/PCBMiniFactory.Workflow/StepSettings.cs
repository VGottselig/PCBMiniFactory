using System.ComponentModel;

namespace PCBMiniFactory.Workflow
{
    public enum CopperMode
    {
        [Description("Negativ – Isolationsbahnen um das Kupfer")]
        Isolation,

        [Description("Negativ – alles außer Kupfer")]
        ClearAll,

        [Description("Positiv – Kupferflächen")]
        Positive,
    }

    public enum MaskMode
    {
        [Description("Alles außer Pads (UV-Lötstopplack)")]
        AllButOpenings,

        [Description("Nur die Pad-Öffnungen")]
        OpeningsOnly,
    }

    /// <summary>Gemeinsame Einstellungen aller Schritte: Rohling und Lage auf den Passstiften.</summary>
    public sealed class JobSettings
    {
        [DisplayName("Rohling")]
        [Description("Wird beim Öffnen automatisch gewählt: der kleinste, auf den die Platine passt. Die Platine liegt mittig zwischen den Stiften.")]
        public string Blank { get; set; } = "";

        [DisplayName("Platine um 90° drehen")]
        public bool Rotate { get; set; }

        public JobSettings Clone() => (JobSettings)MemberwiseClone();
    }

    /// <summary>Löcher für die Passstifte in einen Rohling bohren, an einer freien Stelle des Tischs.</summary>
    public sealed class BlankDrillSettings
    {
        [DisplayName("Lage zum Vorbohren X (mm)")]
        [Description("Mitte des Rohlings beim Vorbohren, relativ zur Mitte der Stifte. Dort muss er frei von den Stiften liegen; ausrichten und festklemmen. Es kommt nur auf den Lochabstand an, die Löcher dürfen etwas aus der Mitte liegen.")]
        public double OffsetX { get; set; } = -85;

        [DisplayName("Lage zum Vorbohren Y (mm)")]
        public double OffsetY { get; set; }

        [DisplayName("Materialstärke (mm)")]
        public double MaterialHeight { get; set; } = 1.6;

        [DisplayName("Sicherheitsabstand (mm)")]
        public double TravelHeight { get; set; } = 2;

        [DisplayName("Durchbohren (mm)")]
        [Description("Wie tief unter die Unterseite des Materials gebohrt wird. Eine Opferplatte unterlegen.")]
        public double DrillDepth { get; set; } = 1;

        [DisplayName("Eintauchvorschub (mm/min)")]
        public int PlungeFeed { get; set; } = 50;

        [DisplayName("Leerfahrt (mm/min)")]
        public int TravelFeed { get; set; } = 900;

        public BlankDrillSettings Clone() => (BlankDrillSettings)MemberwiseClone();
    }
    public sealed class CopperSettings
    {
        [DisplayName("Verfahren")]
        public CopperMode Mode { get; set; } = CopperMode.Isolation;

        [DisplayName("Linienbreite (mm)")]
        [Description("Breite der Laserlinie, bestimmt den Abstand der Bahnen.")]
        public double LineWidth { get; set; } = 0.05;

        [DisplayName("Isolationsbreite (mm)")]
        [Description("Nur bei Isolationsbahnen: wie weit um das Kupfer belichtet wird.")]
        public double IsolationWidth { get; set; } = 0.5;

        [DisplayName("Vorschub (mm/min)")]
        public int Feed { get; set; } = 300;

        [DisplayName("Leistung (%)")]
        public double Power { get; set; } = 100;

        public CopperSettings Clone() => (CopperSettings)MemberwiseClone();
    }

    public sealed class MaskSettings
    {
        [DisplayName("Belichten")]
        public MaskMode Mode { get; set; } = MaskMode.AllButOpenings;

        [DisplayName("Linienbreite (mm)")]
        public double LineWidth { get; set; } = 0.05;

        [DisplayName("Öffnungen vergrößern (mm)")]
        [Description("Vergrößert die Pad-Öffnungen auf jeder Seite, als Ausgleich für Versatz und Überstrahlung.")]
        public double OpeningGrow { get; set; } = 0.05;

        [DisplayName("Vorschub (mm/min)")]
        public int Feed { get; set; } = 600;

        [DisplayName("Leistung (%)")]
        public double Power { get; set; } = 100;

        public MaskSettings Clone() => (MaskSettings)MemberwiseClone();
    }

    public sealed class SilkSettings
    {
        [DisplayName("Linienbreite (mm)")]
        public double LineWidth { get; set; } = 0.05;

        [DisplayName("Vorschub (mm/min)")]
        public int Feed { get; set; } = 600;

        [DisplayName("Leistung (%)")]
        public double Power { get; set; } = 100;

        public SilkSettings Clone() => (SilkSettings)MemberwiseClone();
    }

    public sealed class DrillStepSettings
    {
        [DisplayName("Materialstärke (mm)")]
        public double MaterialHeight { get; set; } = 1.6;

        [DisplayName("Sicherheitsabstand (mm)")]
        [Description("Höhe über dem Material für Leerfahrten.")]
        public double TravelHeight { get; set; } = 2;

        [DisplayName("Durchbohren (mm)")]
        [Description("Wie tief unter die Unterseite des Materials gebohrt wird.")]
        public double DrillDepth { get; set; } = 1;

        [DisplayName("Eintauchvorschub (mm/min)")]
        public int PlungeFeed { get; set; } = 50;

        [DisplayName("Leerfahrt (mm/min)")]
        public int TravelFeed { get; set; } = 900;

        public DrillStepSettings Clone() => (DrillStepSettings)MemberwiseClone();
    }

    public sealed class OutlineSettings
    {
        [DisplayName("Fräserdurchmesser (mm)")]
        public double ToolDiameter { get; set; } = 1.0;

        [DisplayName("Materialstärke (mm)")]
        public double MaterialHeight { get; set; } = 1.6;

        [DisplayName("Zustellung (mm)")]
        [Description("Tiefe pro Durchgang.")]
        public double DepthPerPass { get; set; } = 0.4;

        [DisplayName("Durchfräsen (mm)")]
        [Description("Wie tief unter die Unterseite des Materials gefräst wird.")]
        public double ExtraDepth { get; set; } = 0.2;

        [DisplayName("Haltestege")]
        [Description("Sollbruchstellen an der Außenkontur, gleichmäßig verteilt. Die Platine bleibt im Rohling hängen und wird danach herausgebrochen. 0: keine.")]
        public int TabCount { get; set; } = 4;

        [DisplayName("Stegbreite (mm)")]
        [Description("Breite des Materials, das am Steg stehen bleibt.")]
        public double TabWidth { get; set; } = 1.5;

        [DisplayName("Stegstärke (mm)")]
        [Description("Materialstärke unter dem Steg. Dünn lässt sich leicht brechen; die volle Materialstärke ergibt einen festen Steg.")]
        public double TabHeight { get; set; } = 0.5;

        [DisplayName("Vorschub (mm/min)")]
        public int Feed { get; set; } = 120;

        [DisplayName("Eintauchvorschub (mm/min)")]
        public int PlungeFeed { get; set; } = 50;

        [DisplayName("Sicherheitsabstand (mm)")]
        public double TravelHeight { get; set; } = 2;

        [DisplayName("Leerfahrt (mm/min)")]
        public int TravelFeed { get; set; } = 900;

        public OutlineSettings Clone() => (OutlineSettings)MemberwiseClone();
    }
}
