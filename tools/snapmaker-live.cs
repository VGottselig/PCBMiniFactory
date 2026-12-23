#:property PublishAot=false
#:project ../src/PCBMiniFactory.Machine/PCBMiniFactory.Machine.csproj
// Probe am echten Drucker, Token siehe docs/Snapmaker-A350T.md:
//   dotnet run tools/snapmaker-live.cs -- <token> status          nur lesen
//   dotnet run tools/snapmaker-live.cs -- <token> photo bild.jpg  ACHTUNG: Kopf fährt
//   dotnet run tools/snapmaker-live.cs -- <token> focus           ACHTUNG: Kopf fährt auf Fokus für 3 mm
using PCBMiniFactory.Machine;
using PCBMiniFactory.Core;
try
{
    await using var c = new SnapmakerConnection("snapmaker.local", args[0]);
    await c.ConnectAsync();
    Console.WriteLine(await c.GetStatusAsync());
    if (args[1] == "status") return;
    var t = System.Diagnostics.Stopwatch.StartNew();
    if (args[1] == "photo")
    {
        var p = await c.TakePhotoAsync();
        await File.WriteAllBytesAsync(args[2], p.Jpeg);
        Console.WriteLine($"Foto {p.Jpeg.Length} B in {t.Elapsed.TotalSeconds:0.0} s, Kopf bei Pixel {p.Mapping.ToPixel(new Point2D(232, 178))}");
    }
    else if (args[1] == "focus") Console.WriteLine($"Ziel Z {await c.MoveToFocusAsync(3)} in {t.Elapsed.TotalSeconds:0.0} s");
    Console.WriteLine(await c.GetStatusAsync());
    await Task.Delay(3000);
    Console.WriteLine(await c.GetStatusAsync());
}
catch (MachineConnectionException ex) { Console.WriteLine(ex.Problem + ": " + ex.Message); }
