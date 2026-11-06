using ClipperLib;
using System;
using System.Collections.Generic;
using System.Linq;

namespace PCBMiniFactory
{
    using Polygons = List<List<IntPoint>>;

    public class OffsetPolyLinesCalculator
    {
        public static PolyContainer Negative(Polygons unionPolygons, float width, int count)
        {
            width = -Math.Abs(width);
            return GetSortedOffsetPolyContainer(unionPolygons, width, count);
        }

        public static PolyContainer Positive(Polygons polygons, float width)
        {
            int count = -1;
            width = Math.Abs(width);
            return GetSortedOffsetPolyContainer(polygons, width, count);
        }

        private static PolyContainer GetSortedOffsetPolyContainer(Polygons polygons, float width, int count)
        {
            if (polygons.Count == 0) return new PolyContainer();
            List<Polygons> offsetPoly = GetOffsetShapes(polygons, width, count);
            if (offsetPoly.Count == 0) return new PolyContainer();
            Polygons offsetPolygons = SortByNearestStart(offsetPoly.SelectMany(p => p).ToList());
            Polygons outlinePolygons = SortByNearestStart(offsetPoly.First());
            return new PolyContainer() { Shapes = outlinePolygons.ToPolylines(), OffsetShapes = offsetPolygons.ToPolylines() };
        }

        private static List<Polygons> GetOffsetShapes(Polygons unionPolygon, float offsetStep, int stepps = -1)
        {
            double offset = -offsetStep * 1E5;
            var offsetPolyLines = new List<Polygons>();
            while (stepps != 0 && stepps > -290)
            {
                unionPolygon = Clipper.OffsetPolygons(unionPolygon, offset, JoinType.jtMiter);
                if (unionPolygon.Count == 0) break;
                offsetPolyLines.Add(unionPolygon);
                stepps--;
            }
            return offsetPolyLines;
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
