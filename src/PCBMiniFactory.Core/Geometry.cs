using System.Collections.Generic;

namespace PCBMiniFactory.Core
{
    /// <summary>Point in millimetres.</summary>
    public readonly record struct Point2D(double X, double Y);

    /// <summary>Closed contour. The last point connects implicitly to the first; the winding direction tells area from hole.</summary>
    public sealed record Polygon(IReadOnlyList<Point2D> Points);

    /// <summary>Polyline in millimetres, followed exactly in the given order of points.</summary>
    public sealed record Polyline(IReadOnlyList<Point2D> Points);
}
