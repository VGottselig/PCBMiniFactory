using PCBMiniFactory.Core;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace PCBMiniFactory.Machine
{
    /// <summary>Ein gelasertes Kreuz: wo es liegt und wo die Kalibrierung des Geräts es im Foto sieht, beides in mm auf dem Bett.</summary>
    public readonly record struct CrossMatch(Point2D Bed, Point2D Seen);

    /// <summary>
    /// Was der Kalibrierung im Gerät fehlt, aus einem gelaserten Gitter: Sie kennt nur vier Punkte in der Bettmitte und
    /// keine Linsenverzeichnung. Die Abweichung wird als Polynom zweiten Grades über das Bett beschrieben; ein höheres
    /// brachte im Test kaum etwas und wäre am Rand unsicherer.
    /// </summary>
    public sealed class BedCorrection
    {
        private const int Terms = 6;

        /// <summary>So viele Kreuze werden mindestens gebraucht.</summary>
        public const int MinCrosses = 30;

        /// <summary>Weicht ein Kreuz um mehr als so viele mm vom Verlauf der anderen ab, ist es falsch erkannt.</summary>
        private const double Outlier = 1.2;

        /// <summary>Bildpunkte der Gerätekalibrierung, zu der die Korrektur gehört (x, y im Wechsel).</summary>
        public double[] Reference { get; init; } = Array.Empty<double>();

        public double[] X { get; init; } = new double[Terms];

        public double[] Y { get; init; } = new double[Terms];

        public int Crosses { get; init; }

        /// <summary>Mittlerer Fehler in mm; jedes Kreuz wird dafür nur aus den übrigen vorhergesagt.</summary>
        public double MeanError { get; init; }

        public DateTime Created { get; init; }

        /// <summary>Um wie viele mm die Gerätekalibrierung einen Punkt des Betts verschoben sieht.</summary>
        public Point2D At(Point2D bed)
        {
            double u = (bed.X - 160) / 160, v = (bed.Y - 175) / 160;
            double Sum(double[] c) => c[0] + c[1] * u + c[2] * v + c[3] * u * u + c[4] * u * v + c[5] * v * v;
            return new Point2D(Sum(X), Sum(Y));
        }

        /// <summary>Gilt nur, solange das Gerät nicht neu kalibriert wurde.</summary>
        public bool Fits(BedMapping mapping)
        {
            var now = Flatten(mapping);
            return Reference.Length == now.Length && Reference.Zip(now, (a, b) => Math.Abs(a - b)).All(d => d < 0.01);
        }

        private static double[] Flatten(BedMapping mapping) => mapping.Pixels.SelectMany(p => new[] { p.X, p.Y }).ToArray();

        /// <exception cref="InvalidOperationException">Zu wenige Kreuze oder nur ein Teil des Betts.</exception>
        public static BedCorrection Fit(IReadOnlyList<CrossMatch> crosses, BedMapping mapping)
        {
            var good = crosses.ToList();
            while (true)
            {
                Require(good);
                var fit = Solve(good);
                var worst = good.OrderByDescending(c => Error(fit, c)).First();
                if (Error(fit, worst) <= Outlier) break;
                good.Remove(worst);
            }
            var final = Solve(good);
            double mean = good.Average(c => Error(Solve(good.Where(o => o != c).ToList()), c));
            return new BedCorrection
            {
                X = final.X, Y = final.Y, Reference = Flatten(mapping), Crosses = good.Count, MeanError = Math.Round(mean, 3), Created = DateTime.Now,
            };
        }

        private static void Require(List<CrossMatch> c)
        {
            if (c.Count < MinCrosses)
                throw new InvalidOperationException("Im Foto sind nur " + c.Count + " Kreuze sicher zu erkennen, gebraucht werden " + MinCrosses + ". Liegt das Papier flach und ist die Leistung hoch genug?");
            // Zusammenhängend über den größten Teil des Gitters, sonst wäre der Rest nur geraten.
            var b = Bounds2D.Of(c.Select(m => m.Bed));
            if (b.Width < 4 * CrossGrid.Spacing || b.Height < 4 * CrossGrid.Spacing)
                throw new InvalidOperationException("Die erkannten Kreuze decken nur einen kleinen Teil des Betts ab.");
        }

        private static double Error(BedCorrection fit, CrossMatch c)
        {
            var d = fit.At(c.Bed);
            return Math.Sqrt(Math.Pow(c.Seen.X - c.Bed.X - d.X, 2) + Math.Pow(c.Seen.Y - c.Bed.Y - d.Y, 2));
        }

        /// <summary>Kleinste Quadrate über die Normalgleichungen.</summary>
        private static BedCorrection Solve(List<CrossMatch> crosses)
        {
            var m = new double[Terms, Terms + 2];
            foreach (var c in crosses)
            {
                double u = (c.Bed.X - 160) / 160, v = (c.Bed.Y - 175) / 160;
                double[] row = { 1, u, v, u * u, u * v, v * v };
                for (int i = 0; i < Terms; i++)
                {
                    for (int k = 0; k < Terms; k++) m[i, k] += row[i] * row[k];
                    m[i, Terms] += row[i] * (c.Seen.X - c.Bed.X);
                    m[i, Terms + 1] += row[i] * (c.Seen.Y - c.Bed.Y);
                }
            }
            for (int col = 0; col < Terms; col++)
            {
                int pivot = col;
                for (int r = col + 1; r < Terms; r++) if (Math.Abs(m[r, col]) > Math.Abs(m[pivot, col])) pivot = r;
                if (!(Math.Abs(m[pivot, col]) > 1e-9)) throw new InvalidOperationException("Die Kreuze liegen ungünstig für eine Korrektur.");
                for (int k = 0; k < Terms + 2; k++) (m[col, k], m[pivot, k]) = (m[pivot, k], m[col, k]);
                for (int r = 0; r < Terms; r++)
                {
                    if (r == col) continue;
                    double f = m[r, col] / m[col, col];
                    for (int k = col; k < Terms + 2; k++) m[r, k] -= f * m[col, k];
                }
            }
            return new BedCorrection
            {
                X = Enumerable.Range(0, Terms).Select(i => m[i, Terms] / m[i, i]).ToArray(),
                Y = Enumerable.Range(0, Terms).Select(i => m[i, Terms + 1] / m[i, i]).ToArray(),
            };
        }

        // ---- Datei

        public static string DefaultPath => Path.Combine(MachineLibrary.DefaultRoot, "kamera-korrektur.json");

        public void Save(string path)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }

        /// <summary>null, wenn es keine brauchbare gibt; dann gilt nur die Kalibrierung im Gerät.</summary>
        public static BedCorrection LoadOrNull(string path)
        {
            try
            {
                var c = JsonSerializer.Deserialize<BedCorrection>(File.ReadAllText(path));
                return c?.X?.Length == Terms && c.Y?.Length == Terms && c.Reference != null && c.X.Concat(c.Y).All(double.IsFinite) ? c : null;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is JsonException)
            {
                return null;
            }
        }
    }
}