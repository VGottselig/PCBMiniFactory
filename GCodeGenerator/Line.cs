using System;
using System.Collections.Generic;
using System.Linq;

namespace GCodeGenerator
{
  public class Line
  {
    public double X1 { get; set; }

    public double Y1 { get; set; }

    public double X2 { get; set; }

    public double Y2 { get; set; }

    public int speed { get; set; }

    public bool IstBenachbartZu(Line l, double yAbstand)
    {
      if (Math.Abs(this.Y1 - l.Y1) > Math.Abs(yAbstand) * 1.2)
        return false;
      if (l.X1 > l.X2 || this.X1 > this.X2)
        throw new Exception("nicht sortiert");
      return l.X2 >= this.X1 && l.X1 <= this.X2;
    }

    public static void LinesToMinMin(List<Line> lines)
    {
      double xmin = lines.Select<Line, double>(l => Math.Min(l.X1, l.X2)).Min();
      double ymin = lines.Select<Line, double>(l => l.Y1).Min();
      lines.ForEach(l =>
     {
         l.X1 -= xmin;
         l.X2 -= xmin;
         l.Y1 -= ymin;
         l.Y2 -= ymin;
     });
    }

    public static void VMirror(List<List<Line>> lineGroups)
    {
      List<Line> list = lineGroups.SelectMany<List<Line>, Line>(lg => lg).ToList<Line>();
      list.ForEach(l =>
     {
         double num1 = -1.0 * l.X2;
         double num2 = -1.0 * l.X1;
         l.X1 = num1;
         l.X2 = num2;
     });
      Line.LinesToMinMin(list);
    }

    public static void HMirror(List<List<Line>> lineGroups)
    {
      List<Line> list = lineGroups.SelectMany<List<Line>, Line>(lg => lg).ToList<Line>();
      list.ForEach(l =>
     {
         l.Y1 *= -1.0;
         l.Y2 *= -1.0;
     });
      Line.LinesToMinMin(list);
    }

    public static List<List<Line>> MergeLineGroups(List<List<Line>> lineGroups)
    {
      List<double> list = lineGroups.First<List<Line>>().Take<Line>(2).Select<Line, double>(l => l.Y1).ToList<double>();
      double dy = list.Last<double>() - list.First<double>();
      List<List<Line>> lineGroups1 = Line.MergeLineGroupsOnce(lineGroups, dy);
      int count;
      do
      {
        count = lineGroups1.Count;
        lineGroups1 = Line.MergeLineGroupsOnce(lineGroups1, dy);
      }
      while (lineGroups1.Count < count);
      return lineGroups1;
    }

    private static List<List<Line>> MergeLineGroupsOnce(
      List<List<Line>> lineGroups,
      double dy)
    {
      List<List<Line>> source = new List<List<Line>>();
      source.AddRange(lineGroups);
      List<List<Line>> lineListList = new List<List<Line>>();
      while (source.Count > 0)
      {
        List<Line> refGroup = source.FirstOrDefault<List<Line>>();
        List<Line> lineList = new List<Line>();
        foreach (List<Line> collection in source.Where<List<Line>>(lg => Line.IsLinegropsConnected(lg, refGroup, dy)).ToList<List<Line>>())
        {
          lineList.AddRange(collection);
          source.Remove(collection);
        }
        lineListList.Add(lineList);
      }
      return lineListList;
    }

    private static bool IsLinegropsConnected(List<Line> lg1, List<Line> lg2, double yAbstand)
    {
      foreach (Line line in lg1)
      {
        Line l1 = line;
        if (lg2.Where<Line>(l2 => l2.IstBenachbartZu(l1, yAbstand)).Count<Line>() > 0)
          return true;
      }
      return false;
    }

    public static List<List<Line>> GroupLines(List<Line> lines, double dy)
    {
      List<List<Line>> lineListList = new List<List<Line>>();
      List<Line> toGroup = new List<Line>();
      toGroup.AddRange(lines);
      for (toGroup = toGroup.OrderBy<Line, double>(l => l.Y1).ToList<Line>(); toGroup.Count > 0; toGroup = toGroup.OrderBy<Line, double>(l => l.Y1).ToList<Line>())
      {
        Line l1 = toGroup.First<Line>();
        List<Line> lineList = new List<Line>();
        foreach (Line line in toGroup)
        {
          if (line.IstBenachbartZu(l1, dy))
          {
            lineList.Add(line);
            l1 = line;
          }
          else if (Math.Abs(line.Y1 - l1.Y1) > Math.Abs(dy * 1.2))
            break;
        }
        lineListList.Add(lineList);
        lineList.ForEach(l => toGroup.Remove(l));
      }
      return lineListList;
    }
  }
}
