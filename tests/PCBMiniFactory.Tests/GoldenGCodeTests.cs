using GerberLibrary.Core;
using System.Collections.Generic;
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
        private static PolyContainer GerberNegative(BoardSide side)
        {
            GerberSet gs = GrbToPolygonsConverter.Load(TestData.Fixture("simple_board"), new GLogger());
            return OffsetPolyLinesCalculator.Negative(GrbToPolygonsConverter.GetCopperPolygons(gs, side), 0.05f, 10);
        }

        private static void AssertMatchesGolden(string goldenName, PolyContainer container, int speed)
        {
            List<string> actual = LaserGCodeWriter.Create(container.OffsetShapes, speed).GCode;
            Assert.Equal(File.ReadAllLines(TestData.Golden(goldenName)), actual);
        }

        [Fact]
        public void GerberTop() => AssertMatchesGolden("gerber_top_negative.gcode", GerberNegative(BoardSide.Top), 300);

        [Fact]
        public void GerberBottom() => AssertMatchesGolden("gerber_bottom_negative.gcode", GerberNegative(BoardSide.Bottom), 600);

        [Fact]
        public void SvgPositive() => AssertMatchesGolden("svg_positive.gcode",
            OffsetPolyLinesCalculator.Positive(SvgToPolygonsConverter.GetPolygons(TestData.Fixture("simple.svg")), 0.05f), 300);

        [Fact]
        public void SvgNegative() => AssertMatchesGolden("svg_negative.gcode",
            OffsetPolyLinesCalculator.Negative(SvgToPolygonsConverter.GetPolygons(TestData.Fixture("simple.svg")), 0.05f, 5), 300);
    }
}
