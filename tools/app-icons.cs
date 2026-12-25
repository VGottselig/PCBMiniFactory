#:property TargetFramework=net10.0-windows
#:property UseWPF=true
#:property PublishAot=false
// Zeichnet die Programmsymbole beider Apps: dotnet run tools/app-icons.cs -- <Repo-Ordner>
// Bis 24 Pixel mit weniger Einzelheiten, sonst verschwimmt es in der Taskleiste.
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

int[] sizes = { 16, 24, 32, 48, 64, 128, 256 };
string root = args.Length > 0 ? args[0] : ".";
var thread = new Thread(() =>
{
    Write(Path.Combine(root, "src/PCBMiniFactoryGUI/app.ico"), Board);
    Write(Path.Combine(root, "src/PCBMiniFactorySvg/app.ico"), Vector);
});
thread.SetApartmentState(ApartmentState.STA);
thread.Start();
thread.Join();

static Brush B(string hex) => new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
static Pen P(string hex, double width) => new Pen(B(hex), width) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
// Dunkle Kachel. Der hellere Rand hebt sie von einer dunklen Taskleiste ab.
static void Tile(DrawingContext d, bool small) =>
    d.DrawRoundedRectangle(B("#1F2937"), P("#46556A", small ? 4 : 2), new Rect(3, 3, 94, 94), 22, 22);

// Laserkopf oben, sein Strahl trifft das Motiv bei (x, y).
static void Laser(DrawingContext d, bool small, double x, double y)
{
    d.DrawLine(P("#FF5A4F", small ? 9 : 6), new Point(x, 34), new Point(x, y));
    d.DrawEllipse(B("#FF5A4F"), null, new Point(x, y), small ? 9 : 6.5, small ? 9 : 6.5);
    d.PushTransform(new TranslateTransform(x, 0));
    d.DrawGeometry(B("#FFFFFF"), P("#FFFFFF", 4), Geometry.Parse("M-11,14 H11 V24 L5,31 H-5 L-11,24 Z"));
    d.Pop();
}

// Platine: Leiterbahnen mit Lötauge.
static void Board(DrawingContext d, bool small)
{
    Tile(d, small);
    var white = P("#FFFFFF", small ? 9 : 6);
    d.DrawGeometry(null, white, Geometry.Parse("M32,78 H42 L60,58"));
    d.DrawEllipse(null, white, new Point(22, 78), 8, 8);
    if (!small) d.DrawGeometry(null, white, Geometry.Parse("M22,54 H34 M22,34 H34"));
    Laser(d, small, 60, 58);
}

// SVG: ein Puzzleteil wird ausgeschnitten. Blau, damit es in der Taskleiste nicht wie die Platinen-App aussieht.
static void Vector(DrawingContext d, bool small)
{
    Tile(d, small);
    d.DrawGeometry(B(small ? "#4C9AFF" : "#294B7A"), P("#4C9AFF", small ? 3 : 5),
        Geometry.Parse("M16,42 H31 C26,30 50,30 45,42 H62 V57 C75,51 75,76 62,70 V86 H16 V70 C28,76 28,51 16,57 Z"));
    Laser(d, small, 71, 57);
}

void Write(string path, Action<DrawingContext, bool> draw)
{
    var images = new List<byte[]>();
    foreach (int size in sizes)
    {
        var visual = new DrawingVisual();
        using (var d = visual.RenderOpen())
        {
            d.PushTransform(new ScaleTransform(size / 100.0, size / 100.0));
            draw(d, size <= 24);
        }
        var bitmap = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = new MemoryStream();
        png.Save(stream);
        images.Add(stream.ToArray());
    }
    using var file = new BinaryWriter(File.Create(path));
    file.Write((short)0); file.Write((short)1); file.Write((short)sizes.Length);
    int offset = 6 + 16 * sizes.Length;
    for (int i = 0; i < sizes.Length; i++)
    {
        byte edge = (byte)(sizes[i] == 256 ? 0 : sizes[i]);
        file.Write(edge); file.Write(edge); file.Write((short)0); file.Write((short)1); file.Write((short)32);
        file.Write(images[i].Length); file.Write(offset);
        offset += images[i].Length;
    }
    foreach (var image in images) file.Write(image);
    Console.WriteLine(path);
}
