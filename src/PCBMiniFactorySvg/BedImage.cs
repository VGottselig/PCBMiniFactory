using PCBMiniFactory.Core;
using PCBMiniFactory.Machine;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;

namespace PCBMiniFactorySvg
{
    /// <summary>Foto des Betts als Draufsicht im Maßstab.</summary>
    /// <param name="Area">Gezeigter Bereich in Maschinenkoordinaten.</param>
    internal sealed record BedImage(Bitmap Image, Bounds2D Area)
    {
        // Etwas feiner als das Foto (rund 2,9 Punkte je mm).
        private const double PixelsPerMm = 4;
        private const double Brightness = 0.55;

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

        /// <exception cref="System.ArgumentException">Die Daten sind kein Bild.</exception>
        public static BedImage From(byte[] jpeg, BedMapping mapping, Bounds2D area)
        {
            var (pixels, width, height) = Decode(jpeg);
            var flat = mapping.Rectify(pixels, width, height, area, PixelsPerMm, Brightness);
            var image = new Bitmap(flat.Width, flat.Height, PixelFormat.Format32bppArgb);
            var target = image.LockBits(new Rectangle(0, 0, flat.Width, flat.Height), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
            Marshal.Copy(flat.Pixels, 0, target.Scan0, flat.Pixels.Length);
            image.UnlockBits(target);
            return new BedImage(image, area);
        }
    }
}