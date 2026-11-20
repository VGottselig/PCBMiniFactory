using ClipperLib;
using GerberLibrary.Core.Primitives;
using PCBMiniFactory.Core;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;

namespace PCBMiniFactory.Import
{
    using ClipperPolygons = List<List<IntPoint>>;

    public static partial class SvgImporter
    {
        /// <summary>Liest die Füllflächen einer SVG-Datei als Polygone in Millimetern.</summary>
        public static IReadOnlyList<Polygon> GetPolygons(string path)
        {
            var polygons = new ClipperPolygons();
            var renderer = new SvgRenderer(path);
            renderer.PathList.ForEach(p => polygons.Add(ToClipper(p)));

            var clipper = new Clipper();
            clipper.AddPolygons(polygons, PolyType.ptSubject);
            var union = new ClipperPolygons();
            clipper.Execute(ClipType.ctUnion, union, PolyFillType.pftEvenOdd, PolyFillType.pftEvenOdd);
            return ClipperConversion.ToPolygons(union);
        }

        /// <summary>Liest Füllungen und Linien einer SVG-Datei mit ihren Farben, in Millimetern mit Y nach oben.</summary>
        public static VectorDrawing Load(string path)
        {
            using var renderer = new SvgRenderer(path);
            return new VectorDrawing(System.IO.Path.GetFileNameWithoutExtension(path), renderer.Paths.ToList());
        }

        private static List<IntPoint> ToClipper(List<PointF> path)
        {
            var polyline = new PolyLine();
            polyline.Vertices = path.Select(p => new PointD(p.X, p.Y)).ToList();
            return polyline.toPolygon();
        }
    }
}
