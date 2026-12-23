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
        private readonly BedCorrection _correction;
        // Punkte auf dem Bett so verschoben und gestreckt, wie sie von der Aufnahmeposition der Kalibrierung aus im selben Bildpunkt lägen.
        private readonly double _scale = 1, _shiftX, _shiftY;

        /// <param name="pixels">Vier Bildpunkte.</param>
        /// <param name="bed">Die zugehörigen Punkte auf dem Bett in mm, gleiche Reihenfolge.</param>
        public BedMapping(IReadOnlyList<Point2D> pixels, IReadOnlyList<Point2D> bed)
        {
            if (pixels == null || pixels.Count != 4) throw new ArgumentException("Es werden genau vier Bildpunkte gebraucht.", nameof(pixels));
            if (bed == null || bed.Count != 4) throw new ArgumentException("Es werden genau vier Punkte auf dem Bett gebraucht.", nameof(bed));
            _toBed = Solve(pixels, bed);
            _toPixel = Solve(bed, pixels);
            Pixels = pixels;
        }

        private BedMapping(BedMapping source, BedCorrection correction, double scale, double shiftX, double shiftY)
        {
            (_toBed, _toPixel, Pixels) = (source._toBed, source._toPixel, source.Pixels);
            _correction = correction;
            (_scale, _shiftX, _shiftY) = (scale, shiftX, shiftY);
        }

        /// <summary>Die vier Bildpunkte der Kalibrierung im Gerät.</summary>
        public IReadOnlyList<Point2D> Pixels { get; }

        /// <summary>Dieselbe Umrechnung mit der Korrektur aus dem Kalibriergitter.</summary>
        public BedMapping With(BedCorrection correction) => new BedMapping(this, correction, _scale, _shiftX, _shiftY);

        /// <summary>
        /// Umrechnung für ein Foto von einer anderen Stelle aus. Die Kamera schaut dabei in dieselbe Richtung, also sieht
        /// jeder Bildpunkt denselben Strahl; mit dem Abstand ändert sich nur der Maßstab um den Punkt unter der Kamera.
        /// </summary>
        /// <param name="calibratedCamera">Punkt senkrecht unter der Kamera bei der Kalibrierung.</param>
        /// <param name="calibratedDistance">Ihr Abstand zur Oberfläche dabei, mm.</param>
        /// <param name="camera">Punkt senkrecht unter der Kamera bei diesem Foto.</param>
        /// <param name="distance">Ihr Abstand zur Oberfläche dabei, mm.</param>
        public BedMapping From(Point2D calibratedCamera, double calibratedDistance, Point2D camera, double distance)
        {
            if (!(calibratedDistance > 0 && distance > 0)) throw new ArgumentOutOfRangeException(nameof(distance), "Der Abstand der Kamera muss größer als 0 sein.");
            double scale = calibratedDistance / distance;
            return new BedMapping(this, _correction, scale, calibratedCamera.X - camera.X * scale, calibratedCamera.Y - camera.Y * scale);
        }

        /// <summary>Kleinster Bereich auf dem Bett, der das ganze Foto enthält.</summary>
        public Bounds2D Visible(int width, int height)
        {
            var points = new List<Point2D>();
            for (int i = 0; i <= 8; i++)
            {
                double x = (width - 1) * i / 8.0, y = (height - 1) * i / 8.0;
                points.AddRange(new[] { ToBed(new Point2D(x, 0)), ToBed(new Point2D(x, height - 1)), ToBed(new Point2D(0, y)), ToBed(new Point2D(width - 1, y)) });
            }
            return Bounds2D.Of(points);
        }

        public Point2D ToBed(Point2D pixel)
        {
            var p = ToCalibrated(pixel);
            return new Point2D((p.X - _shiftX) / _scale, (p.Y - _shiftY) / _scale);
        }

        private Point2D ToCalibrated(Point2D pixel)
        {
            var seen = Apply(_toBed, pixel);
            if (_correction == null) return seen;
            // Die Korrektur ist klein und ändert sich langsam; wenige Schritte genügen zum Umkehren.
            var p = seen;
            for (int i = 0; i < 6; i++)
            {
                var d = _correction.At(p);
                p = new Point2D(seen.X - d.X, seen.Y - d.Y);
            }
            return p;
        }

        public Point2D ToPixel(Point2D bed)
        {
            bed = new Point2D(bed.X * _scale + _shiftX, bed.Y * _scale + _shiftY);
            if (_correction == null) return Apply(_toPixel, bed);
            var d = _correction.At(bed);
            return Apply(_toPixel, new Point2D(bed.X + d.X, bed.Y + d.Y));
        }

        /// <summary>
        /// Entzerrt ein Foto zur Draufsicht auf einen Bereich des Betts. Oben im Ergebnis liegt das größte Y. Stellen, die
        /// das Foto nicht zeigt, bleiben durchsichtig.
        /// </summary>
        /// <param name="pixels">Vier Byte je Bildpunkt (B, G, R, A), Zeilen ohne Lücken.</param>
        /// <param name="area">Bereich in Maschinenkoordinaten.</param>
        /// <param name="pixelsPerMm">Auflösung des Ergebnisses.</param>
        /// <param name="brightness">Kleiner als 1 dunkelt ab, damit Bahnen auf hellem Material sichtbar bleiben.</param>
        public (byte[] Pixels, int Width, int Height) Rectify(byte[] pixels, int width, int height, Bounds2D area, double pixelsPerMm, double brightness = 1)
        {
            if (pixels == null || pixels.Length != width * height * 4) throw new ArgumentException("Die Bilddaten passen nicht zur Bildgröße.", nameof(pixels));
            int w = (int)Math.Round(area.Width * pixelsPerMm), h = (int)Math.Round(area.Height * pixelsPerMm);
            var result = new byte[w * h * 4];
            System.Threading.Tasks.Parallel.For(0, h, row =>
            {
                for (int col = 0; col < w; col++)
                {
                    var p = ToPixel(new Point2D(area.MinX + (col + 0.5) / pixelsPerMm, area.MaxY - (row + 0.5) / pixelsPerMm));
                    if (!(p.X >= 0 && p.Y >= 0 && p.X < width - 1 && p.Y < height - 1)) continue;
                    int x = (int)p.X, y = (int)p.Y;
                    double fx = p.X - x, fy = p.Y - y;
                    int from = (y * width + x) * 4, to = (row * w + col) * 4;
                    for (int c = 0; c < 3; c++)
                    {
                        double top = pixels[from + c] * (1 - fx) + pixels[from + 4 + c] * fx;
                        double bottom = pixels[from + width * 4 + c] * (1 - fx) + pixels[from + width * 4 + 4 + c] * fx;
                        result[to + c] = (byte)Math.Clamp(Math.Round((top * (1 - fy) + bottom * fy) * brightness), 0, 255);
                    }
                    result[to + 3] = 255;
                }
            });
            return (result, w, h);
        }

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
