using Clipper2Lib;
using PCBMiniFactory.Core;
using System;
using System.Collections.Generic;
using System.Linq;

namespace PCBMiniFactory.Toolpath
{
    /// <summary>Area operations on polygons in millimetres.</summary>
    public static class PolygonOperations
    {
        private const double UnitsPerMm = 1E5;

        /// <summary>Area of <paramref name="subject"/> without the area of <paramref name="clip"/>.</summary>
        public static IReadOnlyList<Polygon> Difference(IReadOnlyList<Polygon> subject, IReadOnlyList<Polygon> clip)
        {
            return ToPolygons(Clipper.Difference(ToClipper(subject), ToClipper(clip), FillRule.NonZero));
        }

        /// <summary>
        /// Unites polygons into one area. With <paramref name="evenOdd"/>, regions covered by an even number of
        /// polygons are holes (SVG "evenodd"); otherwise any coverage counts as area (SVG "nonzero").
        /// </summary>
        public static IReadOnlyList<Polygon> Union(IReadOnlyList<Polygon> polygons, bool evenOdd = false)
        {
            if (polygons.Count == 0) return polygons;
            return ToPolygons(Clipper.Union(ToClipper(polygons), evenOdd ? FillRule.EvenOdd : FillRule.NonZero));
        }

        /// <summary>Signed area in mm²: positive counter-clockwise (area), negative clockwise (hole).</summary>
        public static double SignedArea(Polygon polygon)
        {
            var p = polygon.Points;
            double sum = 0;
            for (int i = 0, j = p.Count - 1; i < p.Count; j = i++)
                sum += (p[j].X - p[i].X) * (p[j].Y + p[i].Y);
            return sum / 2;
        }

        /// <summary>Grows (positive) or shrinks (negative) the area by <paramref name="delta"/> millimetres.</summary>
        public static IReadOnlyList<Polygon> Offset(IReadOnlyList<Polygon> polygons, double delta, bool round = false)
        {
            if (polygons.Count == 0 || delta == 0) return polygons;
            var clipper = ToClipper(polygons);
            var result = round ? RoundOffset(clipper, delta * UnitsPerMm) : MiterOffset(clipper, delta * UnitsPerMm);
            return ToPolygons(result);
        }

        /// <summary>
        /// Round offset in Clipper units. With the finest rounding (0.25 units, 2.5 nm) Clipper puts an arc with up to
        /// 222 points per full circle at every corner; the number of points grows from step to step and
        /// makes every further area operation slow. Here the arc deviates by at most 1 % of the radius (about 22 points per
        /// full circle), but never by more than 2 µm.
        /// </summary>
        internal static Paths64 RoundOffset(Paths64 polygons, double delta) => Offset(polygons, delta, JoinType.Round, ArcTolerance(delta));

        /// <summary>Offset with mitre joins in Clipper units; spikes beyond twice the offset are cut off.</summary>
        internal static Paths64 MiterOffset(Paths64 polygons, double delta) => Offset(polygons, delta, JoinType.Miter, 0.25);

        /// <summary>Clipper's finest round offset (0.25 units), for places where coarse arcs produce splinters.</summary>
        internal static Paths64 FineRoundOffset(Paths64 polygons, double delta) => Offset(polygons, delta, JoinType.Round, 0.25);

        private static Paths64 Offset(Paths64 polygons, double delta, JoinType join, double arcTolerance)
        {
            var offset = new ClipperOffset(2.0, arcTolerance);
            offset.AddPaths(polygons, join, EndType.Polygon);
            var result = new Paths64();
            offset.Execute(delta, result);
            return result;
        }

        private static double ArcTolerance(double radius) => Math.Max(0.25, Math.Min(Math.Abs(radius) * 0.01, 0.002 * UnitsPerMm));

        /// <summary>Rectangle counter-clockwise, i.e. as an area.</summary>
        public static Polygon Rectangle(Bounds2D b) => new Polygon(new[]
        {
            new Point2D(b.MinX, b.MinY), new Point2D(b.MaxX, b.MinY), new Point2D(b.MaxX, b.MaxY), new Point2D(b.MinX, b.MaxY),
        });

        /// <summary>Each polygon as a closed polyline.</summary>
        public static IReadOnlyList<Polyline> ToClosedPolylines(IEnumerable<Polygon> polygons) =>
            polygons.Where(p => p.Points.Count > 1)
                .Select(p => new Polyline(p.Points.Concat(new[] { p.Points[0] }).ToList()))
                .ToList();

        internal static Paths64 ToClipper(IReadOnlyList<Polygon> polygons) =>
            new Paths64(polygons.Select(p => new Path64(p.Points
                .Select(v => new Point64((long)Math.Round(v.X * UnitsPerMm), (long)Math.Round(v.Y * UnitsPerMm))))));

        private static IReadOnlyList<Polygon> ToPolygons(Paths64 polygons) =>
            polygons.Where(p => p.Count >= 3)
                .Select(p => new Polygon(p.Select(v => new Point2D(v.X / UnitsPerMm, v.Y / UnitsPerMm)).ToList()))
                .ToList();
    }
}
