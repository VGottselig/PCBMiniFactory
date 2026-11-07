using PCBMiniFactory.Core;
using PCBMiniFactory.Machine;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using Xunit;

namespace PCBMiniFactory.Tests
{
    public class MachineTests
    {
        private static Polyline Square(double x, double y, double size) => new Polyline(new List<Point2D>
        {
            new Point2D(x, y),
            new Point2D(x + size, y),
            new Point2D(x + size, y + size),
            new Point2D(x, y + size),
            new Point2D(x, y),
        });

        private static IReadOnlyList<string> MarlinLaser(MachineProfile profile, params Polyline[] passes)
        {
            var buffer = new GCodeBuffer();
            LaserJob.Run(new MarlinMachine(profile, buffer), passes, 300);
            return buffer.Lines;
        }

        [Fact]
        public void Laser_IsOff_OnEveryTravelMove()
        {
            var machine = new SimulatedMachine();

            LaserJob.Run(machine, new[] { Square(5, 5, 10), Square(30, 30, 5) }, 300);

            var travels = machine.Moves.Where(m => m.Feed == machine.Profile.TravelFeed).ToList();
            Assert.Equal(2, travels.Count);
            Assert.All(travels, m => Assert.False(m.LaserOn));
        }

        [Fact]
        public void Laser_CutsTheWholeContour()
        {
            var machine = new SimulatedMachine();

            LaserJob.Run(machine, new[] { Square(5, 5, 10) }, 300);

            var cuts = machine.Moves.Where(m => m.LaserOn).ToList();
            Assert.Equal(4, cuts.Count);
            Assert.Equal(40.0, cuts.Sum(m => System.Math.Abs(m.To.X - m.From.X) + System.Math.Abs(m.To.Y - m.From.Y)), 6);
        }

        [Fact]
        public void Job_EndsWithLaserOff_AndMotorsDisabled()
        {
            var machine = new SimulatedMachine();

            LaserJob.Run(machine, new[] { Square(5, 5, 10) }, 300);

            Assert.False(machine.LaserIsOn);
            Assert.True(machine.MotorsDisabled);
        }

        [Fact]
        public void Marlin_EndsWithM18_AndHasNoM48()
        {
            var lines = MarlinLaser(MachineProfile.Default, Square(5, 5, 10));

            Assert.StartsWith("M18", lines[^1]);
            Assert.DoesNotContain(lines, l => l.StartsWith("M48"));
        }

        [Fact]
        public void Marlin_EveryLaserOn_HasMatchingOff()
        {
            var lines = MarlinLaser(MachineProfile.Default, Square(5, 5, 10), Square(30, 30, 5));

            bool on = false;
            foreach (var line in lines)
            {
                if (line.StartsWith("M106")) { Assert.False(on); on = true; }
                if (line.StartsWith("M107")) on = false;
            }
            Assert.False(on);
        }

        [Fact]
        public void Marlin_UsesInvariantDecimalPoint()
        {
            var previous = Thread.CurrentThread.CurrentCulture;
            Thread.CurrentThread.CurrentCulture = new CultureInfo("de-DE");
            try
            {
                var lines = MarlinLaser(MachineProfile.Default, Square(1.5, 2.25, 1));

                Assert.Contains("G1 X1.5 Y2.25", lines);
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = previous;
            }
        }

        [Fact]
        public void Marlin_UsesCommandsFromProfile()
        {
            var profile = MachineProfile.Default with { LaserOnCommand = "M3 S1000", LaserOffCommand = "M5" };

            var lines = MarlinLaser(profile, Square(5, 5, 10));

            Assert.Contains("M3 S1000 ;Laser ON", lines);
            Assert.Contains("M5 ;Laser OFF", lines);
            Assert.DoesNotContain(lines, l => l.StartsWith("M106"));
        }

        [Fact]
        public void ToolOffset_ShiftsMachineCoordinates_NotWorkpieceCoordinates()
        {
            var profile = MachineProfile.Default with { LaserOffset = new Point2D(0.5, -0.25) };

            var lines = MarlinLaser(profile, Square(5, 5, 10));

            Assert.Contains("G1 X5.5 Y4.75", lines);
            Assert.DoesNotContain("G1 X5 Y5", lines);
        }

        [Fact]
        public void Simulation_AppliesToolOffset()
        {
            var machine = new SimulatedMachine(MachineProfile.Default with { LaserOffset = new Point2D(1, 2) });

            LaserJob.Run(machine, new[] { Square(5, 5, 10) }, 300);

            Assert.Equal(new Point2D(6, 7), machine.Moves[0].To);
        }

        [Fact]
        public void Drill_PlungesOnlyAtHolePositions_WithSpindleOn()
        {
            var machine = new SimulatedMachine();
            var settings = new DrillSettings { ZeroZ = 10 };
            var holes = new[] { new Point2D(5, 5), new Point2D(15, 5) };

            DrillJob.Run(machine, holes, settings);

            Assert.Equal(holes, machine.Moves.Select(m => m.To));
            Assert.All(machine.Moves, m => Assert.True(m.SpindleOn));
            Assert.All(machine.Moves, m => Assert.True(m.Z >= 10 + 1.6 + 2.0, "Leerfahrten nur in Sicherheitshöhe."));
            Assert.False(machine.SpindleIsOn);
        }

        [Fact]
        public void Drill_UsesAbsolutePositionsWithOrigin()
        {
            var machine = new SimulatedMachine();
            var settings = new DrillSettings { ZeroZ = 10, Origin = new Point2D(100, 50) };

            DrillJob.Run(machine, new[] { new Point2D(5, 5), new Point2D(15, 5) }, settings);

            Assert.Equal(new[] { new Point2D(105, 55), new Point2D(115, 55) }, machine.Moves.Select(m => m.To));
        }

        [Fact]
        public void Marlin_Drill_PlungesAfterTravel()
        {
            var buffer = new GCodeBuffer();
            DrillJob.Run(new MarlinMachine(MachineProfile.Default, buffer), new[] { new Point2D(5, 5) }, new DrillSettings { ZeroZ = 10 });

            var lines = buffer.Lines.ToList();
            int travel = lines.IndexOf("G1 X5 Y5");
            int plunge = lines.FindIndex(l => l.StartsWith("G1 Z9 "));
            Assert.True(travel >= 0 && plunge > travel);
        }

        [Fact]
        public void Marlin_Spindle_WithoutCommands_WritesNothing()
        {
            var buffer = new GCodeBuffer();
            DrillJob.Run(new MarlinMachine(MachineProfile.Default, buffer), new[] { new Point2D(5, 5) }, new DrillSettings());

            Assert.DoesNotContain(buffer.Lines, l => l.Contains("Spindle"));
        }

        [Fact]
        public void Marlin_Spindle_WithCommands_SwitchesAroundDrilling()
        {
            var profile = MachineProfile.Default with { SpindleOnCommand = "M3 S12000", SpindleOffCommand = "M5", SpindleSpinUpMs = 2000 };
            var buffer = new GCodeBuffer();
            DrillJob.Run(new MarlinMachine(profile, buffer), new[] { new Point2D(5, 5) }, new DrillSettings());

            var lines = buffer.Lines.ToList();
            int on = lines.IndexOf("M3 S12000 ;Spindle ON");
            int travel = lines.IndexOf("G1 X5 Y5");
            int off = lines.IndexOf("M5 ;Spindle OFF");
            Assert.True(on >= 0 && on < travel && travel < off);
            Assert.Equal("G4 P2000 ;Pause", lines[on + 1]);
        }
    }
}
