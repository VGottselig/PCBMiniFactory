using System;
using System.Collections.Generic;
using System.Linq;

namespace PCBMiniFactory.Core
{
    /// <summary>
    /// Ein gezeichneter Pfad einer Vektorgrafik in mm mit Y nach oben: entweder eine Füllung oder eine Linie (Kontur).
    /// Ein SVG-Element mit Füllung und Linie ergibt zwei Pfade.
    /// </summary>
    /// <param name="IsFill">Füllung; sonst Linie.</param>
    /// <param name="Color">Farbe als „#RRGGBB“.</param>
    /// <param name="Subpaths">Teilpfade. Geschlossene enden auf ihrem Anfangspunkt.</param>
    /// <param name="EvenOdd">Füllregel „evenodd“: Überlappungen innerhalb des Pfads sind Löcher.</param>
    public sealed record DrawingPath(bool IsFill, string Color, IReadOnlyList<Polyline> Subpaths, bool EvenOdd = false)
    {
        public static bool IsClosed(Polyline line) => line.Points.Count > 2 && line.Points[0] == line.Points[^1];
    }

    /// <summary>Eine Vektorgrafik, z. B. aus einer SVG-Datei.</summary>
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

        /// <summary>Alle vorkommenden Farben, sortiert.</summary>
        public IReadOnlyList<string> Colors { get; }
    }
}
