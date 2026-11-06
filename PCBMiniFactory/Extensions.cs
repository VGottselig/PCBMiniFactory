using ClipperLib;
using GerberLibrary.Core.Primitives;
using System.Collections.Generic;
using System.Linq;



namespace PCBMiniFactory
{
    using Polygon = List<IntPoint>;
    using Polygons = List<List<IntPoint>>;
    using Polylines = List<PolyLine>;

    public static class Extensions
    {
        public static Polygon ToPolygon(this PolyLine s, bool hole)
        {
            var p = s.toPolygon();
            s.CheckIfHole();
            if (s.Hole != hole) p.Reverse();
            return p;
        }

        public static PolyLine ToPolyline(this Polygon p)
        {
            var polyline = new PolyLine();
            polyline.fromPolygon(p);
            polyline.CheckIfHole();
            return polyline;
        }

        public static Polylines ToPolylines(this Polygons polygons)
        {
            return polygons.Select(p => p.ToPolyline()).ToList();
        }

        public static Polygons ToPolygons(this Polylines polylines, bool hole)
        {
            return polylines.Select(p => p.ToPolygon(hole)).ToList();
        }
    }
}
