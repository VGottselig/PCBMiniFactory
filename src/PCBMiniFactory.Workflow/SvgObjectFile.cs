using PCBMiniFactory.Core;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace PCBMiniFactory.Workflow
{
    /// <summary>
    /// The processing of the objects of an SVG file, saved in a separate file next to it ("drawing.svg.pcbmini.json").
    /// This way every SVG has its own choices, even after moving to another computer.
    /// </summary>
    public sealed class SvgObjectFile
    {
        /// <summary>The choices per laser step, assigned via <see cref="SvgStep.Id"/>.</summary>
        public Dictionary<int, List<SvgObjectSetting>> LaserSteps { get; set; } = new Dictionary<int, List<SvgObjectSetting>>();

        public static string PathFor(string svgPath) => svgPath + ".pcbmini.json";

        /// <summary>Null if there are no choices for this SVG yet.</summary>
        /// <exception cref="JsonException">The file is damaged.</exception>
        public static SvgObjectFile Load(string svgPath)
        {
            string path = PathFor(svgPath);
            if (!File.Exists(path)) return null;
            var file = JsonSerializer.Deserialize<SvgObjectFile>(File.ReadAllText(path), SvgSettings.JsonOptions) ?? new SvgObjectFile();
            file.LaserSteps = (file.LaserSteps ?? new Dictionary<int, List<SvgObjectSetting>>())
                .ToDictionary(p => p.Key, p => (p.Value ?? new List<SvgObjectSetting>()).Where(o => o != null).ToList());
            return file;
        }

        /// <summary>
        /// Writes the current choices next to the SVG. If everything is at the suggestion, no new file is created.
        /// Entries for steps that do not exist here are kept.
        /// </summary>
        public void Save(string svgPath, SvgSettings settings)
        {
            settings.NumberSteps();
            foreach (var step in LaserStepsOf(settings).Where(s => s.Objects != null)) LaserSteps[step.Id] = step.Objects;
            string path = PathFor(svgPath);
            bool exists = File.Exists(path);
            if (!exists && LaserSteps.Values.All(o => o.Count == 0)) return;
            string json = JsonSerializer.Serialize(this, SvgSettings.JsonOptions);
            if (exists && File.ReadAllText(path) == json) return;
            // First write it completely next to the old one so that an interruption does not damage the old file.
            File.WriteAllText(path + ".tmp", json);
            File.Move(path + ".tmp", path, overwrite: true);
        }

        /// <summary>
        /// Switches the steps to another drawing. Without a file of its own it gets whatever used to be shared in the settings
        /// and matches its objects; that moves over to it. Everything else gets the suggestion.
        /// </summary>
        /// <param name="file">The file next to the SVG, or null.</param>
        public static void Open(SvgObjectFile file, VectorDrawing drawing, SvgSettings settings)
        {
            settings.NumberSteps();
            foreach (var step in LaserStepsOf(settings))
            {
                if (file != null)
                {
                    step.Objects = file.LaserSteps.TryGetValue(step.Id, out var own) ? own.ToList() : new List<SvgObjectSetting>();
                    continue;
                }
                // Still the form with sections for all areas and lines: SvgObjects.Bind converts them.
                if (step.StoredObjects == null) { step.Objects = null; continue; }
                var here = drawing.Paths.Select(SvgObjectSetting.Default).ToList();
                step.Objects = step.StoredObjects.Where(o => here.Any(o.IsSame)).ToList();
                step.StoredObjects.RemoveAll(step.Objects.Contains);
            }
        }

        /// <summary>Writing next to the SVG is not possible: the choices stay in the settings until the file is opened again.</summary>
        public static void KeepInSettings(SvgSettings settings)
        {
            foreach (var step in LaserStepsOf(settings).Where(s => s.Objects != null))
            {
                step.StoredObjects ??= new List<SvgObjectSetting>();
                step.StoredObjects.RemoveAll(o => step.Objects.Any(o.IsSame));
                step.StoredObjects.AddRange(step.Objects);
            }
        }

        private static IEnumerable<SvgStep> LaserStepsOf(SvgSettings settings) => settings.Steps.Where(s => s.Operation == SvgOperation.Laser);
    }
}
