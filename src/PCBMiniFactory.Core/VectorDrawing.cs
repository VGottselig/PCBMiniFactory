using System;
using System.Collections.Generic;
using System.Linq;

namespace PCBMiniFactory.Core
{
    /// <summary>
    /// A drawn path of a vector drawing in mm with Y up: either a fill or a line (stroke).
    /// An SVG element with fill and stroke yields two paths.
    /// </summary>
    /// <param name="IsFill">Fill; otherwise line.</param>
    /// <param name="Color">Colour as "#RRGGBB".</param>
    /// <param name="Subpaths">Subpaths. Closed ones end at their starting point.</param>
    /// <param name="EvenOdd">Fill rule "evenodd": overlaps within the path are holes.</param>
    public sealed record DrawingPath(bool IsFill, string Color, IReadOnlyList<Polyline> Subpaths, bool EvenOdd = false)
    {
        public static bool IsClosed(Polyline line) => line.Points.Count > 2 && line.Points[0] == line.Points[^1];
    }

    /// <summary>A vector drawing, e.g. from an SVG file.</summary>
    public sealed class VectorDrawing
    {
        public VectorDrawing(string name, IReadOnlyList<DrawingPath> paths)
        {
            Name = name ?? "";
            Paths = paths ?? throw new ArgumentNullException(nameof(paths));
            Bounds = Bounds2D.Of(paths.SelectMany(p => p.Subpaths).SelectMany(l => l.Points));
            Colors = paths.Select(p => p.Color).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(c => c, StringComparer.OrdinalIgnoreCase).ToList();
        }

        public string Name { get; }
        public IReadOnlyList<DrawingPath> Paths { get; }
        public Bounds2D Bounds { get; }

        /// <summary>All colours that occur, sorted.</summary>
        public IReadOnlyList<string> Colors { get; }
    }
}
