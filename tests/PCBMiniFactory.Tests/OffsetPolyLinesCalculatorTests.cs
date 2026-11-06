using ClipperLib;
using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace PCBMiniFactory.Tests
{
    using Polygon = List<IntPoint>;
    using Polygons = List<List<IntPoint>>;

    public class OffsetPolyLinesCalculatorTests
    {
        private const long Mm = 100000;

        private static Polygon Square(long x, long y, long size) => new Polygon
        {
            new IntPoint(x * Mm, y * Mm),
            new IntPoint((x + size) * Mm, y * Mm),
            new IntPoint((x + size) * Mm, (y + size) * Mm),
            new IntPoint(x * Mm, (y + size) * Mm),
        };

        [Fact]
        public void EmptyInput_GivesEmptyResult()
        {
            var result = OffsetPolyLinesCalculator.Negative(new Polygons(), 0.05f, 5);

            Assert.Empty(result.Shapes);
            Assert.Empty(result.OffsetShapes);
        }

        [Fact]
        public void Negative_CreatesOneShellPerStep()
        {
            var result = OffsetPolyLinesCalculator.Negative(new Polygons { Square(10, 10, 10) }, 0.1f, 4);

            Assert.Equal(4, result.OffsetShapes.Count);
            Assert.Single(result.Shapes);
        }

        [Fact]
        public void Negative_GrowsOutward_ByStepWidth()
        {
            var result = OffsetPolyLinesCalculator.Negative(new Polygons { Square(10, 10, 10) }, 0.5f, 1);

            var xs = result.OffsetShapes.Single().Vertices.Select(v => v.X).ToList();
            Assert.Equal(9.5, xs.Min(), 3);
            Assert.Equal(20.5, xs.Max(), 3);
        }

        [Fact]
        public void Positive_FillsInward_UntilNothingIsLeft()
        {
            var result = OffsetPolyLinesCalculator.Positive(new Polygons { Square(10, 10, 2) }, 0.25f);

            Assert.Equal(3, result.OffsetShapes.Count);
            var largest = result.OffsetShapes.First(s => s.Vertices.Min(v => v.X) < 10.5);
            Assert.Equal(10.25, largest.Vertices.Min(v => v.X), 3);
        }

        [Fact]
        public void Positive_FillsLargeAreaCompletely()
        {
            // 40 mm bei 0,05 mm Linienbreite brauchen rund 400 Bahnen. Früher war nach 289 Schluss.
            var result = OffsetPolyLinesCalculator.Positive(new Polygons { Square(10, 10, 40) }, 0.05f);

            var innermost = result.OffsetShapes
                .OrderBy(s => s.Vertices.Max(v => v.X) - s.Vertices.Min(v => v.X))
                .First();
            double innerWidth = innermost.Vertices.Max(v => v.X) - innermost.Vertices.Min(v => v.X);
            Assert.True(innerWidth <= 0.2, $"Die Mitte bleibt ungefüllt, innerste Bahn ist {innerWidth} mm breit.");
        }

        [Fact]
        public void Positive_ReversedPolygon_FillsLikeNormalPolygon()
        {
            // Clipper richtet die Polygone am untersten Polygon aus.
            var reversed = Square(10, 10, 4);
            reversed.Reverse();

            var result = OffsetPolyLinesCalculator.Positive(new Polygons { reversed }, 0.25f);
            var normal = OffsetPolyLinesCalculator.Positive(new Polygons { Square(10, 10, 4) }, 0.25f);

            Assert.Equal(normal.OffsetShapes.Count, result.OffsetShapes.Count);
        }

        [Fact]
        public void Positive_ZeroWidth_IsRejected()
        {
            Assert.Throws<ArgumentOutOfRangeException>(
                () => OffsetPolyLinesCalculator.Positive(new Polygons { Square(10, 10, 4) }, 0f));
        }

        [Fact]
        public void Negative_InvalidArguments_AreRejected()
        {
            var polygons = new Polygons { Square(10, 10, 4) };

            Assert.Throws<ArgumentOutOfRangeException>(() => OffsetPolyLinesCalculator.Negative(polygons, 0f, 1));
            Assert.Throws<ArgumentOutOfRangeException>(() => OffsetPolyLinesCalculator.Negative(polygons, 0.1f, -1));
        }

        [Fact]
        public void PolygonsWithSameStartPoint_DoNotThrow()
        {
            // Früher löste ein doppelter Startpunkt eine ArgumentException im ToDictionary aus.
            var result = OffsetPolyLinesCalculator.Positive(new Polygons { Square(10, 10, 4), Square(40, 40, 4) }, 0.25f);
            Assert.NotEmpty(result.OffsetShapes);

            var duplicate = new Polygons { Square(10, 10, 4), Square(10, 10, 4) };
            var duplicated = OffsetPolyLinesCalculator.Negative(duplicate, 0.25f, 1);
            Assert.NotEmpty(duplicated.OffsetShapes);
        }

        [Fact]
        public void Shapes_AreOrderedByNearestStart()
        {
            var result = OffsetPolyLinesCalculator.Negative(
                new Polygons { Square(50, 50, 2), Square(1, 1, 2), Square(20, 20, 2) }, 0.1f, 1);

            var minX = result.OffsetShapes.Select(s => s.Vertices.Min(v => v.X)).ToList();
            Assert.Equal(minX.OrderBy(x => x), minX);
        }
    }
}
