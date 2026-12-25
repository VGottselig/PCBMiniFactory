using PCBMiniFactory.Core;
using System;
using System.Collections.Generic;

namespace PCBMiniFactory.Machine
{
    /// <summary>
    /// Perspective mapping (homography) between image points of a photo and points on the bed, from four
    /// point pairs. Valid for the height of the calibration; lens distortion and material thickness are not included.
    /// </summary>
    public sealed class BedMapping
    {
        private readonly double[] _toBed;
        private readonly double[] _toPixel;
        private readonly BedCorrection _correction;
        // Points on the bed shifted and scaled to where they would share the same image point as seen from the calibration position.
        private readonly double _scale = 1, _shiftX, _shiftY;

        /// <param name="pixels">Four image points.</param>
        /// <param name="bed">The corresponding points on the bed in mm, in the same order.</param>
        public BedMapping(IReadOnlyList<Point2D> pixels, IReadOnlyList<Point2D> bed)
        {
            if (pixels == null || pixels.Count != 4) throw new ArgumentException("Exactly four image points are required.", nameof(pixels));
            if (bed == null || bed.Count != 4) throw new ArgumentException("Exactly four points on the bed are required.", nameof(bed));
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

        /// <summary>The four image points of the calibration in the device.</summary>
        public IReadOnlyList<Point2D> Pixels { get; }

        /// <summary>The same mapping with the correction from the calibration grid.</summary>
        public BedMapping With(BedCorrection correction) => new BedMapping(this, correction, _scale, _shiftX, _shiftY);

        /// <summary>
        /// Mapping for a photo taken from another position. The camera looks in the same direction, so every image point
        /// sees the same ray; the distance only changes the scale around the point below the camera.
        /// </summary>
        /// <param name="calibratedCamera">Point vertically below the camera during calibration.</param>
        /// <param name="calibratedDistance">Its distance to the surface at that time, mm.</param>
        /// <param name="camera">Point vertically below the camera for this photo.</param>
        /// <param name="distance">Its distance to the surface for this photo, mm.</param>
        public BedMapping From(Point2D calibratedCamera, double calibratedDistance, Point2D camera, double distance)
        {
            if (!(calibratedDistance > 0 && distance > 0)) throw new ArgumentOutOfRangeException(nameof(distance), "The distance of the camera must be greater than 0.");
            double scale = calibratedDistance / distance;
            return new BedMapping(this, _correction, scale, calibratedCamera.X - camera.X * scale, calibratedCamera.Y - camera.Y * scale);
        }

        /// <summary>Smallest area on the bed that contains the whole photo.</summary>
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
            // The correction is small and changes slowly; a few steps are enough to invert it.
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
        /// Rectifies a photo to a top view of an area of the bed. The largest Y is at the top of the result. Places the
        /// photo does not show stay transparent.
        /// </summary>
        /// <param name="pixels">Four bytes per pixel (B, G, R, A), rows without gaps.</param>
        /// <param name="area">Area in machine coordinates.</param>
        /// <param name="pixelsPerMm">Resolution of the result.</param>
        /// <param name="brightness">Below 1 darkens so that toolpaths stay visible on bright material.</param>
        public (byte[] Pixels, int Width, int Height) Rectify(byte[] pixels, int width, int height, Bounds2D area, double pixelsPerMm, double brightness = 1)
        {
            if (pixels == null || pixels.Length != width * height * 4) throw new ArgumentException("The image data does not match the image size.", nameof(pixels));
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

        /// <summary>Solves the eight equations with Gaussian elimination and column pivoting.</summary>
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
                if (!(Math.Abs(a[pivot, col]) > 1e-9)) throw new ArgumentException("The four points do not span an area.");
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
