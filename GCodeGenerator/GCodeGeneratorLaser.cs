using System;
using System.Collections.Generic;
using System.Linq;

namespace GCodeGenerator
{
  public class GCodeGeneratorLaser : AGCodeGenerator
  {
    private string LaserONCommand = "M106";
    private string LaserOFFCommand = "M107";

    public GCodeGeneratorLaser(int mmProMin)
      : base(mmProMin)
    {
      this.Speed = mmProMin;
      this.LaserOff();
    }

    public void WriteLineGroups(List<List<Line>> lineGroups)
    {
      this.Add("; " + TimeSpan.FromSeconds(60.0 * lineGroups.Select<List<Line>, double>(lg => lg.Select<Line, double>(l => Math.Abs(l.X2 - l.X1)).Sum()).Sum() / Speed).ToString());
      foreach (List<Line> lineGroup in lineGroups)
        this.WriteLines(lineGroup);
      this.End();
    }

    public void WriteLines(List<Line> lines)
    {
      int mmPerMinute = 2000;
      bool flag = false;
      this.SetSpeed(mmPerMinute);
      this.MoveTo(lines.First<Line>().X1, lines.First<Line>().Y1);
      this.SetSpeed(this.Speed);
      foreach (Line line in lines)
      {
        if (this.Len(this._xPos - line.X1, this._yPos - line.Y1) < this.Len(this._xPos - line.X2, this._yPos - line.Y2))
        {
          this.MoveTo(line.X1, line.Y1);
          if (!flag)
          {
            this.LaserON();
            flag = true;
          }
          this.MoveTo(line.X2, line.Y2);
        }
        else
        {
          this.MoveTo(line.X2, line.Y2);
          if (!flag)
          {
            this.LaserON();
            flag = true;
          }
          this.MoveTo(line.X1, line.Y1);
        }
      }
      this.LaserOff();
    }

    private double Len(double v1, double v2) => Math.Sqrt(v1 * v1 + v2 * v2);

    private void LaserOff()
    {
      this.WaitMoveFinish();
      this.Add(this.LaserOFFCommand + " S0 ;Laser OFF");
      this.Pause(150);
    }

    private void LaserON()
    {
      this.WaitMoveFinish();
      this.Add(this.LaserONCommand + " S255 ;Laser ON");
      this.Pause(100);
    }
  }
}
