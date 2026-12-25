using PCBMiniFactory.Core;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace PCBMiniFactory.Machine
{
    /// <summary>A lasered cross: where it lies and where the calibration of the device sees it in the photo, both in mm on the bed.</summary>
    public readonly record struct CrossMatch(Point2D Bed, Point2D Seen);

    /// <summary>
    /// What the calibration in the device lacks, derived from a lasered grid: it only knows four points in the middle of the bed
    /// and no lens distortion. The deviation is described as a second-degree polynomial over the bed; a higher degree
    /// gained next to nothing in the test and would be less certain at the edges.
    /// </summary>
    public sealed class BedCorrection
    {
        private const int Terms = 6;

        /// <summary>At least this many crosses are needed.</summary>
        public const int MinCrosses = 30;

        /// <summary>A cross that deviates by more than this many mm from the trend of the others was detected wrongly.</summary>
        private const double Outlier = 1.2;

        /// <summary>Image points of the device calibration the correction belongs to (x, y alternating).</summary>
        public double[] Reference { get; init; } = Array.Empty<double>();

        public double[] X { get; init; } = new double[Terms];

        public double[] Y { get; init; } = new double[Terms];

        public int Crosses { get; init; }

        /// <summary>Mean error in mm; each cross is predicted from the others only.</summary>
        public double MeanError { get; init; }

        public DateTime Created { get; init; }

        /// <summary>By how many mm the device calibration sees a point of the bed shifted.</summary>
        public Point2D At(Point2D bed)
        {
            double u = (bed.X - 160) / 160, v = (bed.Y - 175) / 160;
            double Sum(double[] c) => c[0] + c[1] * u + c[2] * v + c[3] * u * u + c[4] * u * v + c[5] * v * v;
            return new Point2D(Sum(X), Sum(Y));
        }

        /// <summary>Only valid until the device is calibrated again.</summary>
        public bool Fits(BedMapping mapping)
        {
            var now = Flatten(mapping);
            return Reference.Length == now.Length && Reference.Zip(now, (a, b) => Math.Abs(a - b)).All(d => d < 0.01);
        }

        private static double[] Flatten(BedMapping mapping) => mapping.Pixels.SelectMany(p => new[] { p.X, p.Y }).ToArray();

        /// <exception cref="InvalidOperationException">Too few crosses or only part of the bed.</exception>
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
                throw new InvalidOperationException("Only " + c.Count + " crosses can be recognised reliably in the photo; required: " + MinCrosses + ". Is the paper lying flat and is the power high enough?");
            // Connected over most of the grid, otherwise the rest would be guesswork.
            var b = Bounds2D.Of(c.Select(m => m.Bed));
            if (b.Width < 4 * CrossGrid.Spacing || b.Height < 4 * CrossGrid.Spacing)
                throw new InvalidOperationException("The recognised crosses cover only a small part of the bed.");
        }

        private static double Error(BedCorrection fit, CrossMatch c)
        {
            var d = fit.At(c.Bed);
            return Math.Sqrt(Math.Pow(c.Seen.X - c.Bed.X - d.X, 2) + Math.Pow(c.Seen.Y - c.Bed.Y - d.Y, 2));
        }

        /// <summary>Least squares via the normal equations.</summary>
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
                if (!(Math.Abs(m[pivot, col]) > 1e-9)) throw new InvalidOperationException("The crosses are placed unfavourably for a correction.");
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

        // ---- File

        public static string DefaultPath => MachineLibrary.DataFile("camera-correction.json", "kamera-korrektur.json");

        public void Save(string path)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }

        /// <summary>null if there is no usable one; then only the calibration in the device applies.</summary>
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