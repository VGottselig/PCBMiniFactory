using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace PCBMiniFactory.Machine
{
    /// <summary>
    /// Bereitet Fotos des Betts auf: gleicht das ungleichmäßige Licht aus, zieht weißes Papier auf Neutral, glättet das
    /// Rauschen und schärft Kanten. Details, die das Foto nicht enthält, kann das nicht zurückholen.
    /// </summary>
    public static class PhotoEnhancer
    {
        private const int Cell = 8;
        private const int Terms = 14;

        /// <param name="pixels">Vier Byte je Bildpunkt (B, G, R, A), Zeilen ohne Lücken. Bleibt unverändert.</param>
        public static byte[] Enhance(byte[] pixels, int width, int height)
        {
            if (pixels == null || pixels.Length != width * height * 4) throw new ArgumentException("Die Bilddaten passen nicht zur Bildgröße.", nameof(pixels));
            int w = width / Cell, h = height / Cell;
            if (w < 8 || h < 8) return (byte[])pixels.Clone();

            var cells = Shrink(pixels, width, w, h);
            var light = new double[3][];
            Parallel.For(0, 3, c => light[c] = FitLight(cells, c, w, h));
            var gain = Gain(cells, light, w, h);

            var flat = new float[3][];
            for (int c = 0; c < 3; c++) flat[c] = new float[width * height];
            Parallel.For(0, height, y =>
            {
                var b = new double[Terms];
                for (int x = 0; x < width; x++)
                {
                    Basis((x + 0.5) / width * 2 - 1, (y + 0.5) / height * 2 - 1, b);
                    for (int c = 0; c < 3; c++)
                        flat[c][y * width + x] = (float)Math.Clamp(pixels[(y * width + x) * 4 + c] * Factor(gain[c], light[c], b), 0, 255);
                }
            });
            return Sharpen(flat, pixels, width, height);
        }

        private static double Factor(double gain, double[] light, double[] basis)
        {
            double s = 0;
            for (int i = 0; i < Terms; i++) s += light[i] * basis[i];
            return Math.Clamp(gain * Math.Exp(-s), 0.4, 4);
        }

        /// <summary>Alle x^i·y^j mit 1 ≤ i + j ≤ 4.</summary>
        private static void Basis(double x, double y, double[] b)
        {
            int n = 0;
            double px = 1;
            for (int i = 0; i <= 4; i++, px *= x)
            {
                double py = 1;
                for (int j = 0; i + j <= 4; j++, py *= y)
                    if (i + j > 0) b[n++] = px * py;
            }
        }

        private static double[][] Shrink(byte[] pixels, int width, int w, int h)
        {
            var cells = new[] { new double[w * h], new double[w * h], new double[w * h] };
            Parallel.For(0, h, y =>
            {
                for (int x = 0; x < w; x++)
                    for (int c = 0; c < 3; c++)
                    {
                        int sum = 0;
                        for (int dy = 0; dy < Cell; dy++)
                            for (int dx = 0; dx < Cell; dx++) sum += pixels[((y * Cell + dy) * width + x * Cell + dx) * 4 + c];
                        cells[c][y * w + x] = sum / (double)(Cell * Cell);
                    }
            });
            return cells;
        }

        /// <summary>
        /// Lichtverlauf als Polynom vierten Grades im Logarithmus. Angepasst wird er nur an sanfte Helligkeitsänderungen;
        /// Kanten von Material und Teilen fallen dadurch von selbst heraus.
        /// </summary>
        private static double[] FitLight(double[][] cells, int channel, int w, int h)
        {
            const double gentle = 0.012;
            const double darkest = 45;
            var log = cells[channel].Select(v => Math.Log(v + 2)).ToArray();
            var basis = new double[w * h][];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++) Basis((x + 0.5) / w * 2 - 1, (y + 0.5) / h * 2 - 1, basis[y * w + x] = new double[Terms]);

            var rows = new List<(double[] A, double B)>();
            for (int y = 1; y < h - 1; y++)
                for (int x = 1; x < w - 1; x++)
                {
                    int i = y * w + x;
                    if ((cells[0][i] + cells[1][i] + cells[2][i]) / 3 < darkest) continue;
                    foreach (int step in new[] { 1, w })
                    {
                        var a = new double[Terms];
                        for (int k = 0; k < Terms; k++) a[k] = basis[i + step][k] - basis[i - step][k];
                        rows.Add((a, log[i + step] - log[i - step]));
                    }
                }

            var fit = new double[Terms];
            for (int pass = 0; pass < 25; pass++)
            {
                var m = new double[Terms, Terms + 1];
                foreach (var (a, b) in rows)
                {
                    double r = -b;
                    for (int k = 0; k < Terms; k++) r += a[k] * fit[k];
                    double q = 1 / (1 + r * r / (gentle * gentle));
                    q *= q;
                    for (int i = 0; i < Terms; i++)
                    {
                        double f = q * a[i];
                        for (int k = 0; k < Terms; k++) m[i, k] += f * a[k];
                        m[i, Terms] += f * b;
                    }
                }
                // Hält das Ergebnis im Zaum, wenn kaum helle Fläche da ist.
                for (int i = 0; i < Terms; i++) m[i, i] += 1e-3;
                fit = Solve(m);
            }
            return fit;
        }

        /// <summary>Gauß ohne Pivot; die Matrix ist symmetrisch und positiv.</summary>
        private static double[] Solve(double[,] m)
        {
            for (int col = 0; col < Terms; col++)
                for (int r = 0; r < Terms; r++)
                {
                    if (r == col) continue;
                    double f = m[r, col] / m[col, col];
                    for (int k = col; k <= Terms; k++) m[r, k] -= f * m[col, k];
                }
            return Enumerable.Range(0, Terms).Select(i => m[i, Terms] / m[i, i]).ToArray();
        }

        /// <summary>Verstärkung je Farbe. Ist genug Papier im Bild, wird es hellgrau und neutral, sonst zählt nur die Helligkeit.</summary>
        private static double[] Gain(double[][] cells, double[][] light, int w, int h)
        {
            const double paper = 225;
            var flat = new double[w * h][];
            var b = new double[Terms];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    Basis((x + 0.5) / w * 2 - 1, (y + 0.5) / h * 2 - 1, b);
                    int i = y * w + x;
                    flat[i] = Enumerable.Range(0, 3).Select(c => cells[c][i] * Factor(1, light[c], b)).ToArray();
                }
            double bright = flat.Select(p => p.Average()).OrderBy(v => v).ElementAt((int)(flat.Length * 0.9));
            double all = 215 / Math.Max(bright, 1);

            // Papier ist hell und unter diesem Licht eher bläulich; Holz ist gelblich.
            var pale = flat.Where(p => p[0] >= p[2] * 0.98 && p.Max() - p.Min() < 0.3 * p.Max() && p.Average() * all > 120).OrderBy(p => p.Average()).ToList();
            if (pale.Count < flat.Length / 20) return new[] { all, all, all };
            // Die häufigste Helligkeit: das engste Fenster mit einem Drittel der Zellen.
            int n = pale.Count / 3;
            int start = Enumerable.Range(0, pale.Count - n).OrderBy(i => pale[i + n].Average() / pale[i].Average()).First();
            var window = pale.GetRange(start, n + 1);
            return Enumerable.Range(0, 3).Select(c => paper / window.Select(p => p[c]).OrderBy(v => v).ElementAt(n / 2)).ToArray();
        }

        private static byte[] Sharpen(float[][] flat, byte[] source, int width, int height)
        {
            var smooth = new float[3][];
            for (int c = 0; c < 3; c++) smooth[c] = new float[width * height];
            // Glättet nur unter ähnlich hellen Nachbarn, Kanten bleiben stehen.
            Parallel.For(0, height, y =>
            {
                for (int x = 0; x < width; x++)
                {
                    int i = y * width + x;
                    float weight = 0, s0 = 0, s1 = 0, s2 = 0, mid = flat[0][i] + flat[1][i] + flat[2][i];
                    for (int yy = Math.Max(0, y - 2); yy <= Math.Min(height - 1, y + 2); yy++)
                        for (int xx = Math.Max(0, x - 2); xx <= Math.Min(width - 1, x + 2); xx++)
                        {
                            int k = yy * width + xx;
                            float d = (flat[0][k] + flat[1][k] + flat[2][k] - mid) / 30;
                            float q = 1 / (1 + d * d * d * d);
                            weight += q;
                            s0 += q * flat[0][k];
                            s1 += q * flat[1][k];
                            s2 += q * flat[2][k];
                        }
                    smooth[0][i] = s0 / weight;
                    smooth[1][i] = s1 / weight;
                    smooth[2][i] = s2 / weight;
                }
            });
            var gray = new float[width * height];
            for (int i = 0; i < gray.Length; i++) gray[i] = (smooth[0][i] + smooth[1][i] + smooth[2][i]) / 3;
            var fine = Blur(gray, width, height, 2);
            var wide = Blur(gray, width, height, 6);

            var result = new byte[source.Length];
            Parallel.For(0, height, y =>
            {
                for (int x = 0; x < width; x++)
                {
                    int i = y * width + x;
                    float edge = gray[i] - fine[i];
                    edge = Math.Sign(edge) * Math.Max(Math.Abs(edge) - 0.8f, 0);
                    float add = 1.3f * edge + 0.3f * (gray[i] - wide[i]);
                    for (int c = 0; c < 3; c++) result[i * 4 + c] = (byte)Math.Clamp(Math.Round(smooth[c][i] + add), 0, 255);
                    result[i * 4 + 3] = source[i * 4 + 3];
                }
            });
            return result;
        }

        /// <summary>Gaußscher Weichzeichner, am Rand mit dem letzten Bildpunkt fortgesetzt.</summary>
        private static float[] Blur(float[] image, int width, int height, double sigma)
        {
            int r = (int)Math.Ceiling(3 * sigma);
            var k = Enumerable.Range(-r, 2 * r + 1).Select(i => Math.Exp(-i * i / (2 * sigma * sigma))).ToArray();
            var kernel = k.Select(v => (float)(v / k.Sum())).ToArray();
            float[] Pass(float[] from, bool horizontal)
            {
                var to = new float[from.Length];
                Parallel.For(0, height, y =>
                {
                    for (int x = 0; x < width; x++)
                    {
                        float s = 0;
                        for (int i = -r; i <= r; i++)
                            s += kernel[i + r] * (horizontal
                                ? from[y * width + Math.Clamp(x + i, 0, width - 1)]
                                : from[Math.Clamp(y + i, 0, height - 1) * width + x]);
                        to[y * width + x] = s;
                    }
                });
                return to;
            }
            return Pass(Pass(image, true), false);
        }
    }
}
