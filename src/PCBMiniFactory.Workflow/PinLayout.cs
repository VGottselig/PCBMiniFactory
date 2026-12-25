using PCBMiniFactory.Core;
using PCBMiniFactory.Machine;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace PCBMiniFactory.Workflow
{
    /// <summary>Blank: width across the pin axis, length along the axis, in mm.</summary>
    public sealed record Blank(double Width, double Length)
    {
        public string Name => Width.ToString("0.#", CultureInfo.InvariantCulture) + " × " + Length.ToString("0.#", CultureInfo.InvariantCulture);

        public override string ToString() => Name + " mm";
    }

    /// <summary>
    /// Fixed alignment pins on an axis parallel to Y, symmetrical around a centre, and the blanks for them.
    /// </summary>
    public sealed partial class PinLayout
    {
        /// <summary>Minimum distance of a hole from the edge of the blank, measured from the edge of the hole.</summary>
        public const double HoleEdgeDistance = 2.0;

        /// <summary>Distance of the board from a pin and from the edge of the blank.</summary>
        public const double Clearance = 1.0;

        public PinLayout(Point2D center, IReadOnlyList<double> spacings, double diameter, IReadOnlyList<Blank> blanks)
        {
            if (diameter <= 0) throw new ArgumentOutOfRangeException(nameof(diameter), "The pin diameter must be greater than 0.");
            Center = center;
            Diameter = diameter;
            // Each pair yields two pins at ±distance/2 on the axis.
            Offsets = spacings.Where(s => s > 0).Distinct().SelectMany(s => new[] { -s / 2, s / 2 }).OrderBy(o => o).ToList();
            Blanks = blanks;
        }

        public Point2D Center { get; }
        public double Diameter { get; }

        /// <summary>Position of the pins along the axis, relative to the centre.</summary>
        public IReadOnlyList<double> Offsets { get; }

        public IReadOnlyList<Blank> Blanks { get; }

        public IReadOnlyList<Point2D> Pins => Offsets.Select(o => new Point2D(Center.X, Center.Y + o)).ToList();

        public static PinLayout From(MachineProfile profile)
        {
            var spacings = ParseNumbers(profile.PinSpacings, "Pin distances");
            var blanks = ParseBlanks(profile.BlankSizes);
            return new PinLayout(profile.PinCenter, spacings, profile.PinDiameter, blanks);
        }

        public Blank Find(string name) => Blanks.FirstOrDefault(b => b.Name == name);

        /// <summary>Pins that lie below the blank when it is centred on the pins. It needs holes for them.</summary>
        public IReadOnlyList<double> OffsetsUnder(Blank blank) =>
            Offsets.Where(o => Math.Abs(o) + Diameter / 2 + HoleEdgeDistance <= blank.Length / 2).ToList();

        /// <summary>Largest board that fits centred on the blank without covering a pin.</summary>
        public (double Width, double Length) UsableSize(Blank blank)
        {
            var under = OffsetsUnder(blank);
            double width = blank.Width - 2 * Clearance;
            double length = blank.Length - 2 * Clearance;
            if (under.Count > 0)
                length = Math.Min(length, 2 * (under.Min(Math.Abs) - Diameter / 2 - Clearance));
            return (Math.Max(0, width), Math.Max(0, length));
        }

        /// <summary>Why a board of this size does not fit on the blank, or null.</summary>
        public string FitProblem(Blank blank, double boardWidth, double boardLength)
        {
            if (blank == null) return "No blank selected.";
            if (OffsetsUnder(blank).Count < 2) return "The blank " + blank + " does not reach across two alignment pins.";
            var (w, l) = UsableSize(blank);
            var inv = CultureInfo.InvariantCulture;
            if (boardWidth > w + 1e-9 || boardLength > l + 1e-9)
                return "The board (" + boardWidth.ToString("0.0", inv) + " × " + boardLength.ToString("0.0", inv) + " mm) does not fit on "
                    + blank + "; usable are " + w.ToString("0.0", inv) + " × " + l.ToString("0.0", inv) + " mm.";
            return null;
        }

        /// <summary>
        /// Why a board at this position does not fit on the blank, or null. <paramref name="area"/> is the rectangle
        /// of the board including the margin, relative to the centre of the pins. Beside the pin axis it may also be longer than between the pins.
        /// </summary>
        public string FitProblem(Blank blank, Bounds2D area)
        {
            if (blank == null) return "No blank selected.";
            var under = OffsetsUnder(blank);
            if (under.Count < 2) return "The blank " + blank + " does not reach across two alignment pins.";
            double halfW = blank.Width / 2 - Clearance, halfL = blank.Length / 2 - Clearance;
            if (area.MinX < -halfW - 1e-9 || area.MaxX > halfW + 1e-9 || area.MinY < -halfL - 1e-9 || area.MaxY > halfL + 1e-9)
                return "The board extends beyond the blank " + blank + ".";
            double r = Diameter / 2 + Clearance;
            foreach (double o in under)
            {
                // Distance of the pin (0, o) from the rectangle.
                double dx = Math.Max(Math.Max(area.MinX, -area.MaxX), 0);
                double dy = Math.Max(Math.Max(area.MinY - o, o - area.MaxY), 0);
                if (dx * dx + dy * dy < r * r - 1e-9)
                    return "The board lies over an alignment pin.";
            }
            return null;
        }

        /// <summary>Smallest blank the board fits on, unrotated preferred. Null if none fits.</summary>
        public (Blank Blank, bool Rotate)? BestFit(double boardWidth, double boardLength)
        {
            return Blanks
                .SelectMany(b => new[] { (Blank: b, Rotate: false), (Blank: b, Rotate: true) })
                .Where(c => c.Rotate ? FitProblem(c.Blank, boardLength, boardWidth) == null : FitProblem(c.Blank, boardWidth, boardLength) == null)
                .OrderBy(c => c.Blank.Width * c.Blank.Length)
                .ThenBy(c => c.Rotate)
                .Select(c => ((Blank, bool)?)(c.Blank, c.Rotate))
                .FirstOrDefault();
        }

        public static IReadOnlyList<double> ParseNumbers(string text, string what)
        {
            var result = new List<double>();
            foreach (var part in Split(text))
            {
                if (!TryNumber(part, out double value) || value <= 0)
                    throw new FormatException(what + ": \"" + part + "\" is not a positive number.");
                result.Add(value);
            }
            return result;
        }

        public static IReadOnlyList<Blank> ParseBlanks(string text)
        {
            var result = new List<Blank>();
            foreach (var part in Split(text))
            {
                var m = BlankPattern().Match(part);
                if (!m.Success || !TryNumber(m.Groups[1].Value, out double w) || !TryNumber(m.Groups[2].Value, out double l) || w <= 0 || l <= 0)
                    throw new FormatException("Blanks: \"" + part + "\" does not have the form width x length, e.g. \"160 x 100\".");
                result.Add(new Blank(w, l));
            }
            return result;
        }

        private static IEnumerable<string> Split(string text) =>
            (text ?? "").Split(new[] { ';', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries).Select(s => s.Trim()).Where(s => s.Length > 0);

        private static bool TryNumber(string text, out double value) =>
            double.TryParse(text.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out value);

        [GeneratedRegex(@"^\s*([0-9]+(?:[.,][0-9]+)?)\s*(?:x|×|\*)\s*([0-9]+(?:[.,][0-9]+)?)\s*(?:mm)?\s*$", RegexOptions.IgnoreCase)]
        private static partial Regex BlankPattern();
    }
}
