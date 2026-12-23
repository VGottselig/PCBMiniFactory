using System;
using System.ComponentModel;
using System.IO;
using System.Text.Json;

namespace PCBMiniFactory.Machine
{
    public enum FanState
    {
        [Description("aus")]
        Off,

        [Description("an")]
        On,
    }

    /// <summary>
    /// Laserwerte für das Kalibriergitter. Die Vorgabe schneidet normales Papier sauber (Materialtest vom 23.12.2026);
    /// 30 % bei 500 mm/min war stellenweise zu blass.
    /// </summary>
    public sealed class CrossGridSettings
    {
        [DisplayName("Leistung (%)")]
        public int Power { get; set; } = 100;

        [DisplayName("Vorschub beim Lasern (mm/min)")]
        public int Feed { get; set; } = 2000;

        [DisplayName("Leerfahrt (mm/min)")]
        public int TravelFeed { get; set; } = 2000;

        [DisplayName("Papierstärke (mm)")]
        [Description("Der Laser fährt auf Fokus + Papierstärke.")]
        public double PaperThickness { get; set; } = 0.2;

        [DisplayName("Gehäuselüfter")]
        [Description("Der Luftzug bewegt loses Papier. Nach dem Gitter ist der Lüfter in jedem Fall aus.")]
        public FanState Fan { get; set; } = FanState.Off;

        /// <summary>Was an den Werten nicht geht; null, wenn alles passt.</summary>
        public string Problem() =>
            Power is < 1 or > 100 ? "Die Leistung muss zwischen 1 und 100 % liegen."
            : Feed is < 50 or > 6000 ? "Der Vorschub muss zwischen 50 und 6000 mm/min liegen."
            : TravelFeed is < 50 or > 6000 ? "Die Leerfahrt muss zwischen 50 und 6000 mm/min liegen."
            : PaperThickness is not (>= 0 and <= 2) ? "Die Papierstärke muss zwischen 0 und 2 mm liegen."
            : null;

        public static string DefaultPath => Path.Combine(MachineLibrary.DefaultRoot, "kamera-gitter.json");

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