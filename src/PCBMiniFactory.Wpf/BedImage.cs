using PCBMiniFactory.Core;
using PCBMiniFactory.Machine;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;

namespace PCBMiniFactory.Wpf
{
    /// <summary>Photo of the bed as a top view to scale.</summary>
    /// <param name="Area">Area shown, in machine coordinates.</param>
    internal sealed record BedImage(Bitmap Image, Bounds2D Area)
    {
        // Slightly finer than the photo (about 2.9 pixels per mm).
        private const double PixelsPerMm = 4;

        // Close-up: about 7.5 pixels per mm.
        private const double DetailPixelsPerMm = 8;

        /// <exception cref="System.ArgumentException">The data is not an image.</exception>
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

        /// <summary>Photo of the whole bed, enhanced.</summary>
        /// <exception cref="System.ArgumentException">The data is not an image.</exception>
        public static BedImage From(byte[] jpeg, BedMapping mapping, Bounds2D area)
        {
            var (pixels, width, height) = Decode(jpeg);
            return From(mapping.Rectify(PhotoEnhancer.Enhance(pixels, width, height), width, height, area, PixelsPerMm), area);
        }

        /// <summary>Close-up, enhanced and as far as it lies on the bed.</summary>
        /// <exception cref="System.ArgumentException">The data is not an image.</exception>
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