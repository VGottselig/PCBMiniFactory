using System.Collections.Generic;

namespace PCBMiniFactory.Core
{
    /// <summary>Punkt in Millimetern.</summary>
    public readonly record struct Point2D(double X, double Y);

    /// <summary>Geschlossene Kontur. Der letzte Punkt verbindet sich implizit mit dem ersten; die Umlaufrichtung unterscheidet Fläche und Loch.</summary>
    public sealed record Polygon(IReadOnlyList<Point2D> Points);

    /// <summary>Linienzug in Millimetern, der genau in der angegebenen Punktfolge abgefahren wird.</summary>
    public sealed record Polyline(IReadOnlyList<Point2D> Points);
}
