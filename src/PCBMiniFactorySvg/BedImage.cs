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
        public static BedImage From(BedPhoto photo, Bounds2D area)
        {
            byte[] pixels;
            int width, height;
            using (var stream = new MemoryStream(photo.Jpeg))
            using (var source = new Bitmap(stream))
            {
                (width, height) = (source.Width, source.Height);
                var data = source.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
                pixels = new byte[width * height * 4];
                Marshal.Copy(data.Scan0, pixels, 0, pixels.Length);
                source.UnlockBits(data);
            }
            var flat = photo.Mapping.Rectify(pixels, width, height, area, PixelsPerMm, Brightness);
            var image = new Bitmap(flat.Width, flat.Height, PixelFormat.Format32bppArgb);
            var target = image.LockBits(new Rectangle(0, 0, flat.Width, flat.Height), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
            Marshal.Copy(flat.Pixels, 0, target.Scan0, flat.Pixels.Length);
            image.UnlockBits(target);
            return new BedImage(image, area);
        }
    }
}