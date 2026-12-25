using PCBMiniFactory.Core;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace PCBMiniFactory.Workflow
{
    /// <summary>What the laser does with an object of the drawing.</summary>
    public enum SvgObjectWork
    {
        [Description("Engrave")]
        Engrave,

        [Description("Cut")]
        Cut,

        [Description("Custom")]
        Custom,

        [Description("Do not laser")]
        Off,
    }

    /// <summary>
    /// The processing of an object in a laser step. It is recognised by kind, colour, position and length, not by
    /// its position in the file: so the assignment stays right when objects are added, removed or reordered.
    /// </summary>
    public sealed class SvgObjectSetting
    {
        public bool IsFill { get; set; }
        public string Color { get; set; }
        public double MinX { get; set; }
        public double MinY { get; set; }
        public double MaxX { get; set; }
        public double MaxY { get; set; }

        /// <summary>Length of all lines in mm; tells apart different shapes within the same bounds.</summary>
        public double Length { get; set; }

        public SvgObjectWork Work { get; set; }

        /// <summary>Values for "Custom" of an area. They are kept when something else is selected.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public SvgLaserFillSettings Fill { get; set; }

        /// <summary>Values for "Custom" of a line.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public SvgLaserLineSettings Lines { get; set; }

        [JsonIgnore] public ISvgLaserSection Custom => IsFill ? Fill : Lines;

        /// <summary>Engrave areas, cut lines.</summary>
        private static SvgObjectWork Proposal(bool isFill) => isFill ? SvgObjectWork.Engrave : SvgObjectWork.Cut;

        [JsonIgnore] public bool IsProposal => Work == Proposal(IsFill);

        internal void ToProposal() => Work = Proposal(IsFill);

        /// <summary>The suggestion for an object for which nothing has been chosen yet: engrave areas, cut lines.</summary>
        public static SvgObjectSetting Default(DrawingPath path)
        {
            var b = Bounds2D.Of(path.Subpaths.SelectMany(l => l.Points));
            return new SvgObjectSetting
            {
                IsFill = path.IsFill, Color = path.Color,
                MinX = Math.Round(b.MinX, 4), MinY = Math.Round(b.MinY, 4), MaxX = Math.Round(b.MaxX, 4), MaxY = Math.Round(b.MaxY, 4),
                Length = Math.Round(path.Subpaths.Sum(LengthOf), 3),
                Work = Proposal(path.IsFill),
            };
        }

        /// <summary>The same object, with tolerance for rounding when saving as SVG.</summary>
        public bool IsSame(SvgObjectSetting other) =>
            IsFill == other.IsFill
            && Math.Abs(MinX - other.MinX) < Tolerance && Math.Abs(MinY - other.MinY) < Tolerance
            && Math.Abs(MaxX - other.MaxX) < Tolerance && Math.Abs(MaxY - other.MaxY) < Tolerance
            && Math.Abs(Length - other.Length) < Tolerance + 0.002 * Length
            && string.Equals(Color, other.Color, StringComparison.OrdinalIgnoreCase);

        internal const double Tolerance = 0.02;

        /// <summary>The same processing for another object (of the same kind).</summary>
        internal SvgObjectSetting For(SvgObjectSetting target)
        {
            (target.Work, target.Fill, target.Lines) = (Work, SvgObjects.Copy(Fill), SvgObjects.Copy(Lines));
            return target;
        }

        private static double LengthOf(Polyline line)
        {
            double sum = 0;
            for (int i = 1; i < line.Points.Count; i++)
            {
                double dx = line.Points[i].X - line.Points[i - 1].X, dy = line.Points[i].Y - line.Points[i - 1].Y;
                sum += Math.Sqrt(dx * dx + dy * dy);
            }
            return sum;
        }
    }

    /// <summary>Objects lasered in one go with the same values.</summary>
    /// <param name="Section">The final values; material and defaults of the step are already filled in.</param>
    /// <param name="Indices">Numbers of the objects in the drawing.</param>
    public sealed record SvgObjectGroup(ISvgLaserSection Section, IReadOnlyList<int> Indices);

    /// <summary>Which processing each object of the drawing gets in a laser step.</summary>
    public static class SvgObjects
    {
        internal static T Copy<T>(T section) where T : class =>
            section == null ? null : JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(section, SvgSettings.JsonOptions), SvgSettings.JsonOptions);

        /// <summary>For each object of the drawing its processing, in the drawing's order: the chosen one, otherwise the suggestion.</summary>
        /// <param name="drawing">The drawing as it is in the file, not the placed one.</param>
        public static IReadOnlyList<SvgObjectSetting> Resolve(SvgStep step, VectorDrawing drawing, SvgSettings settings)
        {
            var defaults = drawing.Paths.Select(SvgObjectSetting.Default).ToList();
            if (step.Objects == null) return drawing.Paths.Select((p, i) => FromSections(step, p, defaults[i], settings)).ToList();
            if (step.Objects.Count == 0) return defaults;
            // Pre-sorted by the left edge so that drawings with thousands of objects stay responsive.
            static long Slot(double x) => (long)Math.Floor(x);
            var known = step.Objects.ToLookup(o => Slot(o.MinX));
            return defaults.Select(d => new[] { Slot(d.MinX), Slot(d.MinX - SvgObjectSetting.Tolerance), Slot(d.MinX + SvgObjectSetting.Tolerance) }.Distinct()
                .SelectMany(slot => known[slot]).FirstOrDefault(o => o.IsSame(d)) ?? d).ToList();
        }

        /// <summary>Remembers the processing of these objects; whatever equals the suggestion anyway is not saved.</summary>
        public static void Store(SvgStep step, IEnumerable<SvgObjectSetting> objects)
        {
            step.Objects ??= new List<SvgObjectSetting>();
            foreach (var o in objects.ToList())
            {
                step.Objects.RemoveAll(x => x.IsSame(o));
                if (o.Custom != null || !o.IsProposal) step.Objects.Add(o);
            }
        }

        /// <summary>All objects back to the suggestion. Custom values stay saved and reappear under "Custom".</summary>
        public static void Reset(SvgStep step, VectorDrawing drawing, SvgSettings settings)
        {
            var objects = Resolve(step, drawing, settings);
            foreach (var o in objects) o.ToProposal();
            Store(step, objects);
        }

        /// <summary>An object was moved or recoloured: its processing comes along. The old one stays for "Undo".</summary>
        public static void Carry(SvgStep step, DrawingPath before, DrawingPath after)
        {
            if (step.Objects == null || before.IsFill != after.IsFill) return;
            var old = SvgObjectSetting.Default(before);
            var known = step.Objects.FirstOrDefault(o => o.IsSame(old)) ?? old;
            Store(step, new[] { known.For(SvgObjectSetting.Default(after)) });
        }

        /// <summary>
        /// Transfers the former sections "Areas" and "Contours" (with colour and switch) to the objects of this drawing.
        /// Afterwards exactly the same is lasered as before. An empty drawing changes nothing yet.
        /// </summary>
        /// <returns>True if anything was transferred.</returns>
        public static bool Bind(SvgStep step, VectorDrawing drawing, SvgSettings settings)
        {
            if (step.Operation != SvgOperation.Laser || step.Objects != null || drawing.Paths.Count == 0) return false;
            var objects = Resolve(step, drawing, settings);
            Store(step, objects);
            step.StoredObjects ??= new List<SvgObjectSetting>();
            return true;
        }

        private static SvgObjectSetting FromSections(SvgStep step, DrawingPath path, SvgObjectSetting result, SvgSettings settings)
        {
            var section = (ISvgLaserSection)step.Sections[path.IsFill ? 0 : 1];
            if (!section.Enabled || !(section.Color == SvgSettings.AllColors || string.Equals(section.Color, path.Color, StringComparison.OrdinalIgnoreCase)))
            {
                result.Work = SvgObjectWork.Off;
                return result;
            }
            bool material = settings.Placement.Material != SvgMaterial.None;
            bool plain = section switch
            {
                SvgLaserFillSettings { Work: SvgLaserWork.Engrave } s => s.HatchRest && s.ContourPasses == 1 && s.HatchSpacing == 100,
                SvgLaserFillSettings s => material && s.Thickness == step.LaserLines.Thickness,
                SvgLaserLineSettings { Work: SvgLaserWork.Engrave } s => material && !s.HatchRest,
                _ => true,
            };
            result.Work = !plain ? SvgObjectWork.Custom : section.Work == SvgLaserWork.Cut ? SvgObjectWork.Cut : SvgObjectWork.Engrave;
            if (!plain) SetCustom(result, section);
            return result;
        }

        private static void SetCustom(SvgObjectSetting target, ISvgLaserSection section)
        {
            if (section is SvgLaserFillSettings fill) target.Fill = Copy(fill);
            else target.Lines = Copy((SvgLaserLineSettings)section);
            (target.Custom.Enabled, target.Custom.Color) = (true, SvgSettings.AllColors);
        }

        /// <summary>
        /// Changes an object. "Custom" starts with what applied to the object so far, or with its earlier custom values.
        /// </summary>
        public static void Choose(SvgObjectSetting target, SvgObjectWork work, SvgStep step, SvgSettings settings)
        {
            if (work == SvgObjectWork.Custom && target.Custom == null)
            {
                bool cut = target.Work == SvgObjectWork.Cut || (target.Work == SvgObjectWork.Off && !target.IsFill);
                var start = Plain(target.IsFill, cut, step, settings);
                start.OwnValues = false;
                SetCustom(target, start);
            }
            target.Work = work;
        }

        /// <summary>
        /// The values for "Engrave" and "Cut": areas are filled, lines are traced. Feed rate, power and passes
        /// come from the material, without a material from the step.
        /// </summary>
        private static ISvgLaserSection Plain(bool fill, bool cut, SvgStep step, SvgSettings settings)
        {
            var values = (ISvgLaserSection)step.Sections[cut ? 1 : 0];
            ISvgLaserSection s = fill ? new SvgLaserFillSettings() : new SvgLaserLineSettings { HatchRest = false };
            s.Work = cut ? SvgLaserWork.Cut : SvgLaserWork.Engrave;
            (s.Feed, s.Power, s.Passes) = settings.SelectedMaterial is { } m
                ? (m.For(s.Work).Feed, m.For(s.Work).Power, m.PassesFor(s.Work))
                : (values.Feed, values.Power, values.Passes);
            (s.Thickness, s.FocusThrough) = (step.LaserLines.Thickness, step.LaserLines.FocusThrough);
            s.OwnValues = true;
            return s;
        }

        /// <summary>The final values of an object, or null if it is not lasered.</summary>
        public static ISvgLaserSection Effective(SvgObjectSetting o, SvgStep step, SvgSettings settings)
        {
            if (o.Work == SvgObjectWork.Off) return null;
            if (o.Work != SvgObjectWork.Custom || o.Custom == null) return Plain(o.IsFill, o.Work == SvgObjectWork.Cut, step, settings);
            ISvgLaserSection s = o.IsFill ? Copy(o.Fill) : Copy(o.Lines);
            var (feed, power, _) = SvgPlanner.Speeds(s, settings);
            (s.Feed, s.Power, s.Passes, s.OwnValues) = (feed, power, SvgPlanner.Passes(s, settings), true);
            return s;
        }

        /// <summary>
        /// Objects with the same values grouped, in the order in which they are run: first everything to engrave,
        /// then everything to cut, there the group with the largest outline last so that the part holds until the end.
        /// </summary>
        public static IReadOnlyList<SvgObjectGroup> Groups(SvgStep step, VectorDrawing drawing, SvgSettings settings)
        {
            var objects = Resolve(step, drawing, settings);
            var groups = objects.Select((o, i) => (Object: o, Index: i, Section: Effective(o, step, settings)))
                .Where(x => x.Section != null)
                .GroupBy(x => Key(x.Section))
                .Select(g => (Group: new SvgObjectGroup(AsLines(g.First().Section), g.Select(x => x.Index).ToList()),
                    Size: g.Max(x => (x.Object.MaxX - x.Object.MinX) * (x.Object.MaxY - x.Object.MinY))))
                .ToList();
            bool Cuts(SvgObjectGroup g) => g.Section.Work == SvgLaserWork.Cut;
            return groups.Where(g => !Cuts(g.Group)).Concat(groups.Where(g => Cuts(g.Group)).OrderBy(g => g.Size)).Select(g => g.Group).ToList();
        }

        // A group for cutting can mix areas and lines; what is run are always lines.
        private static ISvgLaserSection AsLines(ISvgLaserSection s) => s is SvgLaserFillSettings { Work: SvgLaserWork.Cut }
            ? new SvgLaserLineSettings { Work = SvgLaserWork.Cut, OwnValues = true, Feed = s.Feed, Power = s.Power, Passes = s.Passes, Thickness = s.Thickness, FocusThrough = s.FocusThrough, FocusOffset = s.FocusOffset }
            : s;

        // For cutting it makes no difference whether the outline belongs to an area or a line.
        private static object Key(ISvgLaserSection s) => (s.FocusOffset, s.Work == SvgLaserWork.Cut
            ? (true, false, s.Feed, s.Power, s.Passes, s.Passes <= 1 ? 0 : s.FocusThrough ? -1 : s.Thickness, 0, 0.0)
            : s switch
            {
                SvgLaserFillSettings f => (false, true, s.Feed, s.Power, s.Passes, f.HatchRest ? 1.0 : 0, f.ContourPasses, f.HatchRest ? f.HatchSpacing : 0),
                SvgLaserLineSettings { HatchRest: true } l => (false, false, s.Feed, s.Power, s.Passes, 1.0, l.ContourPasses, l.HatchSpacing),
                _ => (false, false, s.Feed, s.Power, s.Passes, 0.0, 0, 0.0),
            });
    }
}
