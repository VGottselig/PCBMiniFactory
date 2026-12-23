using PCBMiniFactory.Core;
using System;
using System.Collections.Generic;

namespace PCBMiniFactory.Machine
{
    /// <summary>
    /// Perspektivische Umrechnung (Homographie) zwischen Bildpunkten eines Fotos und Punkten auf dem Bett, aus vier
    /// Punktpaaren. Gilt für die Höhe der Kalibrierung; Linsenverzeichnung und Materialstärke sind nicht enthalten.
    /// </summary>
    public sealed class BedMapping
    {
        private readonly double[] _toBed;
        private readonly double[] _toPixel;

        /// <param name="pixels">Vier Bildpunkte.</param>
        /// <param name="bed">Die zugehörigen Punkte auf dem Bett in mm, gleiche Reihenfolge.</param>
        public BedMapping(IReadOnlyList<Point2D> pixels, IReadOnlyList<Point2D> bed)
        {
            if (pixels == null || pixels.Count != 4) throw new ArgumentException("Es werden genau vier Bildpunkte gebraucht.", nameof(pixels));
            if (bed == null || bed.Count != 4) throw new ArgumentException("Es werden genau vier Punkte auf dem Bett gebraucht.", nameof(bed));
            _toBed = Solve(pixels, bed);
            _toPixel = Solve(bed, pixels);
        }

        public Point2D ToBed(Point2D pixel) => Apply(_toBed, pixel);

        public Point2D ToPixel(Point2D bed) => Apply(_toPixel, bed);

        private static Point2D Apply(double[] h, Point2D p)
        {
            double w = h[6] * p.X + h[7] * p.Y + 1;
            return new Point2D((h[0] * p.X + h[1] * p.Y + h[2]) / w, (h[3] * p.X + h[4] * p.Y + h[5]) / w);
        }

        /// <summary>Löst die acht Gleichungen mit Gauß und Spaltenpivot.</summary>
        private static double[] Solve(IReadOnlyList<Point2D> from, IReadOnlyList<Point2D> to)
        {
            const int n = 8;
            var a = new double[n, n + 1];
            for (int i = 0; i < 4; i++)
            {
                double u = from[i].X, v = from[i].Y, x = to[i].X, y = to[i].Y;
                double[] rowX = { u, v, 1, 0, 0, 0, -u * x, -v * x, x };
                double[] rowY = { 0, 0, 0, u, v, 1, -u * y, -v * y, y };
                for (int k = 0; k <= n; k++)
                {
                    a[2 * i, k] = rowX[k];
                    a[2 * i + 1, k] = rowY[k];
                }
            }
            for (int col = 0; col < n; col++)
            {
                int pivot = col;
                for (int row = col + 1; row < n; row++)
                    if (Math.Abs(a[row, col]) > Math.Abs(a[pivot, col])) pivot = row;
                if (!(Math.Abs(a[pivot, col]) > 1e-9)) throw new ArgumentException("Die vier Punkte spannen keine Fläche auf.");
                for (int k = 0; k <= n; k++) (a[col, k], a[pivot, k]) = (a[pivot, k], a[col, k]);
                for (int row = 0; row < n; row++)
                {
                    if (row == col) continue;
                    double f = a[row, col] / a[col, col];
                    for (int k = col; k <= n; k++) a[row, k] -= f * a[col, k];
                }
            }
            var h = new double[n];
            for (int i = 0; i < n; i++) h[i] = a[i, n] / a[i, i];
            return h;
        }
    }
}
