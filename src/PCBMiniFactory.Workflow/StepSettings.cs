using System.ComponentModel;

namespace PCBMiniFactory.Workflow
{
    public enum CopperMode
    {
        [Description("Negativ – alles außer Kupfer belichten")]
        ClearAll,

        [Description("Positiv – Kupferflächen belichten")]
        Positive,
    }

    public enum MaskMode
    {
        [Description("Alles außer Pads belichten (UV-Lötstopplack)")]
        AllButOpenings,

        [Description("Nur die Pad-Öffnungen belichten")]
        OpeningsOnly,

        [Description("Vollflächig aushärten, Pads freikratzen (Fräser)")]
        ScrapeOpenings,
    }

    /// <summary>Gemeinsame Einstellungen aller Schritte: Rohling und Lage auf den Passstiften.</summary>
    public sealed class JobSettings
    {
        [DisplayName("Rohling")]
        [Description("Wird beim Öffnen automatisch gewählt: der kleinste, auf den die Platine passt. Die Platine liegt mittig zwischen den Stiften.")]
        public string Blank { get; set; } = "";

        [DisplayName("Platine um 90° drehen")]
        public bool Rotate { get; set; }

        [DisplayName("Versatz auf dem Rohling X (mm)")]
        [Description("Lage der Platinenmitte relativ zur Mitte der Stifte. In der Vorschau per Ziehen verschieben; so lässt sich ein Rohling mehrfach nutzen.")]
        public double OffsetX { get; set; }

        [DisplayName("Versatz auf dem Rohling Y (mm)")]
        public double OffsetY { get; set; }

        [DisplayName("Materialstärke (mm)")]
        [Description("Rohling samt Kupfer, ab der Unterlage. Gilt für alle Schritte auf der Platine: Fokushöhe des Lasers, Bohren, Fräsen und Lackkratzen.")]
        public double MaterialHeight { get; set; } = 1.6;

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
        public CopperMode Mode { get; set; } = CopperMode.ClearAll;

        [DisplayName("Konturbahnen")]
        [Description("Bahnen parallel zur Kontur. Negativ ohne Schraffur: Anzahl × Linienbreite ist die Isolationsbreite um das Kupfer.")]
        public int ContourPasses { get; set; } = 10;

        [DisplayName("Rest schraffieren")]
        [Description("Die Fläche innerhalb der letzten Konturbahn mit parallelen Linien füllen. Aus: nur die Konturbahnen, der Rest bleibt stehen.")]
        public bool HatchRest { get; set; }

        [DisplayName("Schraffurwinkel (°)")]
        [ShowWhen(nameof(HatchRest), true)]
        public double HatchAngle { get; set; } = 0;

        [DisplayName("Linienabstand (%)")]
        [Description("Abstand der Schraffurlinien in Prozent der Linienbreite. Unter 100 % überlappen sie.")]
        [ShowWhen(nameof(HatchRest), true)]
        public double HatchSpacing { get; set; } = 100;

        [DisplayName("Linienbreite (mm)")]
        [Description("Breite der Laserlinie, bestimmt den Abstand der Bahnen.")]
        public double LineWidth { get; set; } = 0.05;

        [DisplayName("Vorschub (mm/min)")]
        public int Feed { get; set; } = 300;

        [DisplayName("Leistung (%)")]
        public double Power { get; set; } = 100;

        public CopperSettings Clone() => (CopperSettings)MemberwiseClone();
    }

    public sealed class MaskSettings
    {
        private const MaskMode Expose1 = MaskMode.AllButOpenings, Expose2 = MaskMode.OpeningsOnly, Scrape = MaskMode.ScrapeOpenings;

        [DisplayName("Verfahren")]
        public MaskMode Mode { get; set; } = MaskMode.AllButOpenings;

        [DisplayName("Konturbahnen")]
        [Description("Bahnen parallel zur Kontur, bevor der Rest schraffiert wird. Mehr Bahnen geben glattere Ränder.")]
        public int ContourPasses { get; set; } = 1;

        [DisplayName("Schraffurwinkel (°)")]
        public double HatchAngle { get; set; } = 0;

        [DisplayName("Linienabstand (%)")]
        [Description("Abstand der Schraffurlinien in Prozent der Linienbreite. Unter 100 % überlappen sie.")]
        public double HatchSpacing { get; set; } = 100;

        [DisplayName("Öffnungen vergrößern (mm)")]
        [Description("Vergrößert die Pad-Öffnungen auf jeder Seite, als Ausgleich für Versatz und Überstrahlung.")]
        public double OpeningGrow { get; set; } = 0.05;

        [DisplayName("Linienbreite (mm)")]
        [Description("Breite der Laserlinie, bestimmt den Abstand der Bahnen.")]
        [ShowWhen(nameof(Mode), Expose1, Expose2)]
        public double LineWidth { get; set; } = 0.05;

        [DisplayName("Vorschub (mm/min)")]
        [ShowWhen(nameof(Mode), Expose1, Expose2)]
        public int Feed { get; set; } = 600;

        [DisplayName("Leistung (%)")]
        [ShowWhen(nameof(Mode), Expose1, Expose2)]
        public double Power { get; set; } = 100;

