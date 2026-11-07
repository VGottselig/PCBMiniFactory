using ClipperLib;
using PCBMiniFactory.Core;
using System.Collections.Generic;
using System.Linq;

namespace PCBMiniFactory.Toolpath
{
    using ClipperPolygons = List<List<IntPoint>>;

    /// <summary>Flächenoperationen auf Polygonen in Millimetern.</summary>
    public static class PolygonOperations
    {
        private const double UnitsPerMm = 1E5;

        /// <summary>Fläche von <paramref name="subject"/> ohne die Fläche von <paramref name="clip"/>.</summary>
        public static IReadOnlyList<Polygon> Difference(IReadOnlyList<Polygon> subject, IReadOnlyList<Polygon> clip)
        {
            var clipper = new Clipper();
            clipper.AddPolygons(ToClipper(subject), PolyType.ptSubject);
            clipper.AddPolygons(ToClipper(clip), PolyType.ptClip);
            var result = new ClipperPolygons();
            clipper.Execute(ClipType.ctDifference, result, PolyFillType.pftNonZero, PolyFillType.pftNonZero);
            return ToPolygons(result);
        }

        /// <summary>Vergrößert (positiv) oder verkleinert (negativ) die Fläche um <paramref name="delta"/> Millimeter.</summary>
        public static IReadOnlyList<Polygon> Offset(IReadOnlyList<Polygon> polygons, double delta, bool round = false)
        {
            if (polygons.Count == 0 || delta == 0) return polygons;
            var result = Clipper.OffsetPolygons(ToClipper(polygons), delta * UnitsPerMm, round ? JoinType.jtRound : JoinType.jtMiter);
            return ToPolygons(result);
        }

        /// <summary>Rechteck gegen den Uhrzeigersinn, also als Fläche.</summary>
        public static Polygon Rectangle(Bounds2D b) => new Polygon(new[]
        {
            new Point2D(b.MinX, b.MinY), new Point2D(b.MaxX, b.MinY), new Point2D(b.MaxX, b.MaxY), new Point2D(b.MinX, b.MaxY),
        });

        /// <summary>Jedes Polygon als geschlossener Linienzug.</summary>
        public static IReadOnlyList<Polyline> ToClosedPolylines(IEnumerable<Polygon> polygons) =>
            polygons.Where(p => p.Points.Count > 1)
                .Select(p => new Polyline(p.Points.Concat(new[] { p.Points[0] }).ToList()))
                .ToList();

        private static ClipperPolygons ToClipper(IReadOnlyList<Polygon> polygons) =>
            polygons.Select(p => p.Points
                    .Select(v => new IntPoint((long)System.Math.Round(v.X * UnitsPerMm), (long)System.Math.Round(v.Y * UnitsPerMm)))
                    .ToList())
                .ToList();

        private static IReadOnlyList<Polygon> ToPolygons(ClipperPolygons polygons) =>
            polygons.Where(p => p.Count >= 3)
                .Select(p => new Polygon(p.Select(v => new Point2D(v.X / UnitsPerMm, v.Y / UnitsPerMm)).ToList()))
                .ToList();
    }
}
