using PCBMiniFactory.Core;
using PCBMiniFactory.Machine;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;

namespace PCBMiniFactory.Wpf
{
    /// <summary>Foto des Betts als Draufsicht im Maßstab.</summary>
    /// <param name="Area">Gezeigter Bereich in Maschinenkoordinaten.</param>
    internal sealed record BedImage(Bitmap Image, Bounds2D Area)
    {
        // Etwas feiner als das Foto (rund 2,9 Punkte je mm).
        private const double PixelsPerMm = 4;

        // Nahaufnahme: rund 7,5 Punkte je mm.
        private const double DetailPixelsPerMm = 8;

        /// <exception cref="System.ArgumentException">Die Daten sind kein Bild.</exception>
        public static (byte[] Pixels, int Width, int Height) Decode(byte[] jpeg)
        {
            using (var stream = new MemoryStream(jpeg))
            using (var source = new Bitmap(stream))
            {
                int width = source.Width, height = source.Height;
                var data = source.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
                var pixels = new byte[width * height * 4];
                Marshal.Copy(data.Scan0, pixels, 0, pixels.Length);
                source.UnlockBits(data);
                return (pixels, width, height);
            }
        }

        /// <summary>Foto des ganzen Betts, aufbereitet.</summary>
        /// <exception cref="System.ArgumentException">Die Daten sind kein Bild.</exception>
        public static BedImage From(byte[] jpeg, BedMapping mapping, Bounds2D area)
        {
            var (pixels, width, height) = Decode(jpeg);
            return From(mapping.Rectify(PhotoEnhancer.Enhance(pixels, width, height), width, height, area, PixelsPerMm), area);
        }

        /// <summary>Nahaufnahme, aufbereitet und so weit sie auf dem Bett liegt.</summary>
        /// <exception cref="System.ArgumentException">Die Daten sind kein Bild.</exception>
        public static BedImage Detail(byte[] jpeg, BedMapping mapping, Bounds2D bed)
        {
            var (pixels, width, height) = Decode(jpeg);
            var seen = mapping.Visible(width, height);
            var area = new Bounds2D(System.Math.Max(seen.MinX, bed.MinX), System.Math.Max(seen.MinY, bed.MinY),
                System.Math.Min(seen.MaxX, bed.MaxX), System.Math.Min(seen.MaxY, bed.MaxY));
            return From(mapping.Rectify(PhotoEnhancer.Enhance(pixels, width, height), width, height, area, DetailPixelsPerMm), area);
        }

        private static BedImage From((byte[] Pixels, int Width, int Height) flat, Bounds2D area)
        {
            var image = new Bitmap(flat.Width, flat.Height, PixelFormat.Format32bppArgb);
            var target = image.LockBits(new Rectangle(0, 0, flat.Width, flat.Height), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
            Marshal.Copy(flat.Pixels, 0, target.Scan0, flat.Pixels.Length);
            image.UnlockBits(target);
            return new BedImage(image, area);
        }
    }
}