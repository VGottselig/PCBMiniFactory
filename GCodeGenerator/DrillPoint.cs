using System;
using System.Collections.Generic;
using System.Linq;

namespace GCodeGenerator
{
  public class DrillPoint : Point
  {
    public double Diameter { get; set; }

    public static List<DrillPoint> GetDrillPoints(List<List<Line>> linegroups)
    {
      List<List<Line>> lineListList = Line.MergeLineGroups(linegroups);
      List<DrillPoint> erg = new List<DrillPoint>();
      lineListList.ForEach(lg => erg.Add(DrillPoint.GetDrillPoint(lg)));
      DrillPoint tmp = erg.OrderBy<DrillPoint, double>(p => p.Y).ThenBy<DrillPoint, double>(p => p.X).First<DrillPoint>();
      List<DrillPoint> source = new List<DrillPoint>(erg);
      List<DrillPoint> drillPoints = new List<DrillPoint>();
      while (source.Count > 0)
      {
        DrillPoint drillPoint = source.OrderBy<DrillPoint, double>(p => p.AbstandZu(tmp)).First<DrillPoint>();
        source.Remove(drillPoint);
        tmp = drillPoint;
        drillPoints.Add(drillPoint);
      }
      return drillPoints;
    }

    private static DrillPoint GetDrillPoint(List<Line> lines)
    {
      DrillPoint drillPoint = new DrillPoint();
      IEnumerable<IGrouping<double, Line>> groupings = lines.GroupBy<Line, double>(l => l.Y1).Where<IGrouping<double, Line>>(g => g.Count<Line>() == 2);
      List<Point> source1 = new List<Point>();
      foreach (IGrouping<double, Line> source2 in groupings)
      {
        IOrderedEnumerable<Line> source3 = source2.OrderBy<Line, double>(l => l.X1);
        source1.Add(new Point()
        {
          X = source3.First<Line>().X2,
          Y = source2.Key
        });
        source1.Add(new Point()
        {
          X = source3.Last<Line>().X1,
          Y = source2.Key
        });
      }
      if (source1.Count == 0)
        return new DrillPoint();
      drillPoint.X = source1.Select<Point, double>(p => p.X).Sum() / source1.Count;
      drillPoint.Y = source1.Select<Point, double>(p => p.Y).Sum() / source1.Count;
      double num1 = source1.Select<Point, double>(p => p.X).Max() - source1.Select<Point, double>(p => p.X).Min();
      double num2 = source1.Select<Point, double>(p => p.Y).Max() - source1.Select<Point, double>(p => p.Y).Min();
      drillPoint.Diameter = (num1 + num2) / 2.0;
      return drillPoint;
    }

    public static void ToZero(List<DrillPoint> points)
    {
      double num1 = points.Select<DrillPoint, double>(p => p.X).Min();
      double num2 = points.Select<DrillPoint, double>(p => p.Y).Min();
      foreach (DrillPoint point in points)
      {
        point.X -= num1;
        point.Y -= num2;
      }
    }

    public static void ToFirst(List<DrillPoint> points)
    {
      double x = points.First<DrillPoint>().X;
      double y = points.First<DrillPoint>().Y;
      foreach (DrillPoint point in points)
      {
        point.X -= x;
        point.Y -= y;
      }
    }
  }
}
