using System;

namespace GCodeGenerator
{
  public class Point
  {
    public double X { get; set; }

    public double Y { get; set; }

    public double AbstandZu(Point p) => Math.Sqrt(Math.Pow(this.X - p.X, 2.0) + Math.Pow(this.Y - p.Y, 2.0));
  }
}
