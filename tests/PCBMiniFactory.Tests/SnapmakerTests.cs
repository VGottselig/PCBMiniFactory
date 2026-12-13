using PCBMiniFactory.Core;
using PCBMiniFactory.Machine;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Xunit;

namespace PCBMiniFactory.Tests
{
    /// <summary>Prüft die Ausgabe gegen den Aufbau von Dateien aus Snapmaker Luban 4.15 für den A350T.</summary>
    public class SnapmakerTests
    {
        private static readonly MachineProfile Snapmaker = MachineProfile.SnapmakerA350T;

        private static readonly Polyline Square = new Polyline(new List<Point2D>
        {
            new Point2D(-10, -5), new Point2D(10, -5), new Point2D(10, 5), new Point2D(-10, 5), new Point2D(-10, -5),
        });

        private static GCodeFile LaserFile(MachineProfile profile) =>
            GCodeFile.Build(profile, m => LaserJob.Run(m, new[] { Square }, 600));

        private static GCodeFile DrillFile() =>
            GCodeFile.Build(Snapmaker, m => DrillJob.Run(m, new[] { new Point2D(1, 2), new Point2D(-3, 4) },
                new DrillSettings { ZeroZ = -1.6, MaterialHeight = 1.6, TravelHeight = 2, DrillDepth = 0.2 }));

        private static string HeaderValue(GCodeFile file, string key) =>
            file.Lines.Single(l => l.StartsWith(";" + key + ":")).Substring(key.Length + 2).Trim();

        [Fact]
        public void Laser_PowerOnMoves_LikeLuban_NoSwitchingPerPath()
        {
            var lines = LaserFile(Snapmaker).Lines;
            int body = lines.ToList().IndexOf(";Header End") + 1;
            var code = lines.Skip(body).ToList();

            Assert.Single(code, l => l == "M4 S0");
            Assert.DoesNotContain(code, l => l.StartsWith("M3"));
            Assert.DoesNotContain("M400", code);
            Assert.Contains("G1 X10 Y-5 S255", code);
            Assert.Equal("M5", code.Last(l => !l.StartsWith(";")));
            // Leerfahrten brennen nicht.
            Assert.All(code.Where(l => l.StartsWith("G0")), l => Assert.DoesNotContain(" S", l));
        }

        [Fact]
        public void Laser_ConstantPower_UsesM3()
        {
            var file = GCodeFile.Build(Snapmaker, m => LaserJob.Run(m, new[] { Square }, 600, constantPower: true));
            Assert.Contains("M3 S0", file.Lines);
            Assert.DoesNotContain("M4 S0", file.Lines);
        }

        [Fact]
        public void Header_Origin_FollowsPlacement()
        {
            Assert.Equal("center", HeaderValue(LaserFile(Snapmaker), "origin"));
            var file = GCodeFile.Build(Snapmaker, m => LaserJob.Run(m, new[] { Square }, 600), "bottom-left");
            Assert.Equal("bottom-left", HeaderValue(file, "origin"));
        }

        [Fact]
        public void OldStoredSnapmakerProfile_IsUpgraded_KeepingUserValues()
        {
            var old = Snapmaker with
            {
                LaserStartCommands = "M2000 W1 P100\nM2000 W2 P100\nM4 S0\nM9\nM2000 L23 P1",
                LaserFileHeader = Snapmaker.LaserFileHeader.Replace(";origin: {origin}", ";origin: center"),
                LaserPowerOnMoves = false, LaserConstantModeCommand = "", LaserDynamicModeCommand = "",
                TravelFeed = 1234,
            };
            var node = System.Text.Json.Nodes.JsonNode.Parse(MachineProfileStore.ToJson(old)).AsObject();
            node.Remove(nameof(MachineProfile.LaserPowerOnMoves));

            var loaded = MachineProfileStore.FromJson(node.ToJsonString());

            Assert.True(loaded.LaserPowerOnMoves);
            Assert.Equal("M2000 W1 P100\nM2000 W2 P100\nM9\nM2000 L23 P1", loaded.LaserStartCommands);
            Assert.Contains(";origin: {origin}", loaded.LaserFileHeader);
            Assert.Equal("M4 S0", loaded.LaserDynamicModeCommand);
            Assert.Equal(1234, loaded.TravelFeed);
        }

