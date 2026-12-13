using PCBMiniFactory.Core;
using System;
using System.Collections.Generic;

namespace PCBMiniFactory.Machine
{
    /// <summary>
    /// Mehrere Jobs nacheinander in einem Programm. Anfangsbefehle und Referenzfahrt nur vor dem ersten,
    /// Endbefehle (Motoren aus, Programmende) nur nach dem letzten Job. Jeder Job läuft mit seinem eigenen Profil,
    /// z. B. mit seiner Laserleistung.
    /// </summary>
    public static class JobSequence
    {
        public static GCodeFile Build(IReadOnlyList<(MachineProfile Profile, Action<IMachine> Job)> jobs, string origin = "center")
        {
            if (jobs == null || jobs.Count == 0) throw new ArgumentException("Es muss mindestens einen Job geben.", nameof(jobs));
            return GCodeFile.Build(jobs[0].Profile, machine => Run(machine, jobs), origin);
        }

        /// <summary>Führt die Jobs auf einer Maschine aus; ein <see cref="GCodeMachine"/> wechselt dabei das Profil.</summary>
        public static void Run(IMachine machine, IReadOnlyList<(MachineProfile Profile, Action<IMachine> Job)> jobs)
        {
            for (int i = 0; i < jobs.Count; i++)
            {
                (machine as GCodeMachine)?.ChangeProfile(jobs[i].Profile);
                jobs[i].Job(new Part(machine, first: i == 0, last: i == jobs.Count - 1));
            }
        }

        /// <summary>Die Maschine aus Sicht eines Jobs in der Folge.</summary>
        private sealed class Part : IMachine, IMotion
        {
            private readonly IMachine _inner;
            private readonly bool _first;
            private readonly bool _last;

            public Part(IMachine inner, bool first, bool last)
            {
                _inner = inner;
                _first = first;
                _last = last;
            }

            public MachineProfile Profile => _inner.Profile;
            public IMotion Motion => this;
            public ILaser Laser => _inner.Laser;
            public ISpindle Spindle => _inner.Spindle;
            public Tool ActiveTool => _inner.ActiveTool;
            public void SelectTool(Tool tool) => _inner.SelectTool(tool);

            public Point2D Position => _inner.Motion.Position;
            public double Z => _inner.Motion.Z;

            public void Initialize()
            {
                if (_first) _inner.Motion.Initialize();
            }

            public void HomeXY()
            {
                if (_first) _inner.Motion.HomeXY();
            }

            public void DisableMotors()
            {
                if (_last) _inner.Motion.DisableMotors();
            }

            public void SetFeed(int mmPerMinute) => _inner.Motion.SetFeed(mmPerMinute);
            public void MoveTo(Point2D target) => _inner.Motion.MoveTo(target);
            public void RapidTo(Point2D target) => _inner.Motion.RapidTo(target);
            public void MoveZ(double z) => _inner.Motion.MoveZ(z);
            public void HomeZ() => _inner.Motion.HomeZ();
            public void Dwell(int milliseconds) => _inner.Motion.Dwell(milliseconds);
            public void WaitForMoves() => _inner.Motion.WaitForMoves();
        }
    }
}
