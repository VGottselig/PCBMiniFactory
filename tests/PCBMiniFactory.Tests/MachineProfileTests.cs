using PCBMiniFactory.Core;
using PCBMiniFactory.Machine;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;

namespace PCBMiniFactory.Tests
{
    public class MachineProfileTests
    {
        private static readonly Polyline Square = new Polyline(new List<Point2D>
        {
            new Point2D(5, 5), new Point2D(15, 5), new Point2D(15, 15), new Point2D(5, 15), new Point2D(5, 5),
        });

        private static IReadOnlyList<string> Laser(MachineProfile profile)
        {
            var buffer = new GCodeBuffer();
            LaserJob.Run(new GCodeMachine(profile, buffer), new[] { Square }, 300);
            return buffer.Lines;
        }

        /// <summary>Ein Profil wie für eine GRBL-Maschine, ohne Kommentare und ohne Marlin-Befehle.</summary>
        private static MachineProfile Grbl => MachineProfile.Default with
        {
            Name = "GRBL",
            StartCommands = "G21\nG90",
            EndCommands = "M5\nM2",
            FeedCommand = "F{f}",
            MoveCommand = "G1 X{x} Y{y}",
            HomeXYCommand = "$H",
            DwellCommand = "G4 P{ms}",
            WaitForMovesCommand = "",
            LaserOnCommand = "M3 S{s}",
            LaserOffCommand = "M5",
            LaserPower = 1000,
        };

        [Fact]
        public void Grbl_ProducesNoMarlinCommands()
        {
            var lines = Laser(Grbl);

            Assert.Equal(new[] { "G21", "G90", "F300" }, lines.Take(3));
            Assert.Equal("M2", lines[^1]);
            Assert.Contains("$H", lines);
            Assert.Contains("M3 S1000", lines);
            Assert.DoesNotContain(lines, l => l.StartsWith("M106") || l.StartsWith("M107") || l.StartsWith("M400") || l.StartsWith("M18"));
            Assert.DoesNotContain(lines, l => l.Contains(';'));
        }

        [Fact]
        public void EmptyCommand_ProducesNoLine()
        {
            var lines = Laser(MachineProfile.Default with { WaitForMovesCommand = "", DwellCommand = "" });

            Assert.DoesNotContain(lines, l => l.StartsWith("M400") || l.StartsWith("G4"));
            Assert.DoesNotContain(lines, l => l.Trim().Length == 0);
        }

        [Fact]
        public void CoordinateDecimals_RoundsCoordinates()
        {
            var shifted = MachineProfile.Default with { CoordinateDecimals = 2, LaserOffset = new Point2D(0.12345, 0) };

            var lines = Laser(shifted);

            Assert.Contains("G1 X5.12 Y5", lines);
        }

        [Fact]
        public void Json_RoundTrip_KeepsAllValues()
        {
            var profile = Grbl with { LaserOffset = new Point2D(0.5, -0.25), SpindleOffset = new Point2D(1.5, 2), CoordinateDecimals = 3 };

            var copy = MachineProfileStore.FromJson(MachineProfileStore.ToJson(profile));

            Assert.Equal(profile, copy);
        }

        [Fact]
        public void Json_MissingEntries_GetDefaults()
        {
            var profile = MachineProfileStore.FromJson("{ \"Name\": \"Alt\", \"LaserPower\": 100 }");

            Assert.Equal("Alt", profile.Name);
            Assert.Equal(100, profile.LaserPower);
            Assert.Equal(MachineProfile.Default.MoveCommand, profile.MoveCommand);
            Assert.Equal(MachineProfile.Default.StartCommands, profile.StartCommands);
        }

        [Fact]
        public void Store_SavesAndLoadsFile()
        {
            using (var temp = new TestData.TempDirectory())
            {
                string path = Path.Combine(temp.Path, "sub", "profile.json");
                MachineProfileStore.Save(Grbl, path);

                Assert.Equal(Grbl, MachineProfileStore.Load(path));
                Assert.Equal(MachineProfile.Default, MachineProfileStore.LoadOrDefault(Path.Combine(temp.Path, "fehlt.json")));
            }
        }

        [Fact]
        public void Json_IsReadable()
        {
            string json = MachineProfileStore.ToJson(MachineProfile.Default);

            Assert.Contains("\"MoveCommand\": \"G1 X{x} Y{y}\"", json);
            Assert.Contains("\"LaserOffset\": {", json);
        }
    }
}
