#:property PublishAot=false
#:project ../src/PCBMiniFactory.Machine/PCBMiniFactory.Machine.csproj
// Try it on the real printer, for the token see docs/Snapmaker-A350T.md:
//   dotnet run tools/snapmaker-live.cs -- <address> <token> status           read only
//   dotnet run tools/snapmaker-live.cs -- <address> <token> photo image.jpg  CAUTION: head moves
//   dotnet run tools/snapmaker-live.cs -- <address> <token> focus            CAUTION: head moves to focus for 3 mm
using PCBMiniFactory.Machine;
using PCBMiniFactory.Core;
try
{
    await using var c = new SnapmakerConnection(args[0], args[1]);
    await c.ConnectAsync();
    Console.WriteLine(await c.GetStatusAsync());
    if (args[2] == "status") return;
    var t = System.Diagnostics.Stopwatch.StartNew();
    if (args[2] == "photo")
    {
        var p = await c.TakePhotoAsync();
        await File.WriteAllBytesAsync(args[3], p.Jpeg);
        Console.WriteLine($"Photo {p.Jpeg.Length} B in {t.Elapsed.TotalSeconds:0.0} s, head at pixel {p.Mapping.ToPixel(new Point2D(232, 178))}");
    }
    else if (args[2] == "focus") Console.WriteLine($"Target Z {await c.MoveToFocusAsync(3)} in {t.Elapsed.TotalSeconds:0.0} s");
    Console.WriteLine(await c.GetStatusAsync());
    await Task.Delay(3000);
    Console.WriteLine(await c.GetStatusAsync());
}
catch (MachineConnectionException ex) { Console.WriteLine(ex.Problem + ": " + ex.Message); }
