using System;
using System.Threading;
using System.Threading.Tasks;

namespace PCBMiniFactory.Machine
{
    public enum MonitorPhase
    {
        Disconnected,
        Connecting,
        Connected,

        /// <summary>Belegt oder nicht erreichbar; es wird weiter versucht.</summary>
        Waiting,

        /// <summary>Aufgegeben, z. B. falscher Token.</summary>
        Failed,
    }

    /// <param name="Status">Nur in <see cref="MonitorPhase.Connected"/>.</param>
    public sealed record MonitorState(MonitorPhase Phase, MachineInfo Info = null, MachineStatus Status = null, string Message = "");

    /// <summary>
    /// Hält eine Verbindung offen und fragt den Status regelmäßig ab. Läuft ganz im Hintergrund;
    /// <see cref="Changed"/> kommt deshalb nicht auf dem Oberflächen-Thread.
    /// </summary>
    public sealed class MachineMonitor
    {
        private readonly TimeSpan _poll;
        private readonly TimeSpan _retry;
        private readonly object _lock = new object();
        private CancellationTokenSource _cancel;
        private Task _loop = Task.CompletedTask;
        private volatile MonitorState _state = new MonitorState(MonitorPhase.Disconnected);
        private volatile IMachineConnection _connection;

        /// <param name="poll">Abstand der Abfragen, sonst 1 s.</param>
        /// <param name="retry">Abstand der Versuche, wenn das Gerät belegt oder nicht erreichbar ist, sonst 5 s.</param>
        public MachineMonitor(TimeSpan? poll = null, TimeSpan? retry = null)
        {
            _poll = poll ?? TimeSpan.FromSeconds(1);
            _retry = retry ?? TimeSpan.FromSeconds(5);
        }

        public event Action<MonitorState> Changed;

        public MonitorState State => _state;

        /// <summary>Ob verbunden ist oder gerade versucht wird zu verbinden.</summary>
        public bool IsActive => _state.Phase is MonitorPhase.Connecting or MonitorPhase.Connected or MonitorPhase.Waiting;

        /// <summary>Die offene Verbindung, z. B. zum Hochladen; null, solange keine steht.</summary>
        public IMachineConnection Connection => _state.Phase == MonitorPhase.Connected ? _connection : null;

        /// <summary>Verbindet und bleibt verbunden bis <see cref="StopAsync"/>. Läuft schon eine Verbindung, passiert nichts.</summary>
        public void Start(IMachineConnection connection)
        {
            lock (_lock)
            {
                if (!_loop.IsCompleted) return;
                _cancel = new CancellationTokenSource();
                _connection = connection;
                Set(new MonitorState(MonitorPhase.Connecting));
                var token = _cancel.Token;
                _loop = Task.Run(() => Run(connection, token));
            }
        }

        /// <summary>Trennt und gibt das Gerät frei.</summary>
        public Task StopAsync()
        {
            lock (_lock)
            {
                _cancel?.Cancel();
                return _loop;
            }
        }

        private async Task Run(IMachineConnection connection, CancellationToken cancel)
        {
            var end = new MonitorState(MonitorPhase.Disconnected);
            try
            {
                MachineInfo info = null;
                while (true)
                {
                    var wait = _poll;
                    try
                    {
                        if (info == null || !connection.IsConnected) info = await connection.ConnectAsync(cancel);
                        Set(new MonitorState(MonitorPhase.Connected, info, await connection.GetStatusAsync(cancel)));
                    }
                    catch (MachineConnectionException ex) when (ex.Problem is ConnectionProblem.Busy or ConnectionProblem.Unreachable
                        || (info != null && ex.Problem != ConnectionProblem.AccessDenied))
                    {
                        Set(new MonitorState(MonitorPhase.Waiting, info, null, ex.Message));
                        wait = _retry;
                    }
                    await Task.Delay(wait, cancel);
                }
            }
            catch (OperationCanceledException) when (cancel.IsCancellationRequested)
            {
            }
            catch (Exception ex)
            {
                end = new MonitorState(MonitorPhase.Failed, null, null, ex.Message);
            }
            await connection.DisposeAsync();
            _connection = null;
            Set(end);
        }

        private void Set(MonitorState state)
        {
            _state = state;
            Changed?.Invoke(state);
        }
    }
}
