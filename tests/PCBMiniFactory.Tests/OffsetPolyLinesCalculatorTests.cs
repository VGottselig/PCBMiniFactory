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
            var result = OffsetPolyLinesCalculator.Negative(new List<Polygon>(), 0.05f, 5);

            Assert.Empty(result.Outlines);
            Assert.Empty(result.Passes);
        }

        [Fact]
        public void Negative_CreatesOneShellPerStep()
        {
            var result = OffsetPolyLinesCalculator.Negative(new[] { Square(10, 10, 10) }, 0.1f, 4);

            Assert.Equal(4, result.Passes.Count);
            Assert.Single(result.Outlines);
        }

        [Fact]
        public void Negative_GrowsOutward_ByStepWidth()
        {
            var result = OffsetPolyLinesCalculator.Negative(new[] { Square(10, 10, 10) }, 0.5f, 1);

            var xs = result.Passes.Single().Points.Select(v => v.X).ToList();
            Assert.Equal(9.5, xs.Min(), 3);
            Assert.Equal(20.5, xs.Max(), 3);
        }

        [Fact]
        public void Passes_AreClosed()
        {
            var result = OffsetPolyLinesCalculator.Negative(new[] { Square(10, 10, 10) }, 0.5f, 2);

            Assert.All(result.Passes, p => Assert.Equal(p.Points[0], p.Points[^1]));
        }

        [Fact]
        public void Positive_FillsInward_UntilNothingIsLeft()
        {
            var result = OffsetPolyLinesCalculator.Positive(new[] { Square(10, 10, 2) }, 0.25f);

            Assert.Equal(3, result.Passes.Count);
            var largest = result.Passes.First(s => s.Points.Min(v => v.X) < 10.5);
            Assert.Equal(10.25, largest.Points.Min(v => v.X), 3);
        }

        [Fact]
        public void Positive_FillsLargeAreaCompletely()
        {
            // 40 mm bei 0,05 mm Linienbreite brauchen rund 400 Bahnen. Früher war nach 289 Schluss.
            var result = OffsetPolyLinesCalculator.Positive(new[] { Square(10, 10, 40) }, 0.05f);

            var innermost = result.Passes
                .OrderBy(s => s.Points.Max(v => v.X) - s.Points.Min(v => v.X))
                .First();
            double innerWidth = innermost.Points.Max(v => v.X) - innermost.Points.Min(v => v.X);
            Assert.True(innerWidth <= 0.2, $"Die Mitte bleibt ungefüllt, innerste Bahn ist {innerWidth} mm breit.");
        }

        [Fact]
        public void Positive_ReversedPolygon_FillsLikeNormalPolygon()
        {
            // Clipper richtet die Polygone am untersten Polygon aus.
            var result = OffsetPolyLinesCalculator.Positive(new[] { Reversed(Square(10, 10, 4)) }, 0.25f);
            var normal = OffsetPolyLinesCalculator.Positive(new[] { Square(10, 10, 4) }, 0.25f);

            Assert.Equal(normal.Passes.Count, result.Passes.Count);
        }

        [Fact]
        public void Positive_ZeroWidth_IsRejected()
        {
            Assert.Throws<ArgumentOutOfRangeException>(
                () => OffsetPolyLinesCalculator.Positive(new[] { Square(10, 10, 4) }, 0f));
        }

        [Fact]
        public void Negative_InvalidArguments_AreRejected()
        {
            var polygons = new[] { Square(10, 10, 4) };

            Assert.Throws<ArgumentOutOfRangeException>(() => OffsetPolyLinesCalculator.Negative(polygons, 0f, 1));
            Assert.Throws<ArgumentOutOfRangeException>(() => OffsetPolyLinesCalculator.Negative(polygons, 0.1f, -1));
        }

        [Fact]
        public void PolygonsWithSameStartPoint_DoNotThrow()
        {
            // Früher löste ein doppelter Startpunkt eine ArgumentException aus.
            var duplicated = OffsetPolyLinesCalculator.Negative(new[] { Square(10, 10, 4), Square(10, 10, 4) }, 0.25f, 1);

            Assert.NotEmpty(duplicated.Passes);
        }

        [Fact]
        public void Passes_AreOrderedByNearestStart()
        {
            var result = OffsetPolyLinesCalculator.Negative(
                new[] { Square(50, 50, 2), Square(1, 1, 2), Square(20, 20, 2) }, 0.1f, 1);

            var minX = result.Passes.Select(s => s.Points.Min(v => v.X)).ToList();
            Assert.Equal(minX.OrderBy(x => x), minX);
        }
    }
}
