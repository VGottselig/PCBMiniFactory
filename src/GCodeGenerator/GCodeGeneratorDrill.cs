namespace GCodeGenerator
{
    public class GCodeGeneratorDrill : AGCodeGenerator
    {
        private const int TravelSpeed = 900;
        private const int PlungeSpeed = 50;
        private const double DrillDepth = 1.0;

        private readonly double _zeroOffsetX;
        private readonly double _zeroOffsetY;
        private readonly double _zeroOffsetZ;
        private readonly double _materialHeight;
        private readonly double _travelHeight;

        private double ZForTravel => _zeroOffsetZ + _materialHeight + _travelHeight;

        private double ZForDrill => _zeroOffsetZ - DrillDepth;

        public GCodeGeneratorDrill(
            double zeroOffsetX,
            double zeroOffsetY,
            double zeroOffsetZ,
            double materialHeight,
            double travelHeight)
            : base(TravelSpeed)
        {
            _zeroOffsetX = zeroOffsetX;
            _zeroOffsetY = zeroOffsetY;
            _zeroOffsetZ = zeroOffsetZ;
            _materialHeight = materialHeight;
            _travelHeight = travelHeight;
            HomeXY();
            SetZ(ZForTravel + 3.0);
        }

        public void DrillAt(double x, double y)
        {
            if (ZPos < ZForTravel)
                SetZ(ZForTravel);
            MoveTo(x + _zeroOffsetX, y + _zeroOffsetY);
            SetSpeed(PlungeSpeed);
            SetZ(ZForDrill);
            SetSpeed(Speed);
            SetZ(ZForTravel);
        }
    }
}
