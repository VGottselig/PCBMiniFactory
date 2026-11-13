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
using ParsedGerber = GerberLibrary.Core.ParsedGerber;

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
            foreach (var drills in DrillLayers())
            {
                polygons.AddRange(drills.DisplayShapes.Select(s => ToClipper(s, true)));
            }
            return ClipperConversion.ToPolygons(polygons);
        }

        /// <summary>Vereinte Flächen einer Lage, leer wenn es die Lage nicht gibt. Bei der Lötstoppmaske sind das die Öffnungen.</summary>
        public IReadOnlyList<Polygon> GetLayerPolygons(LayerKind kind, BoardSide side)
        {
            if (kind == LayerKind.Copper)
                return HasLayer(kind, side) ? GetCopperPolygons(side) : Array.Empty<Polygon>();
            if (kind == LayerKind.Outline)
                return GetOutline();
            var shapes = _set.PLSs
                .Where(l => ToLayerKind(l.Layer) == kind && ToBoardSide(l.Side) == side)
                .SelectMany(l => l.DisplayShapes)
                .Where(s => s.Vertices.Count >= 3)
                .ToList();
            return shapes.Count == 0 ? Array.Empty<Polygon>() : ClipperConversion.ToPolygons(Union(shapes));
        }

        /// <summary>Platinenkontur mit Aussparungen als Löchern, leer wenn keine Konturlage vorhanden ist.</summary>
        public IReadOnlyList<Polygon> GetOutline()
        {
            var shapes = _set.PLSs
                .Where(l => (l.Layer == GBoardLayer.Outline || l.Layer == GBoardLayer.Mill) && !l.Generated)
                .SelectMany(l => l.DisplayShapes)
                .Where(s => s.Vertices.Count >= 3)
                .Select(s => s.toPolygon())
                .ToList();
            if (shapes.Count == 0) return Array.Empty<Polygon>();
            // Gerade/ungerade: Die äußere Kontur ist Fläche, eine Kontur darin ein Ausschnitt.
            var clipper = new Clipper();
            clipper.AddPolygons(shapes, PolyType.ptSubject);
            var result = new ClipperPolygons();
            clipper.Execute(ClipType.ctUnion, result, PolyFillType.pftEvenOdd, PolyFillType.pftEvenOdd);
            return ClipperConversion.ToPolygons(result);
        }

        /// <summary>Alle Bohrungen aus den Bohrdateien. Langlöcher werden als Bohrung in ihrer Mitte geliefert.</summary>
        public IReadOnlyList<Drill> GetDrills()
        {
            var drills = new List<Drill>();
            foreach (var layer in DrillLayers())
            {
                foreach (var shape in layer.DisplayShapes)
                {
                    var v = shape.Vertices;
                    if (v.Count == 0) continue;
                    // Die Bohrungen liegen als Kreis-Polygone vor; der letzte Punkt wiederholt beim Schließen den ersten.
                    int n = v.Count > 1 && v[0].X == v[^1].X && v[0].Y == v[^1].Y ? v.Count - 1 : v.Count;
                    double cx = 0, cy = 0;
                    for (int i = 0; i < n; i++) { cx += v[i].X; cy += v[i].Y; }
                    cx /= n;
                    cy /= n;
                    double r = 0;
                    for (int i = 0; i < n; i++) r = Math.Max(r, Math.Sqrt((v[i].X - cx) * (v[i].X - cx) + (v[i].Y - cy) * (v[i].Y - cy)));
                    drills.Add(new Drill(new Point2D(cx, cy), Math.Round(2 * r, 3)));
                }
            }
            return drills;
        }

        /// <summary>Liest alle Lagen in ein von GerberLibrary unabhängiges Modell.</summary>
        public BoardData ToBoardData(string name = null)
        {
            var layers = new Dictionary<(LayerKind, BoardSide), IReadOnlyList<Polygon>>();
            foreach (var kind in new[] { LayerKind.Copper, LayerKind.SolderMask, LayerKind.Silk, LayerKind.Paste })
            {
                foreach (var side in new[] { BoardSide.Top, BoardSide.Bottom })
                {
                    var polygons = GetLayerPolygons(kind, side);
                    if (polygons.Count > 0) layers[(kind, side)] = polygons;
                }
            }
            return new BoardData(name ?? "", layers, GetDrills(), GetOutline());
        }

        /// <summary>Lädt Gerber-Daten und liest sie in ein <see cref="BoardData"/>.</summary>
        public static BoardData LoadBoardData(string path, Action<string> log = null)
        {
            string name = Path.GetFileNameWithoutExtension(path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            return Load(path, log).ToBoardData(name);
        }

        private IEnumerable<ParsedGerber> DrillLayers() =>
            _set.PLSs.Where(l => l.Layer == GBoardLayer.Drill && l.Side == GBoardSide.Both);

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
