using PCBMiniFactory.Core;
using PCBMiniFactory.Machine;
using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace PCBMiniFactory.Tests
{
    /// <summary>Vorlagen für typische Geräte: GRBL-Lasergravierer, GRBL-Fräsen, Marlin mit M3/M5.</summary>
    public class MachineTemplateTests
    {
        private static readonly Polyline Square = new Polyline(new List<Point2D>
        {
            new Point2D(0, 0), new Point2D(10, 0), new Point2D(10, 10), new Point2D(0, 10), new Point2D(0, 0),
        });

        private static IReadOnlyList<string> Laser(MachineProfile profile) =>
            GCodeFile.Build(profile, m => LaserJob.Run(m, new[] { Square }, 600)).Lines;

        private static IReadOnlyList<string> Drill(MachineProfile profile) =>
            GCodeFile.Build(profile, m => DrillJob.Run(m, new[] { new Point2D(5, 5) },
                new DrillSettings { MaterialHeight = 1.6, TravelHeight = 2, DrillDepth = 0.5 })).Lines;

        public static TheoryData<string> TemplateNames()
        {
            var data = new TheoryData<string>();
            foreach (var t in MachineProfile.Templates) data.Add(t.Name);
            return data;
        }

        private static MachineProfile Template(string name) => MachineProfile.Templates.Single(t => t.Name == name);

        [Fact]
        public void Templates_HaveUniqueNames()
        {
            Assert.Equal(MachineProfile.Templates.Count, MachineProfile.Templates.Select(t => t.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        }

        [Theory]
        [MemberData(nameof(TemplateNames))]
        public void Template_SurvivesSavingAndLeavesNoPlaceholders(string name)
        {
            var template = Template(name);

            Assert.Equal(template, MachineProfileStore.FromJson(MachineProfileStore.ToJson(template)));
            Assert.DoesNotContain(Laser(template), l => l.Contains('{') || l.Contains('}'));
            if (template.HasSpindle)
                Assert.DoesNotContain(Drill(template), l => l.Contains('{') || l.Contains('}'));
        }

        [Fact]
        public void GrblLaser_UsesLaserModeWithoutZOrMarlinCommands()
        {
            var lines = Laser(MachineProfile.GrblLaser);

            Assert.Contains("M4 S1000", lines);
            Assert.Contains("M5", lines);
            Assert.Contains("F600", lines);
            Assert.Contains("G1 X10 Y0", lines);
            Assert.Equal("M2", lines[^1]);
            Assert.DoesNotContain(lines, l => l.Contains('Z') || l.StartsWith("G28") || l.StartsWith("M106") || l.StartsWith("M400") || l.StartsWith("M18"));
        }

        [Fact]
        public void GrblLaser_ScalesPowerToTheGrblRange()
        {
            var lines = Laser(MachineProfile.GrblLaser with { LaserPower = 500 });

            Assert.Contains("M4 S500", lines);
        }

        [Fact]
        public void GrblLaser_HasNoSpindle_DrillingFailsWithAClearMessage()
        {
            var ex = Assert.Throws<InvalidOperationException>(() => Drill(MachineProfile.GrblLaser));

            Assert.Contains("keine Spindel", ex.Message);
        }

        [Fact]
        public void GrblCnc_DrillsWithM3AndWaitsInSeconds()
        {
            var lines = Drill(MachineProfile.GrblCnc).ToList();

            Assert.Contains("M3 S1000", lines);
            Assert.Contains("G4 P3", lines);
            Assert.Contains("M0 (Spindel montieren)", lines);
            Assert.Contains("G1 Z-0.5", lines);
            Assert.True(lines.IndexOf("M0 (Spindel montieren)") < lines.IndexOf("M3 S1000"));
            Assert.DoesNotContain(lines, l => l.StartsWith("G4 P3000") || l.StartsWith("M400") || l.StartsWith("G28"));
        }

        [Fact]
        public void GrblCnc_FocusHeightMovesZForTheLaser()
        {
            var lines = GCodeFile.Build(MachineProfile.GrblCnc with { LaserFocusHeight = 30 },
                m => LaserJob.Run(m, new[] { Square }, 600, materialHeight: 1.6)).Lines;

            Assert.Contains("G1 Z31.6", lines);
        }

        [Fact]
        public void MarlinM3_SwitchesLaserWithM3()
        {
            var lines = Laser(MachineProfile.MarlinM3);

            Assert.Contains("M3 S255 ;Laser ON", lines);
            Assert.Contains("M5 ;Laser OFF", lines);
            Assert.Contains("G4 P100 ;Pause", lines);
            Assert.DoesNotContain(lines, l => l.StartsWith("M106") || l.StartsWith("M107"));
        }
    }
}
