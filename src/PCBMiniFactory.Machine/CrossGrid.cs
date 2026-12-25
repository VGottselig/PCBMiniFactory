using PCBMiniFactory.Core;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace PCBMiniFactory.Machine
{
    /// <summary>
    /// Grid of separate crosses for calibrating the camera: generates the laser job and finds the crosses in the photo again.
    /// The crosses do not touch, so the paper stays in one piece.
    /// </summary>
    public static class CrossGrid
    {
        public const double Spacing = 40;

        private const double Arm = 5;

        public static IReadOnlyList<Point2D> Centers(Bounds2D bed)
        {
            var list = new List<Point2D>();
            bool back = false;
            for (double y = bed.MinY + 15; y <= bed.MaxY - 15 + 1e-6; y += Spacing, back = !back)
            {
                var row = new List<Point2D>();
                for (double x = bed.MinX + 20; x <= bed.MaxX - 20 + 1e-6; x += Spacing) row.Add(new Point2D(x, y));
                if (back) row.Reverse();
                list.AddRange(row);
            }
            return list;
        }

        /// <summary>Job for <see cref="LaserStart"/>.</summary>
        /// <exception cref="ArgumentException">A value is outside the allowed range.</exception>
        /// <param name="origin">Work origin on the bed.</param>
        public static GCodeFile Build(MachineProfile profile, Bounds2D bed, Point2D origin, CrossGridSettings settings)
        {
            if (settings.Problem() is string problem) throw new ArgumentException(problem);
            bool fanOn = settings.Fan == FanState.On;
            string fanOff = fanOn || profile.ExhaustOffCommand().Length == 0 ? "" : "\n" + profile.ExhaustOffCommand();
            var p = profile.ForDirectStart(settings.PaperThickness) with
            {
                LaserPower = (int)Math.Round(255 * settings.Power / 100.0),
                TravelFeed = settings.TravelFeed,
                LaserOffset = default,
                LaserEndAtCenter = false,
                ExhaustOnAtStart = fanOn,
                StartCommands = profile.StartCommands + fanOff,
            };
            var lines = new List<Polyline>();
            foreach (var c in Centers(bed))
            {
                double x = c.X - origin.X, y = c.Y - origin.Y;
                lines.Add(new Polyline(new[] { new Point2D(x - Arm, y), new Point2D(x + Arm, y) }));
                lines.Add(new Polyline(new[] { new Point2D(x, y - Arm), new Point2D(x, y + Arm) }));
            }
            return GCodeFile.Build(p, m => LaserJob.Run(m, new[] { new LaserPass(lines, settings.PaperThickness) }, settings.Feed, constantPower: true));
        }

        /// <summary>Looks for each cross within 6 mm. Crosses with a missing stroke are skipped.</summary>
        /// <param name="pixels">Photo, four bytes per pixel (B, G, R, A).</param>
        /// <param name="mapping">Calibration of the device without correction.</param>
        public static IReadOnlyList<CrossMatch> Find(byte[] pixels, int width, int height, BedMapping mapping, Bounds2D bed)
        {
            const double scale = 5;
            const int search = 30;
            const double minContrast = 4;
            var flat = mapping.Rectify(pixels, width, height, bed, scale);

            double Gray(int x, int y)
            {
                if (x < 0 || y < 0 || x >= flat.Width || y >= flat.Height) return double.NaN;
                int i = (y * flat.Width + x) * 4;
                return flat.Pixels[i + 3] == 0 ? double.NaN : (flat.Pixels[i] + flat.Pixels[i + 1] + flat.Pixels[i + 2]) / 3.0;
            }

            // How much darker a stroke is than the paper 1.2 mm beside it; the centre of the cross does not count.
            double Stroke(int cx, int cy, bool horizontal)
            {
                double sum = 0;
                int n = 0;
                for (int k = -24; k <= 24; k++)
                {
                    if (Math.Abs(k) < 8) continue;
                    sum += horizontal
                        ? (Gray(cx + k, cy - 6) + Gray(cx + k, cy + 6)) / 2 - Gray(cx + k, cy)
                        : (Gray(cx - 6, cy + k) + Gray(cx + 6, cy + k)) / 2 - Gray(cx, cy + k);
                    n++;
                }
                return sum / n;
            }

            double Score(int cx, int cy)
            {
                double s = Stroke(cx, cy, true) + Stroke(cx, cy, false);
                return double.IsNaN(s) ? double.NegativeInfinity : s;
            }

            // Vertex of the parabola through three neighbouring values: more precise than one pixel.
            static double Peak(double l, double m, double r)
            {
                double q = l - 2 * m + r;
                return double.IsFinite(q) && Math.Abs(q) > 1e-9 ? Math.Clamp(0.5 * (l - r) / q, -0.5, 0.5) : 0;
            }

            return Centers(bed).AsParallel().AsOrdered().Select(c =>
            {
                int cx = (int)Math.Round((c.X - bed.MinX) * scale), cy = (int)Math.Round((bed.MaxY - c.Y) * scale);
                double best = double.NegativeInfinity;
                int bx = 0, by = 0;
                for (int dy = -search; dy <= search; dy++)
                    for (int dx = -search; dx <= search; dx++)
                    {
                        double s = Score(cx + dx, cy + dy);
                        if (s > best) (best, bx, by) = (s, dx, dy);
                    }
                // At the edge of the search area it is usually a paper edge.
                bool found = Math.Abs(bx) < search && Math.Abs(by) < search
                    && Stroke(cx + bx, cy + by, true) >= minContrast && Stroke(cx + bx, cy + by, false) >= minContrast;
                if (!found) return (CrossMatch?)null;
                double px = bx + Peak(Score(cx + bx - 1, cy + by), best, Score(cx + bx + 1, cy + by));
                double py = by + Peak(Score(cx + bx, cy + by - 1), best, Score(cx + bx, cy + by + 1));
                return new CrossMatch(c, new Point2D(c.X + px / scale, c.Y - py / scale));
            }).Where(m => m != null).Select(m => m.Value).ToList();
        }
    }
}