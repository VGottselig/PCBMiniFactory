using PCBMiniFactory.Core;
using System.Collections.Generic;

namespace GCodeGenerator
{
    /// <summary>Wandelt berechnete Laserbahnen in einen fertigen G-Code-Lauf um.</summary>
    public static class LaserGCodeWriter
    {
        public static GCodeGeneratorLaser Create(IEnumerable<Polyline> passes, int speed)
        {
            var generator = new GCodeGeneratorLaser(speed);
            generator.HomeXY();
            foreach (var pass in passes)
            {
                if (pass.Points.Count < 2) continue;
                generator.WriteLines(ToLines(pass));
            }
            generator.End();
            return generator;
        }

        private static List<Line> ToLines(Polyline pass)
        {
            var lines = new List<Line>(pass.Points.Count - 1);
            for (int i = 1; i < pass.Points.Count; i++)
            {
                Point2D from = pass.Points[i - 1];
                Point2D to = pass.Points[i];
                lines.Add(new Line { X1 = from.X, Y1 = from.Y, X2 = to.X, Y2 = to.Y });
            }
            return lines;
        }
    }
}
