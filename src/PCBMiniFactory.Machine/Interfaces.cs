using PCBMiniFactory.Core;

namespace PCBMiniFactory.Machine
{
    public enum Tool
    {
        None,
        Laser,
        Spindle,
    }

    /// <summary>Movement of the axes. Coordinates are work coordinates in mm, without tool offset.</summary>
    public interface IMotion
    {
        /// <summary>Last position moved to, rounded as sent to the machine.</summary>
        Point2D Position { get; }

        double Z { get; }

        void Initialize();

        void SetFeed(int mmPerMinute);

        /// <summary>Working move with the current feed rate.</summary>
        void MoveTo(Point2D target);

        /// <summary>Travel move without machining, as a rapid move depending on the machine.</summary>
        void RapidTo(Point2D target);

        void MoveZ(double z);

        void HomeXY();

        void HomeZ();

        void Dwell(int milliseconds);

        void WaitForMoves();

        void DisableMotors();
    }

    public interface ILaser
    {
        /// <summary>At the start of a laser job: choose the power mode. Constant: always the set power; otherwise it follows the speed.</summary>
        void Begin(bool constantPower);

        /// <summary>At the end of a laser job.</summary>
        void End();

        void On();

        void Off();
    }

    public interface ISpindle
    {
        void Start();

        void Stop();
    }

    public interface IMachine
    {
        MachineProfile Profile { get; }

        IMotion Motion { get; }

        ILaser Laser { get; }

        ISpindle Spindle { get; }

        Tool ActiveTool { get; }

        /// <summary>Selects the tool whose offset applies to all moves from now on.</summary>
        void SelectTool(Tool tool);
    }

    /// <summary>Destination for generated G-code, such as a buffer, a file or later the serial port.</summary>
    public interface IGCodeSink
    {
        void Write(string line);
    }
}
