using PCBMiniFactory.Core;
using PCBMiniFactory.Machine;
using System;
using System.Linq;
using Xunit;

namespace PCBMiniFactory.Tests
{
    /// <summary>Nahaufnahmen: Umrechnung für eine andere Kameraposition und Aufbereitung. Ohne Maschine.</summary>
    public class DetailPhotoTests
    {
        private static readonly BedMapping Mapping = new(
            new Point2D[] { new(363, 508), new(657, 501), new(665, 777), new(370, 782) },
            new Point2D[] { new(122, 228), new(222, 228), new(222, 128), new(122, 128) });

        private static readonly Point2D Calibrated = new(172, 177.15);

        private static BedMapping At(double headX, double headY, double z) =>
            Mapping.From(Calibrated, 276.8, new Point2D(headX - 60, headY - 0.85), z - 13.2);

        // Das Ende der gelaserten Linie auf dem Papier, in den Fotos vom 23.12.2026 abgelesen (Kopf X 299,7 / Y 183).
        [Theory]
        [InlineData(200, 356.9, 603.3)]
        [InlineData(150, 300.1, 589.5)]
        [InlineData(120, 240.3, 573.5)]
        [InlineData(90, 133.7, 544.5)]
        public void RealPhotos_ShowTheSameSpotAtTheSamePlace(double z, double x, double y)
        {
            var expected = Mapping.ToBed(new Point2D(606.1, 598.9));
            var seen = At(299.7, 183, z).ToBed(new Point2D(x, y));
            Assert.InRange(seen.X - expected.X, -0.8, 0.8);
            Assert.InRange(seen.Y - expected.Y, -0.8, 0.8);
        }

        [Fact]
        public void SamePosition_ChangesNothing_AndBothDirectionsFit()
        {
            var p = new Point2D(250, 90);
            var same = At(232, 178, 290).ToPixel(p);
            Assert.Equal(Mapping.ToPixel(p).X, same.X, 6);
            Assert.Equal(Mapping.ToPixel(p).Y, same.Y, 6);

            var near = At(299.7, 183, 120).With(new BedCorrection { X = new[] { 1, 0.5, 0, 0.3, 0, 0 }, Y = new[] { -0.5, 0, 0.4, 0, 0, 0.2 } });
            var back = near.ToBed(near.ToPixel(new Point2D(230, 200)));
            Assert.Equal(230, back.X, 3);
            Assert.Equal(200, back.Y, 3);
        }

        [Fact]
        public void Visible_IsAFewCentimetresAroundTheCamera()
        {
            var area = At(299.7, 183, 120).Visible(1024, 1280);
            Assert.InRange(area.Width, 125, 150);
            Assert.InRange(area.Height, 160, 190);
            Assert.InRange((area.MinX + area.MaxX) / 2, 230, 250);
            Assert.InRange((area.MinY + area.MaxY) / 2, 170, 195);
        }

        [Fact]
        public void Enhance_EvensOutTheLight_AndKeepsDarkParts()
        {
            const int w = 512, h = 640;
            var photo = new byte[w * h * 4];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    // Links hell, rechts dunkel, bläulich; in der Mitte ein dunkles Teil.
                    double light = 170 - 90.0 * x / w;
                    if (x > 220 && x < 290 && y > 280 && y < 360) light *= 0.2;
                    int i = (y * w + x) * 4;
                    (photo[i], photo[i + 1], photo[i + 2], photo[i + 3]) = ((byte)(light * 1.1), (byte)light, (byte)(light * 0.95), 255);
                }

            var result = PhotoEnhancer.Enhance(photo, w, h);

            byte[] Pixel(int x, int y) => result.Skip((y * w + x) * 4).Take(4).ToArray();
            foreach (var p in new[] { Pixel(40, 100), Pixel(256, 100), Pixel(470, 540) })
            {
                Assert.All(p.Take(3), v => Assert.InRange(v, 205, 245));
                Assert.InRange(p.Take(3).Max() - p.Take(3).Min(), 0, 12);
            }
            Assert.All(Pixel(255, 320).Take(3), v => Assert.InRange(v, 0, 90));
        }

        [Fact]
        public void Enhance_BlackOrTinyPhoto_DoesNotFail()
        {
            Assert.Equal(128 * 128 * 4, PhotoEnhancer.Enhance(new byte[128 * 128 * 4], 128, 128).Length);
            Assert.Equal(400, PhotoEnhancer.Enhance(new byte[400], 10, 10).Length);
            Assert.Throws<ArgumentException>(() => PhotoEnhancer.Enhance(new byte[3], 10, 10));
        }
    }
}
