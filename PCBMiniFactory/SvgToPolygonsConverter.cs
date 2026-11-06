using ClipperLib;
using GerberLibrary.Core.Primitives;
using Svg;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace PCBMiniFactory
{
    using Polylines = List<PolyLine>;
    using Polygons = List<List<IntPoint>>;

    public partial class SvgToPolygonsConverter
    {

        public static Polygons GetPolygons(string path)
        {
            var polygons = new Polygons();
            var render = new SvgRenderer(path);
            var pathlist = render.PathList;
            pathlist.ForEach(p => polygons.Add(ShapeToPolygon(p)));

            var c = new Clipper();
            c.AddPolygons(polygons, PolyType.ptSubject);
            Polygons clipperPolygons = new Polygons();
            var ok = c.Execute(ClipType.ctUnion, clipperPolygons, PolyFillType.pftEvenOdd, PolyFillType.pftEvenOdd);
            return clipperPolygons;
        }

        private static List<IntPoint> ShapeToPolygon(List<PointF> p)
        {
            return ShapeToPolyLine(p).toPolygon();
        }


        private static PolyLine ShapeToPolyLine(List<PointF> path)
        {
            var polyline = new PolyLine();
            polyline.Vertices = path.Select(p => new PointD(p.X, p.Y)).ToList();
            return polyline;
        }
    }
}
