using System;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace PCBMiniFactory.Workflow
{
    /// <summary>
    /// Alle Einstellungen der Bearbeitungsschritte. Ober- und Unterseite teilen sich die Einstellungen
    /// eines Verfahrens, damit beide Seiten gleich belichtet werden.
    /// </summary>
    public sealed class ProcessSettings
    {
        private static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions
        {
            WriteIndented = true,
            Converters = { new JsonStringEnumConverter() },
        };

        public JobSettings Job { get; set; } = new JobSettings();
        public TableHoleSettings TableHoles { get; set; } = new TableHoleSettings();
        public BlankDrillSettings BlankHoles { get; set; } = new BlankDrillSettings();
        public CopperSettings Copper { get; set; } = new CopperSettings();
        public MaskSettings Mask { get; set; } = new MaskSettings();
        public SilkSettings Silk { get; set; } = new SilkSettings();
        public DrillStepSettings Drill { get; set; } = new DrillStepSettings();
        public PasteSettings Paste { get; set; } = new PasteSettings();
        public OutlineSettings Outline { get; set; } = new OutlineSettings();

        /// <summary>Frühere Häkchen je Schritt. Ohne Wirkung, seit der gewählte Schritt gilt; die Eingaben des Nutzers bleiben in der Datei erhalten.</summary>
        public System.Collections.Generic.Dictionary<string, bool> EnabledSteps { get; set; } = new System.Collections.Generic.Dictionary<string, bool>();

        /// <summary>Die Einstellungen, die ein Schritt dieser Art verwendet.</summary>
        public object For(StepKind kind) => kind switch
        {
            StepKind.TableHoles => TableHoles,
            StepKind.BlankHoles => BlankHoles,
            StepKind.Copper => Copper,
            StepKind.SolderMask => Mask,
            StepKind.Silk => Silk,
            StepKind.Drill => Drill,
            StepKind.PasteStencil => Paste,
            StepKind.Outline => Outline,
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };

        public string ToJson() => JsonSerializer.Serialize(this, JsonOptions);

        /// <summary>Unabhängige Kopie, z. B. für eine Berechnung im Hintergrund, während weiter bearbeitet wird.</summary>
        public ProcessSettings Clone() => FromJson(ToJson());

        public static ProcessSettings FromJson(string json) =>
            Normalize(JsonSerializer.Deserialize<ProcessSettings>(Migrate(json), JsonOptions) ?? new ProcessSettings());

        /// <summary>
        /// Ältere Dateien: Das Kupferverfahren „Isolation“ mit Isolationsbreite gibt es nicht mehr. Es wird zu „Negativ“
        /// mit so vielen Konturbahnen ohne Schraffur, dass die Breite erreicht wird – das gleiche Ergebnis. Ohne diese
        /// Umstellung wäre der Wert unbekannt und alle Einstellungen gingen beim Laden verloren.
        /// </summary>
        private static string Migrate(string json)
        {
            if (System.Text.Json.Nodes.JsonNode.Parse(json) is not System.Text.Json.Nodes.JsonObject root) return json;
            MigrateCopper(root["Copper"] as System.Text.Json.Nodes.JsonObject);
            MigrateMaterialHeight(root);
            return root.ToJsonString();
        }

        private static void MigrateCopper(System.Text.Json.Nodes.JsonObject copper)
        {
            if (copper == null) return;
            if ((string)copper["Mode"] != "Isolation")
            {
                // Vor der Option wurde bei Negativ und Positiv immer schraffiert.
                copper["HatchRest"] ??= true;
                return;
            }
            double width = copper["IsolationWidth"]?.GetValue<double>() ?? 0.5;
            double line = copper["LineWidth"]?.GetValue<double>() ?? 0.05;
            copper["Mode"] = "ClearAll";
            copper["ContourPasses"] = Math.Max(1, (int)Math.Ceiling(width / Math.Max(line, 1e-6) - 1e-6));
            copper["HatchRest"] = false;
            copper.Remove("IsolationWidth");
        }

        /// <summary>
        /// Früher hatte jeder Schritt auf der Platine seine eigene Materialstärke. Jetzt gilt eine für alle; sie kommt aus
        /// dem ersten Schritt, der eine hatte, damit ein geänderter Wert nicht verloren geht.
        /// </summary>
        private static void MigrateMaterialHeight(System.Text.Json.Nodes.JsonObject root)
        {
            if (root["Job"] is not System.Text.Json.Nodes.JsonObject job)
                root["Job"] = job = new System.Text.Json.Nodes.JsonObject();
            if (job["MaterialHeight"] != null) return;
            foreach (string step in new[] { "Outline", "Drill", "BlankHoles", "Mask" })
            {
                if (root[step]?["MaterialHeight"] is System.Text.Json.Nodes.JsonValue value)
                {
                    job["MaterialHeight"] = value.GetValue<double>();
                    return;
                }
            }
        }

        public void Save(string path)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path)));
            File.WriteAllText(path, ToJson());
        }

        /// <summary>Lädt die Einstellungen, oder liefert die Vorgaben, wenn die Datei fehlt oder nicht lesbar ist.</summary>
        public static ProcessSettings LoadOrDefault(string path)
        {
            try
            {
                return File.Exists(path) ? FromJson(File.ReadAllText(path)) : new ProcessSettings();
            }
            catch (Exception ex) when (ex is IOException || ex is JsonException || ex is UnauthorizedAccessException)
            {
                return new ProcessSettings();
            }
        }

        private static ProcessSettings Normalize(ProcessSettings s)
        {
            s.Job ??= new JobSettings();
            s.TableHoles ??= new TableHoleSettings();
            s.BlankHoles ??= new BlankDrillSettings();
            s.Copper ??= new CopperSettings();
            s.Mask ??= new MaskSettings();
            s.Silk ??= new SilkSettings();
            s.Drill ??= new DrillStepSettings();
            s.Paste ??= new PasteSettings();
            s.Outline ??= new OutlineSettings();
            s.EnabledSteps ??= new System.Collections.Generic.Dictionary<string, bool>();
            return s;
        }
    }
}
