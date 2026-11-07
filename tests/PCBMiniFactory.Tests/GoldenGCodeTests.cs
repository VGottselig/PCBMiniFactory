using PCBMiniFactory.Core;
using PCBMiniFactory.Import;
using PCBMiniFactory.Machine;
using PCBMiniFactory.Toolpath;
using System.IO;
using Xunit;

namespace PCBMiniFactory.Tests
{
    /// <summary>
    /// Vergleicht die komplette Ausgabe mit Referenzdateien, die mit dem Stand vor der
    /// NuGet-Umstellung erzeugt wurden. Eine Änderung hier verändert das Verhalten an der Maschine.
    /// </summary>
    public class GoldenGCodeTests
    {
        private static ToolpathSet GerberNegative(BoardSide side)
        {
            GerberBoard board = GerberBoard.Load(TestData.Fixture("simple_board"));
            return OffsetPolyLinesCalculator.Negative(board.GetCopperPolygons(side), 0.05f, 10);
        }

        private static void AssertMatchesGolden(string goldenName, ToolpathSet toolpaths, int speed)
        {
            var buffer = new GCodeBuffer();
            LaserJob.Run(new MarlinMachine(MachineProfile.Default, buffer), toolpaths.Passes, speed);
            Assert.Equal(File.ReadAllLines(TestData.Golden(goldenName)), buffer.Lines);
        }

        [Fact]
        public void GerberTop() => AssertMatchesGolden("gerber_top_negative.gcode", GerberNegative(BoardSide.Top), 300);

        [Fact]
        public void GerberBottom() => AssertMatchesGolden("gerber_bottom_negative.gcode", GerberNegative(BoardSide.Bottom), 600);

        [Fact]
        public void SvgPositive() => AssertMatchesGolden("svg_positive.gcode",
            OffsetPolyLinesCalculator.Positive(SvgImporter.GetPolygons(TestData.Fixture("simple.svg")), 0.05f), 300);

        [Fact]
        public void SvgNegative() => AssertMatchesGolden("svg_negative.gcode",
            OffsetPolyLinesCalculator.Negative(SvgImporter.GetPolygons(TestData.Fixture("simple.svg")), 0.05f, 5), 300);
    }
}
