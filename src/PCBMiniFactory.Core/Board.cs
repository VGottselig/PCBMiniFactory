using System;
using System.Collections.Generic;
using System.Linq;

namespace PCBMiniFactory.Core
{
    public enum BoardSide
    {
        Top,
        Bottom,
        Both,
    }

    public enum LayerKind
    {
        Copper,
        SolderMask,
        Silk,
        Paste,
        Drill,
        Outline,
        Other,
    }

    /// <summary>Eine Bohrung mit Mittelpunkt und Durchmesser in Millimetern.</summary>
    public readonly record struct Drill(Point2D Center, double Diameter);

    /// <summary>Achsparalleles Rechteck in Millimetern.</summary>
    public readonly record struct Bounds2D(double MinX, double MinY, double MaxX, double MaxY)
    {
        public double Width => MaxX - MinX;
        public double Height => MaxY - MinY;
        public Point2D Center => new Point2D((MinX + MaxX) / 2, (MinY + MaxY) / 2);
        public bool IsEmpty => !(MaxX >= MinX && MaxY >= MinY);

        public bool Contains(Point2D p) => p.X >= MinX && p.Y >= MinY && p.X <= MaxX && p.Y <= MaxY;

        public static Bounds2D Empty => new Bounds2D(double.PositiveInfinity, double.PositiveInfinity, double.NegativeInfinity, double.NegativeInfinity);

        public static Bounds2D Of(IEnumerable<Point2D> points)
        {
            var b = Empty;
            foreach (var p in points) b = b.Include(p);
            return b;
        }

        public Bounds2D Include(Point2D p) =>
            new Bounds2D(Math.Min(MinX, p.X), Math.Min(MinY, p.Y), Math.Max(MaxX, p.X), Math.Max(MaxY, p.Y));

        public Bounds2D Include(Bounds2D other) =>
            other.IsEmpty ? this : IsEmpty ? other
            : new Bounds2D(Math.Min(MinX, other.MinX), Math.Min(MinY, other.MinY), Math.Max(MaxX, other.MaxX), Math.Max(MaxY, other.MaxY));

        public Bounds2D Inflate(double margin) => IsEmpty ? this : new Bounds2D(MinX - margin, MinY - margin, MaxX + margin, MaxY + margin);
    }

    /// <summary>
    /// Alle Daten einer Platine, die für die Bearbeitung gebraucht werden, unabhängig vom Dateiformat.
    /// Flächen sind vereint; Löcher haben die entgegengesetzte Umlaufrichtung.
    /// </summary>
    public sealed class BoardData
    {
        private readonly IReadOnlyDictionary<(LayerKind, BoardSide), IReadOnlyList<Polygon>> _layers;

        public BoardData(string name,
            IReadOnlyDictionary<(LayerKind, BoardSide), IReadOnlyList<Polygon>> layers,
            IReadOnlyList<Drill> drills,
            IReadOnlyList<Polygon> outline)
        {
            Name = name ?? "";
            _layers = layers ?? new Dictionary<(LayerKind, BoardSide), IReadOnlyList<Polygon>>();
            Drills = drills ?? Array.Empty<Drill>();
            Outline = outline ?? Array.Empty<Polygon>();
            Bounds = ComputeBounds();
        }

        public string Name { get; }

        public IReadOnlyList<Drill> Drills { get; }

        /// <summary>Platinenkontur. Leer, wenn die Daten keine Kontur enthalten.</summary>
        public IReadOnlyList<Polygon> Outline { get; }

        /// <summary>Ausdehnung der Kontur, ohne Kontur die aller Lagen.</summary>
        public Bounds2D Bounds { get; }

        public bool HasOutline => Outline.Count > 0;

        public bool HasLayer(LayerKind kind, BoardSide side) => Layer(kind, side).Count > 0;

        public IReadOnlyList<Polygon> Layer(LayerKind kind, BoardSide side) =>
            _layers.TryGetValue((kind, side), out var polygons) ? polygons : Array.Empty<Polygon>();

        /// <summary>Hat Kupfer auf der Unterseite und muss deshalb gewendet werden.</summary>
        public bool IsDoubleSided => HasLayer(LayerKind.Copper, BoardSide.Bottom);

        private Bounds2D ComputeBounds()
        {
            if (Outline.Count > 0)
                return Bounds2D.Of(Outline.SelectMany(p => p.Points));
            var b = Bounds2D.Of(_layers.Values.SelectMany(l => l).SelectMany(p => p.Points));
            foreach (var d in Drills)
                b = b.Include(new Bounds2D(d.Center.X - d.Diameter / 2, d.Center.Y - d.Diameter / 2, d.Center.X + d.Diameter / 2, d.Center.Y + d.Diameter / 2));
            return b;
        }
    }
}
