using PCBMiniFactory.Core;

namespace PCBMiniFactory.Machine
{
    public enum Tool
    {
        None,
        Laser,
        Spindle,
    }

    /// <summary>Bewegung der Achsen. Koordinaten sind Werkstückkoordinaten in mm, ohne Werkzeugversatz.</summary>
    public interface IMotion
    {
        /// <summary>Zuletzt angefahrene Position, gerundet wie an die Maschine gesendet.</summary>
        Point2D Position { get; }

        double Z { get; }

        void Initialize();

        void SetFeed(int mmPerMinute);

        /// <summary>Arbeitsbewegung mit dem eingestellten Vorschub.</summary>
        void MoveTo(Point2D target);

        /// <summary>Leerfahrt ohne Bearbeitung, je nach Maschine als Eilgang.</summary>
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
        /// <summary>Zu Beginn eines Laserjobs: Leistungsart wählen. Konstant: immer die eingestellte Leistung; sonst folgt sie der Geschwindigkeit.</summary>
        void Begin(bool constantPower);

        /// <summary>Am Ende eines Laserjobs.</summary>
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

        /// <summary>Wählt das Werkzeug, dessen Versatz ab jetzt auf alle Bewegungen angewendet wird.</summary>
        void SelectTool(Tool tool);
    }

    /// <summary>Ziel für erzeugten G-Code, etwa ein Puffer, eine Datei oder später die serielle Schnittstelle.</summary>
    public interface IGCodeSink
    {
        void Write(string line);
    }
}