        [DisplayName("Fräserdurchmesser (mm)")]
        [Description("Wirksame Breite des Gravier- oder Kratzfräsers.")]
        [ShowWhen(nameof(Mode), Scrape)]
        public double ToolDiameter { get; set; } = 0.3;

        [DisplayName("Abtragtiefe (mm)")]
        [Description("Wie tief unter die Oberfläche: Lackschicht, aber möglichst kein Kupfer.")]
        [ShowWhen(nameof(Mode), Scrape)]
        public double Depth { get; set; } = 0.03;


        [DisplayName("Vorschub (mm/min)")]
        [ShowWhen(nameof(Mode), Scrape)]
        public int MillFeed { get; set; } = 200;

        [DisplayName("Eintauchvorschub (mm/min)")]
        [ShowWhen(nameof(Mode), Scrape)]
        public int PlungeFeed { get; set; } = 30;

        [DisplayName("Sicherheitsabstand (mm)")]
        [ShowWhen(nameof(Mode), Scrape)]
        public double TravelHeight { get; set; } = 1;

        public MaskSettings Clone() => (MaskSettings)MemberwiseClone();
    }

    public sealed class SilkSettings
    {
        [DisplayName("Konturbahnen")]
        [Description("Bahnen parallel zur Kontur, bevor der Rest schraffiert wird. Mehr Bahnen geben glattere Ränder.")]
        public int ContourPasses { get; set; } = 1;

        [DisplayName("Schraffurwinkel (°)")]
        public double HatchAngle { get; set; } = 0;

        [DisplayName("Linienabstand (%)")]
        [Description("Abstand der Schraffurlinien in Prozent der Linienbreite. Unter 100 % überlappen sie.")]
        public double HatchSpacing { get; set; } = 100;

        [DisplayName("Linienbreite (mm)")]
        public double LineWidth { get; set; } = 0.05;

        [DisplayName("Vorschub (mm/min)")]
        public int Feed { get; set; } = 600;

        [DisplayName("Leistung (%)")]
        public double Power { get; set; } = 100;

        public SilkSettings Clone() => (SilkSettings)MemberwiseClone();
    }

    /// <summary>Lötpastenschablone: Der Laser schneidet die Öffnungen der Pastenlage aus einer Folie.</summary>
    public sealed class PasteSettings
    {
        [DisplayName("Öffnungen verkleinern (mm)")]
        [Description("Verkleinert jede Öffnung auf jeder Seite, damit nicht zu viel Paste aufgetragen wird. 0: wie in den Gerber-Daten.")]
        public double Shrink { get; set; } = 0.05;

        [DisplayName("Schnittbreite (mm)")]
        [Description("Breite des Laserschnitts. Die Bahn liegt um die halbe Breite innen, damit die Öffnung das richtige Maß hat.")]
        public double Kerf { get; set; } = 0.05;

        [DisplayName("Durchgänge")]
        [Description("Wie oft jede Kontur geschnitten wird, bis die Folie durch ist.")]
        public int Passes { get; set; } = 2;

        [DisplayName("Löcher für die Passstifte")]
        [Description("Schneidet auch die Stiftlöcher in die Folie. Dann liegt die Schablone auf denselben Stiften genau über der Platine.")]
        public bool CutPinHoles { get; set; } = true;

        [DisplayName("Foliendicke (mm)")]
        [Description("Die Folie liegt auf der Unterlage. Daraus ergibt sich die Fokushöhe des Lasers.")]
        public double FoilThickness { get; set; } = 0.1;

        [DisplayName("Vorschub (mm/min)")]
        public int Feed { get; set; } = 300;

        [DisplayName("Leistung (%)")]
        public double Power { get; set; } = 100;

        public PasteSettings Clone() => (PasteSettings)MemberwiseClone();
    }

    public sealed class DrillStepSettings
    {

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

    /// <summary>Löcher für die Passstifte in den Tisch bohren. Hier liegt kein Rohling, gebohrt wird ab der Unterlage.</summary>
    public sealed class TableHoleSettings
    {
        [DisplayName("Höhe über der Unterlage (mm)")]
        [Description("0: direkt in die Unterlage. Mit Opferplatte deren Stärke.")]
        public double MaterialHeight { get; set; }

        [DisplayName("Sicherheitsabstand (mm)")]
        [Description("Höhe über dem Material für Leerfahrten.")]
        public double TravelHeight { get; set; } = 2;

        [DisplayName("Bohrtiefe (mm)")]
        [Description("Wie tief in die Unterlage gebohrt wird.")]
        public double DrillDepth { get; set; } = 8;

        [DisplayName("Eintauchvorschub (mm/min)")]
        public int PlungeFeed { get; set; } = 50;

        [DisplayName("Leerfahrt (mm/min)")]
        public int TravelFeed { get; set; } = 900;

        public TableHoleSettings Clone() => (TableHoleSettings)MemberwiseClone();
    }

    public sealed class OutlineSettings
    {
        [DisplayName("Fräserdurchmesser (mm)")]
        public double ToolDiameter { get; set; } = 1.0;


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
