using PCBMiniFactory.Core;
using PCBMiniFactory.Machine;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace PCBMiniFactory.Workflow
{
    /// <summary>Rohling: Breite quer zur Stiftachse, Länge entlang der Achse, in mm.</summary>
    public sealed record Blank(double Width, double Length)
    {
        public string Name => Width.ToString("0.#", CultureInfo.InvariantCulture) + " × " + Length.ToString("0.#", CultureInfo.InvariantCulture);

        public override string ToString() => Name + " mm";
    }

    /// <summary>
    /// Fest montierte Passstifte auf einer Achse parallel zu Y, symmetrisch um eine Mitte, und die Rohlinge dazu.
    /// </summary>
    public sealed partial class PinLayout
    {
        /// <summary>Mindestabstand eines Lochs zur Kante des Rohlings, gemessen von der Lochkante.</summary>
        public const double HoleEdgeDistance = 2.0;

        /// <summary>Abstand der Platine zu einem Stift und zum Rand des Rohlings.</summary>
        public const double Clearance = 1.0;

        public PinLayout(Point2D center, IReadOnlyList<double> spacings, double diameter, IReadOnlyList<Blank> blanks)
        {
            if (diameter <= 0) throw new ArgumentOutOfRangeException(nameof(diameter), "Der Stiftdurchmesser muss größer als 0 sein.");
            Center = center;
            Diameter = diameter;
            // Jedes Paar liefert zwei Stifte bei ±Abstand/2 auf der Achse.
            Offsets = spacings.Where(s => s > 0).Distinct().SelectMany(s => new[] { -s / 2, s / 2 }).OrderBy(o => o).ToList();
            Blanks = blanks;
        }

        public Point2D Center { get; }
        public double Diameter { get; }

        /// <summary>Lage der Stifte entlang der Achse, relativ zur Mitte.</summary>
        public IReadOnlyList<double> Offsets { get; }

        public IReadOnlyList<Blank> Blanks { get; }

        public IReadOnlyList<Point2D> Pins => Offsets.Select(o => new Point2D(Center.X, Center.Y + o)).ToList();

        public static PinLayout From(MachineProfile profile)
        {
            var spacings = ParseNumbers(profile.PinSpacings, "Stiftabstände");
            var blanks = ParseBlanks(profile.BlankSizes);
            return new PinLayout(profile.PinCenter, spacings, profile.PinDiameter, blanks);
        }

        public Blank Find(string name) => Blanks.FirstOrDefault(b => b.Name == name);

        /// <summary>Stifte, die unter dem Rohling liegen, wenn er mittig auf den Stiften liegt. Für sie braucht er Löcher.</summary>
        public IReadOnlyList<double> OffsetsUnder(Blank blank) =>
            Offsets.Where(o => Math.Abs(o) + Diameter / 2 + HoleEdgeDistance <= blank.Length / 2).ToList();

        /// <summary>Größte Platine, die mittig auf den Rohling passt, ohne einen Stift zu überdecken.</summary>
        public (double Width, double Length) UsableSize(Blank blank)
        {
            var under = OffsetsUnder(blank);
            double width = blank.Width - 2 * Clearance;
            double length = blank.Length - 2 * Clearance;
            if (under.Count > 0)
                length = Math.Min(length, 2 * (under.Min(Math.Abs) - Diameter / 2 - Clearance));
            return (Math.Max(0, width), Math.Max(0, length));
        }

        /// <summary>Warum eine Platine dieser Größe nicht auf den Rohling passt, oder null.</summary>
        public string FitProblem(Blank blank, double boardWidth, double boardLength)
        {
            if (blank == null) return "Kein Rohling gewählt.";
            if (OffsetsUnder(blank).Count < 2) return "Der Rohling " + blank + " reicht über keine zwei Passstifte.";
            var (w, l) = UsableSize(blank);
            var de = CultureInfo.GetCultureInfo("de-DE");
            if (boardWidth > w + 1e-9 || boardLength > l + 1e-9)
                return "Die Platine (" + boardWidth.ToString("0.0", de) + " × " + boardLength.ToString("0.0", de) + " mm) passt nicht auf "
                    + blank + "; nutzbar sind " + w.ToString("0.0", de) + " × " + l.ToString("0.0", de) + " mm.";
            return null;
        }

        /// <summary>
        /// Warum eine Platine an dieser Stelle nicht auf den Rohling passt, oder null. <paramref name="area"/> ist das Rechteck
        /// der Platine samt Rand, relativ zur Mitte der Stifte. Neben der Stiftachse darf sie auch länger sein als zwischen den Stiften.
        /// </summary>
        public string FitProblem(Blank blank, Bounds2D area)
        {
            if (blank == null) return "Kein Rohling gewählt.";
            var under = OffsetsUnder(blank);
            if (under.Count < 2) return "Der Rohling " + blank + " reicht über keine zwei Passstifte.";
            double halfW = blank.Width / 2 - Clearance, halfL = blank.Length / 2 - Clearance;
            if (area.MinX < -halfW - 1e-9 || area.MaxX > halfW + 1e-9 || area.MinY < -halfL - 1e-9 || area.MaxY > halfL + 1e-9)
                return "Die Platine ragt über den Rohling " + blank + " hinaus.";
            double r = Diameter / 2 + Clearance;
            foreach (double o in under)
            {
                // Abstand des Stifts (0, o) zum Rechteck.
                double dx = Math.Max(Math.Max(area.MinX, -area.MaxX), 0);
                double dy = Math.Max(Math.Max(area.MinY - o, o - area.MaxY), 0);
                if (dx * dx + dy * dy < r * r - 1e-9)
                    return "Die Platine liegt über einem Passstift.";
            }
            return null;
        }

        /// <summary>Kleinster Rohling, auf den die Platine passt, ungedreht bevorzugt. Null, wenn keiner passt.</summary>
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
                    throw new FormatException(what + ": \"" + part + "\" ist keine positive Zahl.");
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
                    throw new FormatException("Rohlinge: \"" + part + "\" hat nicht die Form Breite x Länge, z. B. \"160 x 100\".");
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
