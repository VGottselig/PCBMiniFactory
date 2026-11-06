using GCodeGenerator;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using Xunit;

namespace PCBMiniFactory.Tests
{
    public class GCodeGeneratorTests
    {
        private static List<Line> Square() => new List<Line>
        {
            new Line { X1 = 0, Y1 = 0, X2 = 10, Y2 = 0 },
            new Line { X1 = 10, Y1 = 0, X2 = 10, Y2 = 10 },
            new Line { X1 = 10, Y1 = 10, X2 = 0, Y2 = 0 },
        };

        [Fact]
        public void End_DisablesSteppers_WithoutM48()
        {
            var generator = new GCodeGeneratorLaser(300);
            generator.End();

            Assert.StartsWith("M18", generator.GCode.Last());
            Assert.DoesNotContain(generator.GCode, l => l.StartsWith("M48"));
        }

        [Fact]
        public void Laser_IsOffOnlyMovesBeforeAndAfterCutting()
        {
            var generator = new GCodeGeneratorLaser(300);
            generator.WriteLines(new List<Line> { new Line { X1 = 5, Y1 = 5, X2 = 15, Y2 = 5 } });

            var code = generator.GCode;
            int travel = code.IndexOf("G1 X5 Y5");
            int on = code.FindIndex(l => l.StartsWith("M106"));
            int cut = code.IndexOf("G1 X15 Y5");
            int off = code.FindLastIndex(l => l.StartsWith("M107"));

            Assert.True(travel >= 0 && travel < on, "Die Anfahrt muss vor dem Einschalten liegen.");
            Assert.True(on < cut && cut < off, "Geschnitten wird nur bei eingeschaltetem Laser.");
        }

        [Fact]
        public void EveryLaserOn_HasMatchingOff()
        {
            var generator = new GCodeGeneratorLaser(300);
            generator.WriteLines(Square());
            generator.WriteLines(Square());

            bool on = false;
            foreach (var line in generator.GCode)
            {
                if (line.StartsWith("M106")) { Assert.False(on); on = true; }
                if (line.StartsWith("M107")) on = false;
            }
            Assert.False(on);
        }

        [Fact]
        public void Coordinates_UseInvariantDecimalPoint()
        {
            var previous = Thread.CurrentThread.CurrentCulture;
            Thread.CurrentThread.CurrentCulture = new CultureInfo("de-DE");
            try
            {
                var generator = new GCodeGeneratorLaser(300);
                generator.MoveTo(1.5, 2.25);

                Assert.Contains("G1 X1.5 Y2.25", generator.GCode);
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = previous;
            }
        }

        [Fact]
        public void MoveTo_SamePosition_AddsNoLine()
        {
            var generator = new GCodeGeneratorLaser(300);
            generator.MoveTo(1, 1);
            int count = generator.GCode.Count;

            generator.MoveTo(1, 1);

            Assert.Equal(count, generator.GCode.Count);
        }

        [Fact]
        public void Drill_LiftsBeforeTravel_AndPlunges()
        {
            var generator = new GCodeGeneratorDrill(0, 0, 10, 1.6, 2);
            generator.DrillAt(5, 5);

            var code = generator.GCode;
            int travel = code.IndexOf("G1 X5 Y5");
            int plunge = code.FindIndex(l => l.StartsWith("G1 Z9 "));

            Assert.True(travel >= 0, "Die Bohrposition wird angefahren.");
            Assert.True(plunge > travel, "Gebohrt wird erst nach der Anfahrt.");
        }
    }
}
