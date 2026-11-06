using ClipperLib;
using PCBMiniFactory.Core;
using System.Collections.Generic;
using System.Linq;

namespace PCBMiniFactory.Import
{
    internal static class ClipperConversion
    {
        // Entspricht der Skalierung von PolyLine.toPolygon in GerberLibrary.
        private const double ClipperUnitsPerMm = 1E5;

        public static IReadOnlyList<Polygon> ToPolygons(List<List<IntPoint>> polygons)
        {
            return polygons
                .Select(p => new Polygon(p.Select(v => new Point2D(v.X / ClipperUnitsPerMm, v.Y / ClipperUnitsPerMm)).ToList()))
                .ToList();
        }
    }
}
