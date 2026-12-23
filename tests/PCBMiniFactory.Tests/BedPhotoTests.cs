using PCBMiniFactory.Core;
using PCBMiniFactory.Machine;
using System;
using Xunit;

namespace PCBMiniFactory.Tests
{
    /// <summary>Bettfoto als Unterlage: Entzerrung und Lage des Nullpunkts. Ohne Maschine.</summary>
    public class BedPhotoTests
    {
        // Kalibrierung vom 23.12.2026 (docs/snapmaker/kamera-kalibrierung-2026-12-23.json).
        private static readonly BedMapping Mapping = new(
            new Point2D[] { new(363, 508), new(657, 501), new(665, 777), new(370, 782) },
            new Point2D[] { new(122, 228), new(222, 228), new(222, 128), new(122, 128) });

        [Fact]
        public void Rectify_PutsAPhotoSpotAtItsPlaceOnTheBed()
        {
            const int w = 1024, h = 1280;
            var photo = new byte[w * h * 4];
            // Heller Fleck an der linken oberen Ecke des Kalibrierquadrats, auf dem Bett X 122 / Y 228.
            for (int y = 505; y <= 511; y++)
                for (int x = 360; x <= 366; x++)
                    photo[(y * w + x) * 4 + 2] = 200;

            var flat = Mapping.Rectify(photo, w, h, new Bounds2D(0, 0, 320, 350), 2, 0.5);

            Assert.Equal((640, 700), (flat.Width, flat.Height));
            int At(double bedX, double bedY) => ((int)((350 - bedY) * 2) * flat.Width + (int)(bedX * 2)) * 4;
            Assert.Equal(100, flat.Pixels[At(122, 228) + 2]);
            Assert.Equal(255, flat.Pixels[At(122, 228) + 3]);
            Assert.Equal(0, flat.Pixels[At(127, 228) + 2]);
            Assert.Equal(0, flat.Pixels[At(122, 223) + 2]);
        }

        [Fact]
        public void Rectify_OutsideThePhoto_IsTransparent()
        {
            var flat = Mapping.Rectify(new byte[1024 * 1280 * 4], 1024, 1280, new Bounds2D(-100, 100, -50, 150), 1);
            Assert.All(flat.Pixels, b => Assert.Equal(0, b));
        }

        [Fact]
        public void Rectify_WrongSize_IsRefused() =>
            Assert.Throws<ArgumentException>(() => Mapping.Rectify(new byte[10], 1024, 1280, new Bounds2D(0, 0, 10, 10), 1));

        private static MachineStatus Status(double x, double y, double originX, double originY, bool? homed = true) => new(MachineState.Idle, "IDLE")
        {
            Homed = homed,
            Position = new MachinePosition(x, y, 0),
            MachinePosition = new MachinePosition(x + originX, y + originY, 0),
        };

        [Fact]
        public void Origin_IsTakenOnlyWhenItRepeats()
        {
            var tracker = new OriginTracker();
            // Der Kopf darf dabei fahren, nur der Nullpunkt muss gleich bleiben.
            for (int i = 0; i < OriginTracker.Repeats - 1; i++) tracker.Update(Status(i, 2 * i, 102.5, 123.5));
            Assert.Null(tracker.Origin);
            tracker.Update(Status(50, 50, 102.5, 123.5));
            Assert.Equal(new Point2D(102.5, 123.5), tracker.Origin.Value);
        }

        [Fact]
        public void Origin_IgnoresTheShortJumpAfterG54()
        {
            var tracker = new OriginTracker();
            for (int i = 0; i < OriginTracker.Repeats; i++) tracker.Update(Status(0, 0, 100, 50));
            for (int i = 0; i < 3; i++) tracker.Update(Status(0, 0, 0, 0));
            tracker.Update(null);
            tracker.Update(Status(0, 0, 0, 0, homed: false));
            Assert.Equal(new Point2D(100, 50), tracker.Origin.Value);
            for (int i = 0; i < OriginTracker.Repeats; i++) tracker.Update(Status(0, 0, 80, 60));
            Assert.Equal(new Point2D(80, 60), tracker.Origin.Value);
            tracker.Reset();
            Assert.Null(tracker.Origin);
        }
    }
}