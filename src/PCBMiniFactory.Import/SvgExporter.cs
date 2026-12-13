using PCBMiniFactory.Core;
using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace PCBMiniFactory.Import
{
    /// <summary>
    /// Schreibt eine Vektorgrafik als SVG in mm. Kurven sind dabei schon Linienzüge. <see cref="SvgImporter.Load"/> liest
    /// die Datei mit denselben Koordinaten wieder ein.
    /// </summary>
    public static class SvgExporter
    {
        public static void Save(VectorDrawing drawing, string path) =>
            File.WriteAllText(path, ToSvg(drawing), new UTF8Encoding(false));

        public static string ToSvg(VectorDrawing drawing)
        {
            // Die Seite beginnt im Nullpunkt der Grafik, damit der Import dieselben Koordinaten liest. Was links oder
            // unterhalb liegt, steht außerhalb der Seite, bleibt aber in der Datei.
            var b = drawing.Bounds;
            double width = Math.Max(1, b.IsEmpty ? 0 : b.MaxX), height = Math.Max(1, b.IsEmpty ? 0 : b.MaxY);
            string N(double v) => Math.Round(v, 4).ToString(CultureInfo.InvariantCulture);

            var sb = new StringBuilder();
            sb.Append("<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n");
            sb.Append("<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"").Append(N(width)).Append("mm\" height=\"").Append(N(height))
              .Append("mm\" viewBox=\"0 0 ").Append(N(width)).Append(' ').Append(N(height)).Append("\">\n");
            foreach (var p in drawing.Paths)
            {
                var d = new StringBuilder();
                foreach (var line in p.Subpaths.Where(l => l.Points.Count > 0))
                {
                    bool closed = DrawingPath.IsClosed(line);
                    var pts = closed ? line.Points.Take(line.Points.Count - 1).ToList() : line.Points.ToList();
                    for (int i = 0; i < pts.Count; i++)
                        d.Append(i == 0 ? "M" : " L").Append(N(pts[i].X)).Append(',').Append(N(height - pts[i].Y));
                    if (closed) d.Append(" Z");
                    d.Append(' ');
                }
                sb.Append("  <path d=\"").Append(d.ToString().TrimEnd()).Append('"');
                if (p.IsFill)
                    sb.Append(" fill=\"").Append(p.Color).Append("\" stroke=\"none\" fill-rule=\"").Append(p.EvenOdd ? "evenodd" : "nonzero").Append('"');
                else
                    sb.Append(" fill=\"none\" stroke=\"").Append(p.Color).Append("\" stroke-width=\"0.1\"");
                sb.Append("/>\n");
            }
            sb.Append("</svg>\n");
            return sb.ToString();
        }
    }
}
