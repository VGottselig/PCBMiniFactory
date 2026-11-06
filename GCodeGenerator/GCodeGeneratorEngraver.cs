namespace GCodeGenerator
{
  public class GCodeGeneratorEngraver : AGCodeGenerator
  {
    private string LaserONCommand = "M106";
    private string LaserOFFCommand = "M107";

    public GCodeGeneratorEngraver(int speed)
      : base(speed)
    {
      this.LaserON();
      for (int index = 0; index < 50; ++index)
      {
        this.MoveTo(20.0, 0.0);
        this.MoveTo(0.0, 0.0);
      }
      this.LaserOff();
    }

    private void LaserOff() => this.Add(this.LaserOFFCommand + " S0 ;Laser OFF");

    private void LaserON() => this.Add(this.LaserONCommand + " S255 ;Laser ON");
  }
}
