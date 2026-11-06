using ClipperLib;
using GerberLibrary;
using GerberLibrary.Core.Primitives;
using PCBMiniFactory.Core;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using GBoardLayer = GerberLibrary.Core.BoardLayer;
using GBoardSide = GerberLibrary.Core.BoardSide;
using GerberSet = GerberLibrary.Core.GerberSet;

namespace PCBMiniFactory.Import
{
    using ClipperPolygons = List<List<IntPoint>>;

    /// <summary>Eine geladene Platine aus einem Gerber-Ordner oder einer ZIP-Datei.</summary>
    public sealed class GerberBoard
    {
        private readonly GerberSet _set;

        private GerberBoard(GerberSet set)
        {
            _set = set;
        }

        public static GerberBoard Load(string path, Action<string> log = null)
        {
            var logger = new DelegateProgressLog(log);
            var set = new GerberSet();
            if (File.Exists(path))
                set.AddBoardsToSet(new List<string> { path }, true, logger);
            else if (Directory.Exists(path))
                set.AddBoardsToSet(Directory.GetFiles(path).ToList(), true, logger);
            else
                throw new FileNotFoundException("Die Gerber-Daten wurden nicht gefunden.", path);
            return new GerberBoard(set);
        }

        public bool HasLayer(LayerKind kind, BoardSide side)
        {
            return _set.PLSs.Any(l => ToLayerKind(l.Layer) == kind && ToBoardSide(l.Side) == side);
        }

        /// <summary>Kupferflächen einer Seite, vereint und mit den Bohrungen als Löchern.</summary>
        public IReadOnlyList<Polygon> GetCopperPolygons(BoardSide side)
        {
            var copper = _set.PLSs.First(l => l.Layer == GBoardLayer.Copper && ToBoardSide(l.Side) == side).DisplayShapes;
            ClipperPolygons polygons = Union(copper);
            var drills = _set.PLSs.FirstOrDefault(l => l.Layer == GBoardLayer.Drill && l.Side == GBoardSide.Both);
            if (drills != null)
            {
                polygons.AddRange(drills.DisplayShapes.Select(s => ToClipper(s, true)));
            }
            return ClipperConversion.ToPolygons(polygons);
        }

        private static ClipperPolygons Union(List<PolyLine> shapes)
        {
            var clipper = new Clipper();
            // Die Shapes sind hier noch einzeln (z. B. Via und Leiterbahn) und werden zuerst vereint.
            clipper.AddPolygons(shapes.Select(s => ToClipper(s, false)).ToList(), PolyType.ptSubject);
            var union = new ClipperPolygons();
            clipper.Execute(ClipType.ctUnion, union, PolyFillType.pftPositive, PolyFillType.pftPositive);
            return union;
        }

        private static List<IntPoint> ToClipper(PolyLine shape, bool hole)
        {
            var polygon = shape.toPolygon();
            shape.CheckIfHole();
            if (shape.Hole != hole) polygon.Reverse();
            return polygon;
        }

        private static BoardSide ToBoardSide(GBoardSide side)
        {
            return side switch
            {
                GBoardSide.Top => BoardSide.Top,
                GBoardSide.Bottom => BoardSide.Bottom,
                _ => BoardSide.Both,
            };
        }

        private static LayerKind ToLayerKind(GBoardLayer layer)
        {
            return layer switch
            {
                GBoardLayer.Copper => LayerKind.Copper,
                GBoardLayer.SolderMask => LayerKind.SolderMask,
                GBoardLayer.Silk => LayerKind.Silk,
                GBoardLayer.Paste => LayerKind.Paste,
                GBoardLayer.Drill => LayerKind.Drill,
                GBoardLayer.Outline => LayerKind.Outline,
                _ => LayerKind.Other,
            };
        }

        private sealed class DelegateProgressLog : ProgressLog
        {
            private readonly Action<string> _log;

            public DelegateProgressLog(Action<string> log)
            {
                _log = log;
            }

            public override void AddString(string text, float progress = -1)
            {
                _log?.Invoke(text);
            }
        }
    }
}
