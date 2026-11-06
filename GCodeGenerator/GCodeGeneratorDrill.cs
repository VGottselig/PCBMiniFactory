using System.Collections.Generic;
using System.Linq;

namespace GCodeGenerator
{
  public class GCodeGeneratorDrill : AGCodeGenerator
  {
    private double _zeroOffsetX;
    private double _zeroOffsetY;
    private double _zeroOffsetZ;
    private double _materialHeight;
    private double _XY_movesHeight;
    private double _drillDepth = 1.0;
    private int SpeedZDrill;

    private double ZforXYMoves => this._zeroOffsetZ + this._materialHeight + this._XY_movesHeight;

    private double ZforDrill => this._zeroOffsetZ - this._drillDepth;

    public GCodeGeneratorDrill(
      double zeroOffsetZ,
      double materialHeight,
      double XY_movesHeight,
      int ZSpeed)
      : base(900)
    {
      this._drillDepth = 1.0;
      this._zeroOffsetZ = zeroOffsetZ;
      this._materialHeight = materialHeight;
      this._XY_movesHeight = XY_movesHeight;
      this.SpeedZDrill = ZSpeed;
    }

    public GCodeGeneratorDrill(
      double zeroOffsetX,
      double zeroOffsetY,
      double zeroOffsetZ,
      double materialHeight,
      double XY_movesHeight)
      : base(900)
    {
      this._drillDepth = 1.0;
      this._zeroOffsetX = zeroOffsetX;
      this._zeroOffsetY = zeroOffsetY;
      this._zeroOffsetZ = zeroOffsetZ;
      this._XY_movesHeight = XY_movesHeight;
      this._materialHeight = materialHeight;
      this.SpeedZDrill = 50;
      this.HomeXY();
      this.SetZ(this.ZforXYMoves + 3.0);
    }

    public void DrillPoints(List<DrillPoint> points)
    {
      DrillPoint drillPoint = points.First<DrillPoint>();
      foreach (DrillPoint point in points)
        this.DrillAt(point.X - drillPoint.X, point.Y - drillPoint.Y);
      this.SetSpeed(this.Speed);
      this.MoveTo(0.0, 0.0);
    }

    public void DrillAt(double x, double y)
    {
      if (this._zPos < this.ZforXYMoves)
        this.SetZ(this.ZforXYMoves);
      this.MoveTo(x + this._zeroOffsetX, y + this._zeroOffsetY);
      this.SetSpeed(this.SpeedZDrill);
      this.SetZ(this.ZforDrill);
      this.SetSpeed(this.Speed);
      this.SetZ(this.ZforXYMoves);
    }

    private void ZToMoveHeight()
    {
    }
  }
}
