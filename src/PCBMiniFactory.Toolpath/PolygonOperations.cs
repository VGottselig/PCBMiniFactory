using ClipperLib;
using PCBMiniFactory.Core;
using System;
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

        /// <summary>
        /// Vereinigt Polygone zu einer Fläche. Mit <paramref name="evenOdd"/> sind Bereiche, die eine gerade Zahl von
        /// Polygonen überdecken, Löcher (SVG „evenodd“); sonst zählt jede Überdeckung als Fläche (SVG „nonzero“).
        /// </summary>
        public static IReadOnlyList<Polygon> Union(IReadOnlyList<Polygon> polygons, bool evenOdd = false)
        {
            if (polygons.Count == 0) return polygons;
            var clipper = new Clipper();
            clipper.AddPolygons(ToClipper(polygons), PolyType.ptSubject);
            var result = new ClipperPolygons();
            var fill = evenOdd ? PolyFillType.pftEvenOdd : PolyFillType.pftNonZero;
            clipper.Execute(ClipType.ctUnion, result, fill, fill);
            return ToPolygons(result);
        }

        /// <summary>Vorzeichenbehaftete Fläche in mm²: positiv gegen den Uhrzeigersinn (Fläche), negativ im Uhrzeigersinn (Loch).</summary>
        public static double SignedArea(Polygon polygon)
        {
            var p = polygon.Points;
            double sum = 0;
            for (int i = 0, j = p.Count - 1; i < p.Count; j = i++)
                sum += (p[j].X - p[i].X) * (p[j].Y + p[i].Y);
            return sum / 2;
        }

        /// <summary>Vergrößert (positiv) oder verkleinert (negativ) die Fläche um <paramref name="delta"/> Millimeter.</summary>
        public static IReadOnlyList<Polygon> Offset(IReadOnlyList<Polygon> polygons, double delta, bool round = false)
        {
            if (polygons.Count == 0 || delta == 0) return polygons;
            var clipper = ToClipper(polygons);
            var result = round ? RoundOffset(clipper, delta * UnitsPerMm) : Clipper.OffsetPolygons(clipper, delta * UnitsPerMm, JoinType.jtMiter);
            return ToPolygons(result);
        }

        /// <summary>
        /// Runder Versatz in Clipper-Einheiten. Clipper rundet ohne Angabe auf 0,25 Einheiten (2,5 nm) genau und setzt dann
        /// an jede Ecke einen Bogen mit bis zu 222 Punkten je Vollkreis; die Punktzahl wächst von Schritt zu Schritt und
        /// macht jede weitere Flächenoperation langsam. Hier weicht der Bogen höchstens 1 % des Radius ab (rund 22 Punkte je
        /// Vollkreis), aber nie mehr als 2 µm.
        /// </summary>
        internal static ClipperPolygons RoundOffset(ClipperPolygons polygons, double delta) =>
            Clipper.OffsetPolygons(polygons, delta, JoinType.jtRound, ArcTolerance(delta));

        private static double ArcTolerance(double radius) => Math.Max(0.25, Math.Min(Math.Abs(radius) * 0.01, 0.002 * UnitsPerMm));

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
