using ClipperLib;
using GerberLibrary;
using GerberLibrary.Core;
using GerberLibrary.Core.Primitives;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace PCBMiniFactory
{
    using Polylines = List<PolyLine>;
    using Polygons = List<List<IntPoint>>;

    public class GrbToPolygonsConverter
    {
        public static Polygons GetCopperPolygons(GerberSet gs, BoardSide side)
        {
            Polylines copper = gs.PLSs.First(pls => pls.Layer == BoardLayer.Copper && pls.Side == side).DisplayShapes;
            Polygons unionPolygons = GetUnionPolygons(copper);
            var drillLayer = gs.PLSs.FirstOrDefault(pls => pls.Layer == BoardLayer.Drill && pls.Side == BoardSide.Both);
            if (drillLayer != null)
            {
                unionPolygons.AddRange(drillLayer.DisplayShapes.ToPolygons(true));
            }
            return unionPolygons;
        }

        public static GerberSet Load(string path, ProgressLog logger)
        {
            GerberSet gs = new GerberSet();
            if (File.Exists(path))
                gs.AddBoardsToSet(new List<string>() { path }, true, logger);
            else if (Directory.Exists(path))
                gs.AddBoardsToSet(Directory.GetFiles(path).ToList(), true, logger);
            return gs;
        }

        private static Polygons GetUnionPolygons(Polylines shapes)
        {
            var c = new Clipper();
            // Die Shapes sind hier noch einzeln (z. B. Via und Leiterbahn) und werden zuerst vereint.
            c.AddPolygons(shapes.Select(s => s.ToPolygon(false)).ToList(), PolyType.ptSubject);
            Polygons unionPolygons = new Polygons();
            c.Execute(ClipType.ctUnion, unionPolygons, PolyFillType.pftPositive, PolyFillType.pftPositive);
            return unionPolygons;
        }
    }
}
