using System.Collections.Generic;
using System.ComponentModel;
using System.Text.Json.Serialization;

namespace PCBMiniFactory.Workflow
{
    /// <summary>What the laser does with the material; each material has separate values for it.</summary>
    public enum SvgLaserWork
    {
        [Description("Engrave")]
        Engrave,

        [Description("Cut")]
        Cut,
    }

    /// <summary>A material with its laser values. It is selected under "Artwork and placement".</summary>
    public sealed class SvgMaterial
    {
        /// <summary>Selection without a material: the laser steps use their own values.</summary>
        public const string None = "No material";

        [DisplayName("Name")]
        [Description("Best with the thickness, because the values for cutting depend on it: “Plywood 3 mm”.")]
        public string Name { get; set; } = "New material";

        [DisplayName("Engrave: feed rate (mm/min)")]
        public int EngraveFeed { get; set; } = 1500;

        [DisplayName("Engrave: power (%)")]
        public double EngravePower { get; set; } = 60;

        [DisplayName("Engrave: passes")]
        public int EngravePasses { get; set; } = 1;

        [DisplayName("Cut: feed rate (mm/min)")]
        public int CutFeed { get; set; } = 200;

        [DisplayName("Cut: power (%)")]
        public double CutPower { get; set; } = 100;

        [DisplayName("Cut: passes")]
        [Description("How many times everything is run until the material is cut through.")]
        public int CutPasses { get; set; } = 1;

        [DisplayName("Note")]
        public string Note { get; set; } = "";

        public (int Feed, double Power) For(SvgLaserWork work) => work == SvgLaserWork.Cut ? (CutFeed, CutPower) : (EngraveFeed, EngravePower);

        public int PassesFor(SvgLaserWork work) => work == SvgLaserWork.Cut ? CutPasses : EngravePasses;

        public SvgMaterial Clone() => (SvgMaterial)MemberwiseClone();

        /// <summary>An example to adapt, with the values of the former presets "Engrave" and "Cut".</summary>
        public static List<SvgMaterial> Defaults() => new List<SvgMaterial>
        {
            new SvgMaterial { Name = "Wood", Note = "Example values, check them with the material test" },
        };
    }
}
