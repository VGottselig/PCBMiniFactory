using ClipperLib;
using System;
using System.Collections.Generic;
using System.Linq;

namespace PCBMiniFactory
{
    using Polygons = List<List<IntPoint>>;

    public class OffsetPolyLinesCalculator
    {
        // Entspricht der Skalierung von PolyLine.toPolygon in GerberLibrary.
        private const double ClipperUnitsPerMm = 1E5;

        public static PolyContainer Negative(Polygons unionPolygons, float width, int count)
        {
            RequireWidth(width);
            if (count < 0) throw new ArgumentOutOfRangeException(nameof(count), count, "Die Anzahl darf nicht negativ sein.");
            return ToSortedContainer(GetOutwardShells(unionPolygons, Math.Abs(width), count));
        }

        public static PolyContainer Positive(Polygons polygons, float width)
        {
            RequireWidth(width);
            return ToSortedContainer(GetInwardFill(polygons, Math.Abs(width)));
        }

        private static void RequireWidth(float width)
        {
            if (width == 0) throw new ArgumentOutOfRangeException(nameof(width), width, "Die Linienbreite darf nicht 0 sein.");
        }

        private static PolyContainer ToSortedContainer(List<Polygons> offsetPoly)
        {
            if (offsetPoly.Count == 0) return new PolyContainer();
            Polygons offsetPolygons = SortByNearestStart(offsetPoly.SelectMany(p => p).ToList());
            Polygons outlinePolygons = SortByNearestStart(offsetPoly.First());
            return new PolyContainer() { Shapes = outlinePolygons.ToPolylines(), OffsetShapes = offsetPolygons.ToPolylines() };
        }

        private static List<Polygons> GetOutwardShells(Polygons polygons, float width, int count)
        {
            var shells = new List<Polygons>();
            double offset = width * ClipperUnitsPerMm;
            for (int i = 0; i < count && polygons.Count > 0; i++)
            {
                polygons = Clipper.OffsetPolygons(polygons, offset, JoinType.jtMiter);
                if (polygons.Count == 0) break;
                shells.Add(polygons);
            }
            return shells;
        }

        private static List<Polygons> GetInwardFill(Polygons polygons, float width)
        {
            var shells = new List<Polygons>();
            if (polygons.Count == 0) return shells;

            double offset = -width * ClipperUnitsPerMm;
            // Eine nach innen schrumpfende Fläche ist spätestens nach der halben Ausdehnung leer.
            // Die Grenze schützt nur vor einer Endlosschleife, im Normalfall wird sie nicht erreicht.
            int maxSteps = (int)Math.Ceiling(LargestExtent(polygons) / 2 / -offset) + 2;
            while (true)
            {
                polygons = Clipper.OffsetPolygons(polygons, offset, JoinType.jtMiter);
                if (polygons.Count == 0) return shells;
                if (shells.Count >= maxSteps)
                    throw new InvalidOperationException("Die Fläche wird beim Füllen nicht kleiner.");
                shells.Add(polygons);
            }
        }

        private static double LargestExtent(Polygons polygons)
        {
            var points = polygons.SelectMany(p => p).ToList();
            return Math.Max(
                points.Max(p => p.X) - points.Min(p => p.X),
                points.Max(p => p.Y) - points.Min(p => p.Y));
        }

        private static Polygons SortByNearestStart(Polygons polygons)
        {
            var remaining = polygons.Where(p => p.Count > 0).ToList();
            var sorted = new Polygons(remaining.Count);
            var position = new IntPoint();
            while (remaining.Count > 0)
            {
                int nearest = 0;
                double nearestDistance = double.MaxValue;
                for (int i = 0; i < remaining.Count; i++)
                {
                    double distance = Distance(remaining[i][0], position);
                    if (distance < nearestDistance)
                    {
                        nearest = i;
                        nearestDistance = distance;
                    }
                }
                sorted.Add(remaining[nearest]);
                position = remaining[nearest][0];
                remaining.RemoveAt(nearest);
            }
            return sorted;
        }

        private static double Distance(IntPoint a, IntPoint b)
        {
            return Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));
        }
    }
}
