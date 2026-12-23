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
            // Gewartet wird nur einmal, vor dem Ausschalten des Abzugs.
            Assert.Equal(code.IndexOf("M1010 S4 P0") - 1, Assert.Single(code.Select((l, i) => (l, i)), x => x.l == "M400").i);
            Assert.Contains("G1 X10.00 S255", code);
            Assert.Single(code, l => l == "M5 S0");
            Assert.True(code.IndexOf("M5 S0") > code.FindLastIndex(l => l.StartsWith("G1 X") || l.StartsWith("G1 Y")));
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
            Assert.Equal("levelTwoLaserToolheadForSM2", HeaderValue(file, "tool_head"));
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
            Assert.Contains("M5 S0", lines);
            Assert.Contains("G0 X-10.00 Y-5.00", lines);
            Assert.DoesNotContain(lines, l => l.StartsWith("G28") || l.StartsWith("M106") || l.StartsWith("M107") || l.StartsWith("M18"));
        }

        [Fact]
        public void Laser_PowerPercent_FollowsPower()
        {
            var file = LaserFile(Snapmaker with { LaserPower = 25 });

            Assert.Contains("G1 X10.00 S25", file.Lines);
            Assert.Equal("10", HeaderValue(file, "power(%)"));
        }

        [Fact]
        public void Laser_TravelIsRapid_AndCutIsLinear()
        {
            var lines = LaserFile(Snapmaker).Lines.ToList();

            int rapid = lines.IndexOf("G0 X-10.00 Y-5.00");
            int cut = lines.IndexOf("G1 X10.00 S255");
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
            Assert.Contains("G0 X1.00 Y2.00", file.Lines);
            Assert.Contains("G1 Z-1.8", file.Lines);
        }

        /// <summary>
        /// Rechteck wie in einer Datei aus Luban 4.15 (Linien, konstante Leistung, Ursprung links unten): Ab dem Programmstart
        /// stimmt alles überein bis auf die Lage von „M3 S0“ und „G1 F180“, die Luban weiter oben ausgibt.
        /// </summary>
        [Fact]
        public void Laser_Rectangle_LikeLuban()
        {
            var rect = new Polyline(new List<Point2D>
            {
                new Point2D(246.479, 100.09), new Point2D(301.403, 100.09), new Point2D(301.403, 43.996),
                new Point2D(246.479, 43.996), new Point2D(246.479, 100.09),
            });
            var file = GCodeFile.Build(Snapmaker, m => LaserJob.Run(m, new[] { rect }, 180, constantPower: true), "bottom-left");
            var lines = file.Lines.ToList();
            var code = lines.Skip(lines.IndexOf("; G-code START <<<") + 1).ToList();

            Assert.Equal(new[]
            {
                "G90", "G21", "M1010 S3 P100", "M1010 S4 P100", "M2000 W1 P100", "M2000 W2 P100", "M9", "M2000 L23 P1", "M3 S0",
                "G0 F3000", "G0 X246.48 Y100.09", "G1 F180",
                "G1 X301.40 S255", "G1 Y44.00", "G1 X246.48", "G1 Y100.09",
                "G0 X273.94 Y72.04", "M5 S0",
                "M400", "M1010 S4 P0",
                "; G-code END <<<", "G91", "G0 Z0 F150", "G90",
            }, code);
            Assert.Equal("bottom-left", HeaderValue(file, "origin"));
            // Luban schreibt hier die ungerundete Geometrie (246.479); bei uns gilt der gerundete Fahrbefehl.
            Assert.Equal("246.48", HeaderValue(file, "min_x(mm)"));
            Assert.Equal("100.09", HeaderValue(file, "max_y(mm)"));
        }

        [Fact]
        public void Compact_PowerIsRepeatedAfterEveryRapid_AndFeedOnlyWhenItChanges()
        {
            var second = new Polyline(new List<Point2D> { new Point2D(20, 0), new Point2D(30, 0) });
            var code = GCodeFile.Build(Snapmaker, m => LaserJob.Run(m, new[] { Square, second }, 600)).Lines.ToList();

            Assert.Single(code, l => l == "G0 F3000");
            Assert.Single(code, l => l == "G1 F600");
            Assert.Equal(2, code.Count(l => l.StartsWith("G1 ") && l.EndsWith(" S255")));
            int rapid = code.IndexOf("G0 X20.00 Y0.00");
            Assert.True(rapid > 0);
            Assert.Equal("G1 X30.00 S255", code[rapid + 1]);
            Assert.DoesNotContain(code, l => l.StartsWith("G4"));
        }

        [Fact]
        public void Compact_FirstMove_AlwaysHasBothAxes_EvenAtZero()
        {
            var fromOrigin = new Polyline(new List<Point2D> { new Point2D(0, 5), new Point2D(0, 10) });
            var code = GCodeFile.Build(Snapmaker, m => LaserJob.Run(m, new[] { fromOrigin }, 600)).Lines.ToList();

            Assert.Contains("G0 X0.00 Y5.00", code);
            Assert.Contains("G1 Y10.00 S255", code);
        }

        [Fact]
        public void Mill_WithSeparateRapidFeed_SetsWorkFeedBeforeZMoves()
        {
            var lines = DrillFile().Lines.ToList();
            int firstZ = lines.FindIndex(l => l.StartsWith("G1 Z"));
            Assert.True(firstZ > 0);
            Assert.Contains(lines.Take(firstZ), l => l.StartsWith("G1 F"));
        }

        [Fact]
        public void StoredSnapmakerProfile_BeforeLubanFormat_IsUpgraded_KeepingUserValues()
        {
            var old = Snapmaker with
            {
                CoordinateDecimals = 3,
                EndCommands = "",
                LaserOffCommand = "M5",
                LaserFileHeader = Snapmaker.LaserFileHeader
                    .Replace("\n" + MachineProfile.SnapmakerLaserStartComments, "")
                    .Replace("levelTwoLaserToolheadForSM2", "levelOneLaserToolheadForSM2"),
                RapidFeedCommand = "", CompactMoves = false, LaserEndAtCenter = false,
                TravelFeed = 1234,
            };
            var node = System.Text.Json.Nodes.JsonNode.Parse(MachineProfileStore.ToJson(old)).AsObject();
            node.Remove(nameof(MachineProfile.RapidFeedCommand));
            node.Remove(nameof(MachineProfile.CompactMoves));
            node.Remove(nameof(MachineProfile.LaserEndAtCenter));

            var loaded = MachineProfileStore.FromJson(node.ToJsonString());

            Assert.Equal(Snapmaker.LaserFileHeader, loaded.LaserFileHeader);
            Assert.Equal(2, loaded.CoordinateDecimals);
            Assert.Equal(Snapmaker.EndCommands, loaded.EndCommands);
            Assert.Equal("M5 S0", loaded.LaserOffCommand);
            Assert.Equal("G0 F{f}", loaded.RapidFeedCommand);
            Assert.True(loaded.CompactMoves);
            Assert.True(loaded.LaserEndAtCenter);
            Assert.Equal(1234, loaded.TravelFeed);
        }

        [Fact]
        public void Snapmaker_OnlyUploads_OthersMayStartFromTheApp()
        {
            Assert.False(Snapmaker.OctoPrintRemoteStart);
            Assert.True(MachineProfile.Default.OctoPrintRemoteStart);
        }

        [Fact]
        public void StoredProfiles_WithoutRemoteStartSetting_SnapmakerOnlyUploads_OthersKeepStart()
        {
            string Without(MachineProfile p)
            {
                var node = System.Text.Json.Nodes.JsonNode.Parse(MachineProfileStore.ToJson(p with { OctoPrintRemoteStart = true })).AsObject();
                node.Remove(nameof(MachineProfile.OctoPrintRemoteStart));
                return node.ToJsonString();
            }

            Assert.False(MachineProfileStore.FromJson(Without(Snapmaker)).OctoPrintRemoteStart);
            Assert.True(MachineProfileStore.FromJson(Without(MachineProfile.Default)).OctoPrintRemoteStart);
            // Hat der Anwender es selbst eingeschaltet, bleibt es an.
            Assert.True(MachineProfileStore.FromJson(MachineProfileStore.ToJson(Snapmaker with { OctoPrintRemoteStart = true })).OctoPrintRemoteStart);
        }

        [Fact]
        public void Snapmaker_SwitchesLightAndExhaustOn_AtStartOfLaserAndCncJobs()
        {
            var laser = GCodeFile.Build(Snapmaker, m => LaserJob.Run(m, new[] { Square }, 600)).Lines.ToList();
            Assert.Single(laser, l => l == "M1010 S3 P100");
            Assert.Single(laser, l => l == "M1010 S4 P100");
            Assert.True(laser.IndexOf("M1010 S4 P100") < laser.FindIndex(l => l.StartsWith("G1 X")));

            var cnc = DrillFile().Lines;
            Assert.Contains("M1010 S3 P100", cnc);
            Assert.Contains("M1010 S4 P100", cnc);
        }

        [Fact]
        public void Snapmaker_SwitchesTheExhaustOff_AfterTheLastMove()
        {
            System.Action<IMachine> job = m => LaserJob.Run(m, new[] { Square }, 600);
            foreach (var lines in new[]
            {
                GCodeFile.Build(Snapmaker, job).Lines.ToList(),
                DrillFile().Lines.ToList(),
                // Mehrere Schritte in einer Datei: erst nach dem letzten.
                JobSequence.Build(new[] { (Snapmaker, job), (Snapmaker, job) }).Lines.ToList(),
            })
            {
                Assert.Single(lines, l => l == "M1010 S4 P0");
                int off = lines.IndexOf("M1010 S4 P0");
                Assert.Equal("M400", lines[off - 1]);
                Assert.True(off > lines.FindLastIndex(l => l.StartsWith("G1") || l.StartsWith("G0 X") || l.StartsWith("G0 Y") || l.StartsWith("M5")));
            }

            // Wer den Abzug selbst bedient, dem schaltet die Datei ihn auch nicht aus.
            Assert.DoesNotContain(GCodeFile.Build(Snapmaker with { ExhaustOnAtStart = false }, job).Lines, l => l.StartsWith("M1010 S4"));
        }

        [Fact]
        public void LightAndExhaust_CanBeSwitchedOffSeparately_AndMachinesWithoutCommandEmitNothing()
        {
            var noLight = GCodeFile.Build(Snapmaker with { LightOnAtStart = false }, m => LaserJob.Run(m, new[] { Square }, 600)).Lines;
            Assert.DoesNotContain("M1010 S3 P100", noLight);
            Assert.Contains("M1010 S4 P100", noLight);

            var noExhaust = GCodeFile.Build(Snapmaker with { ExhaustOnAtStart = false }, m => LaserJob.Run(m, new[] { Square }, 600)).Lines;
            Assert.Contains("M1010 S3 P100", noExhaust);
            Assert.DoesNotContain("M1010 S4 P100", noExhaust);

            Assert.DoesNotContain(LaserFile(MachineProfile.Default).Lines, l => l.StartsWith("M1010"));
        }

        [Fact]
        public void StoredProfiles_WithoutEnclosureCommands_SnapmakerGetsThem_OthersStayEmpty()
        {
            string Without(MachineProfile p)
            {
                var node = System.Text.Json.Nodes.JsonNode.Parse(MachineProfileStore.ToJson(p with { LightOnCommand = "", ExhaustOnCommand = "" })).AsObject();
                foreach (var name in new[] { nameof(MachineProfile.LightOnCommand), nameof(MachineProfile.LightOnAtStart), nameof(MachineProfile.ExhaustOnCommand), nameof(MachineProfile.ExhaustOnAtStart) })
                    node.Remove(name);
                return node.ToJsonString();
            }

            var snap = MachineProfileStore.FromJson(Without(Snapmaker));
            Assert.Equal("M1010 S3 P100", snap.LightOnCommand);
            Assert.Equal("M1010 S4 P100", snap.ExhaustOnCommand);
            Assert.True(snap.LightOnAtStart && snap.ExhaustOnAtStart);
            var marlin = MachineProfileStore.FromJson(Without(MachineProfile.Default));
            Assert.Equal("", marlin.LightOnCommand);
            Assert.Equal("", marlin.ExhaustOnCommand);
            // Hat der Anwender den Befehl selbst geleert, bleibt er leer.
            Assert.Equal("", MachineProfileStore.FromJson(MachineProfileStore.ToJson(Snapmaker with { LightOnCommand = "" })).LightOnCommand);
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
