using System;
using System.ComponentModel;
using System.IO;
using System.Text.Json;

namespace PCBMiniFactory.Machine
{
    public enum FanState
    {
        [Description("off")]
        Off,

        [Description("on")]
        On,
    }

    /// <summary>
    /// Laser values for the calibration grid. The default cuts ordinary paper cleanly (material test of 2026-12-23);
    /// 30 % at 500 mm/min was too faint in places.
    /// </summary>
    public sealed class CrossGridSettings
    {
        [DisplayName("Power (%)")]
        public int Power { get; set; } = 100;

        [DisplayName("Feed rate while lasering (mm/min)")]
        public int Feed { get; set; } = 2000;

        [DisplayName("Travel feed rate (mm/min)")]
        public int TravelFeed { get; set; } = 2000;

        [DisplayName("Paper thickness (mm)")]
        [Description("The laser moves to focus + paper thickness.")]
        public double PaperThickness { get; set; } = 0.2;

        [DisplayName("Enclosure fan")]
        [Description("The air flow moves loose paper. After the grid the fan is off in any case.")]
        public FanState Fan { get; set; } = FanState.Off;

        /// <summary>What is wrong with the values; null if everything is fine.</summary>
        public string Problem() =>
            Power is < 1 or > 100 ? "The power must be between 1 and 100 %."
            : Feed is < 50 or > 6000 ? "The feed rate must be between 50 and 6000 mm/min."
            : TravelFeed is < 50 or > 6000 ? "The travel feed rate must be between 50 and 6000 mm/min."
            : PaperThickness is not (>= 0 and <= 2) ? "The paper thickness must be between 0 and 2 mm."
            : null;

        public static string DefaultPath => MachineLibrary.DataFile("camera-grid.json", "kamera-gitter.json");

        public void Save(string path)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }

        public static CrossGridSettings LoadOrDefault(string path)
        {
            try
            {
                var s = JsonSerializer.Deserialize<CrossGridSettings>(File.ReadAllText(path));
                return s?.Problem() == null && s != null ? s : new CrossGridSettings();
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is JsonException)
            {
                return new CrossGridSettings();
            }
        }
    }
}