using System.Collections.Generic;
using System.ComponentModel;
using System.Text.Json.Serialization;

namespace PCBMiniFactory.Workflow
{
    /// <summary>Was der Laser mit dem Material macht; je Material gibt es dafür eigene Werte.</summary>
    public enum SvgLaserWork
    {
        [Description("Gravieren")]
        Engrave,

        [Description("Schneiden")]
        Cut,
    }

    /// <summary>Ein Material mit seinen Laserwerten. Gewählt wird es unter „Motiv und Lage“.</summary>
    public sealed class SvgMaterial
    {
        /// <summary>Auswahl ohne Material: Die Laserschritte nehmen ihre eigenen Werte.</summary>
        public const string None = "Kein Material";

        [DisplayName("Name")]
        [Description("Am besten mit Stärke, denn die Werte zum Schneiden hängen davon ab: „Sperrholz 3 mm“.")]
        public string Name { get; set; } = "Neues Material";

        [DisplayName("Gravieren: Vorschub (mm/min)")]
        public int EngraveFeed { get; set; } = 1500;

        [DisplayName("Gravieren: Leistung (%)")]
        public double EngravePower { get; set; } = 60;

        [DisplayName("Gravieren: Durchgänge")]
        public int EngravePasses { get; set; } = 1;

        [DisplayName("Schneiden: Vorschub (mm/min)")]
        public int CutFeed { get; set; } = 200;

        [DisplayName("Schneiden: Leistung (%)")]
        public double CutPower { get; set; } = 100;

        [DisplayName("Schneiden: Durchgänge")]
        [Description("Wie oft alles abgefahren wird, bis das Material durch ist.")]
        public int CutPasses { get; set; } = 1;

        [DisplayName("Notiz")]
        public string Note { get; set; } = "";

        public (int Feed, double Power) For(SvgLaserWork work) => work == SvgLaserWork.Cut ? (CutFeed, CutPower) : (EngraveFeed, EngravePower);

        public int PassesFor(SvgLaserWork work) => work == SvgLaserWork.Cut ? CutPasses : EngravePasses;

        public SvgMaterial Clone() => (SvgMaterial)MemberwiseClone();

        /// <summary>Ein Beispiel zum Anpassen, mit den Werten der früheren Vorlagen „Gravieren“ und „Schneiden“.</summary>
        public static List<SvgMaterial> Defaults() => new List<SvgMaterial>
        {
            new SvgMaterial { Name = "Holz", Note = "Beispielwerte, mit dem Materialtest prüfen" },
        };
    }
}
