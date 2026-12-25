using System;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace PCBMiniFactory.Workflow
{
    /// <summary>
    /// All settings of the machining steps. Top and bottom side share the settings
    /// of a method so that both sides are exposed in the same way.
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

        /// <summary>Former check marks per step. Without effect since the selected step applies; the user's input stays in the file.</summary>
        public System.Collections.Generic.Dictionary<string, bool> EnabledSteps { get; set; } = new System.Collections.Generic.Dictionary<string, bool>();

        /// <summary>The settings used by a step of this kind.</summary>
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

        /// <summary>Independent copy, e.g. for a calculation in the background while editing continues.</summary>
        public ProcessSettings Clone() => FromJson(ToJson());

        public static ProcessSettings FromJson(string json) =>
            Normalize(JsonSerializer.Deserialize<ProcessSettings>(Migrate(json), JsonOptions) ?? new ProcessSettings());

        /// <summary>
        /// Older files: the copper method "Isolation" with an isolation width no longer exists. It becomes "Negative"
        /// with as many contour paths without hatch as needed to reach the width – the same result. Without this
        /// conversion the value would be unknown and all settings would be lost when loading.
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
                // Before the option existed, Negative and Positive were always hatched.
                copper["HatchRest"] ??= true;
                return;
            }
            double width = copper["IsolationWidth"]?.GetValue<double>() ?? 0.5;
            double line = Machine.MachineProfile.Default.LaserSpotWidth;
            copper["Mode"] = "ClearAll";
            copper["ContourPasses"] = Math.Max(1, (int)Math.Ceiling(width / Math.Max(line, 1e-6) - 1e-6));
            copper["HatchRest"] = false;
            copper.Remove("IsolationWidth");
        }

        /// <summary>
        /// Every step on the board used to have its own material thickness. Now one applies to all; it comes from
        /// the first step that had one, so that a changed value is not lost.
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

        /// <summary>Loads the settings, or returns the defaults if the file is missing or unreadable.</summary>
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
