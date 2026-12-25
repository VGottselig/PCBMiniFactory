using PCBMiniFactory.Core;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace PCBMiniFactory.Workflow
{
    /// <summary>
    /// Die Bearbeitung der Objekte einer SVG-Datei, gespeichert in einer eigenen Datei daneben („hirsch.svg.pcbmini.json“).
    /// So hat jede SVG ihre eigene Auswahl, auch nach dem Umzug auf einen anderen Rechner.
    /// </summary>
    public sealed class SvgObjectFile
    {
        /// <summary>Die Auswahl je Laserschritt, zugeordnet über <see cref="SvgStep.Id"/>.</summary>
        public Dictionary<int, List<SvgObjectSetting>> LaserSteps { get; set; } = new Dictionary<int, List<SvgObjectSetting>>();

        public static string PathFor(string svgPath) => svgPath + ".pcbmini.json";

        /// <summary>Null, wenn es zu dieser SVG noch keine Auswahl gibt.</summary>
        /// <exception cref="JsonException">Die Datei ist beschädigt.</exception>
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
        /// Schreibt die aktuelle Auswahl neben die SVG. Steht überall der Vorschlag, entsteht keine neue Datei.
        /// Einträge zu Schritten, die es hier nicht gibt, bleiben erhalten.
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
            // Erst vollständig daneben schreiben, damit ein Abbruch die alte Datei nicht beschädigt.
            File.WriteAllText(path + ".tmp", json);
            File.Move(path + ".tmp", path, overwrite: true);
        }

        /// <summary>
        /// Stellt die Schritte auf eine andere Zeichnung um. Ohne eigene Datei bekommt sie, was früher gemeinsam in den Einstellungen
        /// stand und zu ihren Objekten passt; es zieht damit zu ihr um. Alles andere bekommt den Vorschlag.
        /// </summary>
        /// <param name="file">Die Datei neben der SVG, oder null.</param>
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
                // Noch die Form mit Bereichen für alle Flächen und Linien: SvgObjects.Bind überträgt sie.
                if (step.StoredObjects == null) { step.Objects = null; continue; }
                var here = drawing.Paths.Select(SvgObjectSetting.Default).ToList();
                step.Objects = step.StoredObjects.Where(o => here.Any(o.IsSame)).ToList();
                step.StoredObjects.RemoveAll(step.Objects.Contains);
            }
        }

        /// <summary>Neben der SVG lässt sich nicht schreiben: Die Auswahl bleibt in den Einstellungen, bis die Datei wieder geöffnet wird.</summary>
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