        [Fact]
        public void SavedFile_HasOnlyLfLineEndsAndNoBom_LikeLuban()
        {
            // Mit CRLF liest Luban „header_type: laser\r“ und meldet „Inconsistent Job Type“.
            string path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "pcbmf-lf-" + System.Guid.NewGuid().ToString("N") + ".nc");
            try
            {
                LaserFile(Snapmaker).SaveTo(path);
                byte[] bytes = System.IO.File.ReadAllBytes(path);

                Assert.DoesNotContain((byte)'\r', bytes);
                Assert.Equal((byte)';', bytes[0]);
                string text = System.Text.Encoding.UTF8.GetString(bytes);
                Assert.Contains("\n;header_type: laser\n", text);
                Assert.EndsWith("\n", text);
            }
            finally
            {
                System.IO.File.Delete(path);
            }
        }

        [Fact]
        public void Laser_HasLubanHeader_WithCorrectValues()
        {
            var file = LaserFile(Snapmaker);

            Assert.Equal(";Header Start", file.Lines[0]);
            Assert.Contains(";Header End", file.Lines);
            Assert.Equal("laser", HeaderValue(file, "header_type"));
            Assert.Equal("levelOneLaserToolheadForSM2", HeaderValue(file, "tool_head"));
            Assert.Equal(file.Lines.Count.ToString(CultureInfo.InvariantCulture), HeaderValue(file, "file_total_lines"));
            Assert.Equal("-10", HeaderValue(file, "min_x(mm)"));
            Assert.Equal("10", HeaderValue(file, "max_x(mm)"));
            Assert.Equal("-5", HeaderValue(file, "min_y(mm)"));
            Assert.Equal("5", HeaderValue(file, "max_y(mm)"));
            Assert.Equal("600", HeaderValue(file, "work_speed(mm/minute)"));
            Assert.Equal("3000", HeaderValue(file, "jog_speed(mm/minute)"));
            Assert.Equal(".nc", file.Extension);
            Assert.DoesNotContain(file.Lines, l => l.Contains('{'));
        }

        [Fact]
        public void Laser_UsesSnapmakerCommands()
        {
            var lines = LaserFile(Snapmaker).Lines;

            Assert.Contains("M2000 L23 P1", lines);
            Assert.Contains("M4 S0", lines);
            Assert.Contains("M5", lines);
            Assert.Contains("G0 X-10 Y-5", lines);
            Assert.DoesNotContain(lines, l => l.StartsWith("G28") || l.StartsWith("M106") || l.StartsWith("M107") || l.StartsWith("M18"));
        }

        [Fact]
        public void Laser_PowerPercent_FollowsPower()
        {
            var file = LaserFile(Snapmaker with { LaserPower = 25 });

            Assert.Contains("G1 X10 Y-5 S25", file.Lines);
            Assert.Equal("10", HeaderValue(file, "power(%)"));
        }

        [Fact]
        public void Laser_TravelIsRapid_AndCutIsLinear()
        {
            var lines = LaserFile(Snapmaker).Lines.ToList();

            int rapid = lines.IndexOf("G0 X-10 Y-5");
            int cut = lines.IndexOf("G1 X10 Y-5 S255");
            Assert.True(rapid >= 0 && rapid < cut);
        }

        [Fact]
        public void Drill_HasCncHeader_AndSpindleCommands()
        {
            var file = DrillFile();

            Assert.Equal("cnc", HeaderValue(file, "header_type"));
            Assert.Equal("standardCNCToolheadForSM2", HeaderValue(file, "tool_head"));
            Assert.Equal("-1.8", HeaderValue(file, "min_z(mm)"));
            Assert.Equal(".cnc", file.Extension);
            Assert.Contains("M3 P100", file.Lines);
            Assert.Contains("G0 X1 Y2", file.Lines);
            Assert.Contains("G1 Z-1.8", file.Lines);
        }

        [Fact]
        public void DefaultProfile_HasNoHeader_AndKeepsExtension()
        {
            var file = LaserFile(MachineProfile.Default);

            Assert.Equal("G90 ;Set to Absolute Positioning", file.Lines[0]);
            Assert.Equal(".gcode", file.Extension);
        }
    }
}
