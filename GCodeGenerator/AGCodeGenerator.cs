using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace GCodeGenerator
{
  public class AGCodeGenerator
  {
    public double _xPos = 0.0;
    public double _yPos = 0.0;
    public double _zPos = 0.0;

    public int Speed { get; set; }

    public List<string> GCode { get; set; }

    public bool Comments { get; private set; }

    public AGCodeGenerator(int speed)
    {
      this.Speed = speed;
      this.GCode = new List<string>();
      this.Add("G90 ;Set to Absolute Positioning");
      this.Add("G21 ;Units to mm");
      this.SetSpeed(this.Speed);
      this.Pause();
    }

    public void MoveTo(double x, double y)
    {
      x = Math.Round(x, 6);
      y = Math.Round(y, 6);
      if (this._xPos == x && this._yPos == y)
        return;
      string line = "G1 X" + x.ToString(CultureInfo.InvariantCulture) + " Y" + y.ToString(CultureInfo.InvariantCulture);
      if (this.Comments)
        line += " ;Move";
      this.Add(line);
      this._xPos = x;
      this._yPos = y;
    }

    public void HomeXY()
    {
      this.Add("G28 X0 Y0 ;Home the X and Y axes");
      this._xPos = 0.0;
      this._yPos = 0.0;
    }

    public void HomeZ()
    {
      double z = 14.0;
      if (this._zPos < z)
        this.SetZ(z);
      this.Add("G28 Z0 ;Home Z");
      this._zPos = 0.0;
    }

    public void SetZ(double z)
    {
      this.Add("G1 Z" + z.ToString(CultureInfo.InvariantCulture) + " ;Set Z");
      this.WaitMoveFinish();
      this._zPos = z;
    }

    public void End()
    {
      this.Add("M18 ;Disable all stepper motors");
    }

    public void WaitMoveFinish() => this.Add("M400 ;Wait for current moves to finish");

    public void Pause(int milliSeconds = 0) => this.Add("G4 P" + milliSeconds.ToString() + " ;Pause");

    public void SetSpeed(int mmPerMinute) => this.Add("G1 F" + mmPerMinute.ToString() + " ;Set feedrate to mm/min");

    public void Add(string line) => this.GCode.Add(line);

    public void Save(string path) => File.WriteAllLines(path, GCode);

    public void Shake()
    {
      for (int index = 0; index < 3600; ++index)
      {
        this.MoveTo(0.0, 3.0);
        this.MoveTo(0.0, 0.0);
      }
    }
  }
}
