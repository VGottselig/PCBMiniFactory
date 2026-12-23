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
static Brush Down(string top, string bottom) =>
    new LinearGradientBrush((Color)ColorConverter.ConvertFromString(top), (Color)ColorConverter.ConvertFromString(bottom), 90);

// Laserkopf oben, Strahl und Brennpunkt bei (x, y).
static void Laser(DrawingContext d, double x, double y, bool small)
{
    d.DrawLine(P("#FF3B2E", small ? 7 : 4.5), new Point(x, 24), new Point(x, y));
    d.DrawEllipse(B("#66FFD36B"), null, new Point(x, y), small ? 13 : 11, small ? 13 : 11);
    d.DrawEllipse(B("#FFF3C4"), null, new Point(x, y), small ? 6 : 4.5, small ? 6 : 4.5);
    d.DrawGeometry(B("#26303C"), small ? null : P("#FFFFFF", 1.6), Geometry.Parse(FormattableString.Invariant($"M{x - 13},4 H{x + 13} V18 L{x + 6},27 H{x - 6} L{x - 13},18 Z")));
}

// Platine: Chip, goldene Leiterbahnen, der Laser zieht gerade eine davon.
static void Board(DrawingContext d, bool small)
{
    d.DrawRoundedRectangle(Down("#35B36E", "#177A45"), null, new Rect(2, 2, 96, 96), 18, 18);
    var gold = P("#FFD45C", small ? 9 : 5.5);
    if (small)
    {
        d.DrawGeometry(null, gold, Geometry.Parse("M18,80 H42 L64,58"));
        d.DrawEllipse(B("#177A45"), P("#FFD45C", 7), new Point(20, 80), 8, 8);
        Laser(d, 64, 58, true);
        return;
    }
    d.DrawGeometry(null, gold, Geometry.Parse("M16,84 H46 L66,64 M16,66 H30 M16,48 H30 M16,30 H30 M66,84 H84"));
    foreach (var (x, y) in new[] { (16, 84), (16, 66), (16, 48), (16, 30), (84, 84), (66, 84) })
        d.DrawEllipse(B("#177A45"), P("#FFD45C", 4), new Point(x, y), 5, 5);
    d.DrawRoundedRectangle(B("#22303A"), null, new Rect(28, 24, 22, 48), 3, 3);
    d.DrawEllipse(B("#7C8B99"), null, new Point(34, 30), 2.4, 2.4);
    Laser(d, 66, 64, false);
}

// Holzbrett: Der Laser brennt eine Kurve mit Anfasspunkten hinein.
static void Vector(DrawingContext d, bool small)
{
    d.DrawRoundedRectangle(Down("#F2C88C", "#CF9350"), null, new Rect(2, 2, 96, 96), 18, 18);
    if (small)
    {
        d.DrawGeometry(null, P("#4A2A12", 10), Geometry.Parse("M18,82 C22,44 44,50 62,62"));
        Laser(d, 62, 62, true);
        return;
    }
    d.DrawGeometry(null, P("#B97E3F", 2.4), Geometry.Parse("M3,34 C30,28 40,38 97,30 M3,54 C24,58 60,48 97,56 M3,92 C40,86 70,94 96,88"));
    d.DrawGeometry(null, P("#FFF1DC", 3.4), Geometry.Parse("M60,62 C70,70 78,82 86,82"));
    d.DrawGeometry(null, P("#4A2A12", 6.5), Geometry.Parse("M15,83 C18,46 38,46 60,62"));
    foreach (var (x, y) in new[] { (15, 83), (86, 82) })
        d.DrawRectangle(B("#FFFFFF"), P("#2F7FEA", 3.4), new Rect(x - 6, y - 6, 12, 12));
    Laser(d, 60, 62, false);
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
