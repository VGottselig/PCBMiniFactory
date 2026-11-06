using GCodeGenerator;
using GerberLibrary.Core.Primitives;
using System.Collections.Generic;
using System.Linq;
using Line = GCodeGenerator.Line;

namespace PCBMiniFactory
{
    /// <summary>Wandelt berechnete Laserbahnen in einen fertigen G-Code-Lauf um.</summary>
    public static class LaserGCodeWriter
    {
        public static GCodeGeneratorLaser Create(IEnumerable<PolyLine> shapes, int speed)
        {
            var generator = new GCodeGeneratorLaser(speed);
            generator.HomeXY();
            foreach (var shape in shapes)
            {
                if (shape.Vertices.Count < 2) continue;
                generator.WriteLines(ToLines(shape));
            }
            generator.End();
            return generator;
        }

        private static List<Line> ToLines(PolyLine shape)
        {
            var lines = new List<Line>();
            var current = shape.Vertices.First();
            foreach (var vertex in shape.Vertices.Skip(1))
            {
                lines.Add(new Line { X1 = current.X, Y1 = current.Y, X2 = vertex.X, Y2 = vertex.Y });
                current = vertex;
            }
            return lines;
        }
    }
}
