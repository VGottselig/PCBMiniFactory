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

        /// <summary>Busy or unreachable; it keeps trying.</summary>
        Waiting,

        /// <summary>The device asks on its own screen for permission; see <see cref="IAccessRequest"/>.</summary>
        Confirming,

        /// <summary>Given up, e.g. wrong token.</summary>
        Failed,
    }

    /// <param name="Status">Only in <see cref="MonitorPhase.Connected"/>.</param>
    public sealed record MonitorState(MonitorPhase Phase, MachineInfo Info = null, MachineStatus Status = null, string Message = "")
    {
        /// <summary>Why it is waiting; only in <see cref="MonitorPhase.Waiting"/>.</summary>
        public ConnectionProblem? Problem { get; init; }
    }

    /// <summary>
    /// Keeps a connection open and queries the status regularly. Runs entirely in the background;
    /// <see cref="Changed"/> is therefore not raised on the UI thread.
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

        /// <param name="poll">Interval of the queries, otherwise 1 s.</param>
        /// <param name="retry">Interval of the attempts while the device is busy or unreachable, otherwise 5 s.</param>
        public MachineMonitor(TimeSpan? poll = null, TimeSpan? retry = null)
        {
            _poll = poll ?? TimeSpan.FromSeconds(1);
            _retry = retry ?? TimeSpan.FromSeconds(5);
        }

        public event Action<MonitorState> Changed;

        public MonitorState State => _state;

        /// <summary>Whether it is connected or currently trying to connect.</summary>
        public bool IsActive => _state.Phase is MonitorPhase.Connecting or MonitorPhase.Connected or MonitorPhase.Waiting or MonitorPhase.Confirming;

        /// <summary>The open connection, e.g. for uploading; null while there is none.</summary>
        public IMachineConnection Connection => _state.Phase == MonitorPhase.Connected ? _connection : null;

        /// <summary>Connects and stays connected until <see cref="StopAsync"/>. Does nothing if a connection is already running.</summary>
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

        /// <summary>Disconnects and releases the device.</summary>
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
            if (connection is IAccessRequest access)
                access.AwaitingConfirmation += waiting => Set(new MonitorState(waiting ? MonitorPhase.Confirming : MonitorPhase.Connecting));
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
                        Set(new MonitorState(MonitorPhase.Waiting, info, null, ex.Message) { Problem = ex.Problem });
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
