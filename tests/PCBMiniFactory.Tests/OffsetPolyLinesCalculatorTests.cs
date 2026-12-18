using PCBMiniFactory.Core;
using PCBMiniFactory.Toolpath;
using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace PCBMiniFactory.Tests
{
    public class OffsetPolyLinesCalculatorTests
    {
        private static Polygon Square(double x, double y, double size) => new Polygon(new List<Point2D>
        {
            new Point2D(x, y),
            new Point2D(x + size, y),
            new Point2D(x + size, y + size),
            new Point2D(x, y + size),
        });

        private static Polygon Reversed(Polygon polygon) => new Polygon(polygon.Points.Reverse().ToList());

        [Fact]
        public void EmptyInput_GivesEmptyResult()
        {
            var result = OffsetPolyLinesCalculator.Hatch(new List<Polygon>(), 0.1, 0);

            Assert.Empty(result.Outlines);
            Assert.Empty(result.Passes);
        }

        [Fact]
        public void FirstContour_LiesHalfALineInside_Exactly()
        {
            // Früher liefen die Koordinaten über float: bei 100 mm rund 8 µm daneben.
            var result = OffsetPolyLinesCalculator.Hatch(new[] { Square(100, 100, 10) }, 0.1, 0, contourPasses: 1, hatchRest: false);

            var outline = Assert.Single(result.Outlines);
            Assert.Equal(100.05, outline.Points.Min(v => v.X), 9);
            Assert.Equal(109.95, outline.Points.Max(v => v.X), 9);
            Assert.Equal(outline.Points[0], outline.Points[^1]);
        }

        [Fact]
        public void ReversedPolygon_GivesTheSamePasses()
        {
            var normal = OffsetPolyLinesCalculator.Hatch(new[] { Square(10, 10, 4) }, 0.25, 0, contourPasses: 3);
            var reversed = OffsetPolyLinesCalculator.Hatch(new[] { Reversed(Square(10, 10, 4)) }, 0.25, 0, contourPasses: 3);

            Assert.Equal(normal.Passes.Count, reversed.Passes.Count);
            Assert.Equal(normal.Passes.Sum(p => p.Points.Count), reversed.Passes.Sum(p => p.Points.Count));
        }

        [Fact]
        public void InvalidArguments_AreRejected()
        {
            var polygons = new[] { Square(10, 10, 4) };

            Assert.Throws<ArgumentOutOfRangeException>(() => OffsetPolyLinesCalculator.Hatch(polygons, 0, 0));
            Assert.Throws<ArgumentOutOfRangeException>(() => OffsetPolyLinesCalculator.Hatch(polygons, 0.1, 0, contourPasses: 0));
            Assert.Throws<ArgumentOutOfRangeException>(() => OffsetPolyLinesCalculator.Hatch(polygons, 0.1, 0, spacing: 0));
            Assert.Throws<ArgumentOutOfRangeException>(() => OffsetPolyLinesCalculator.Hatch(polygons, 0.1, 0, spacing: 1.5));
        }

        [Fact]
        public void SeparateAreas_AreWorkedNearestFirst()
        {
            var result = OffsetPolyLinesCalculator.Hatch(new[] { Square(50, 50, 2), Square(1, 1, 2), Square(20, 20, 2) }, 0.1, 0, hatchRest: false);

            var minX = result.Outlines.Select(s => s.Points.Min(v => v.X)).ToList();
            Assert.Equal(minX.OrderBy(x => x), minX);
        }
    }
}
