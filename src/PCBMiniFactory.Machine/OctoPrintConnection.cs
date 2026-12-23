using System;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace PCBMiniFactory.Machine
{
    /// <summary>OctoPrint oder ein Server mit derselben Upload-Schnittstelle (sm2uploader). Meldet keine Position.</summary>
    public sealed class OctoPrintConnection : IMachineConnection, IJobControl
    {
        private readonly OctoPrintClient _client;

        /// <param name="handler">Nur für Tests.</param>
        public OctoPrintConnection(string baseUrl, string apiKey, HttpMessageHandler handler = null)
        {
            _client = new OctoPrintClient(baseUrl, apiKey, handler);
        }

        public bool IsConnected { get; private set; }

        public async Task<MachineInfo> ConnectAsync(CancellationToken cancel = default)
        {
            string version = await _client.GetVersionAsync(cancel);
            IsConnected = true;
            return new MachineInfo(version, _client.BaseUri);
        }

        public Task DisconnectAsync(CancellationToken cancel = default)
        {
            // OctoPrint kennt keine Sitzung.
            IsConnected = false;
            return Task.CompletedTask;
        }

        public async Task<MachineStatus> GetStatusAsync(CancellationToken cancel = default)
        {
            var (ready, text) = await _client.GetPrinterStateAsync(cancel);
            var state = ready switch
            {
                null => MachineState.Unknown,
                true => MachineState.Idle,
                _ when text.StartsWith("Printing", StringComparison.OrdinalIgnoreCase) => MachineState.Running,
                _ when text.StartsWith("Paus", StringComparison.OrdinalIgnoreCase) => MachineState.Paused,
                _ => MachineState.NotReady,
            };
            return new MachineStatus(state, text);
        }

        public async Task<JobUpload> UploadAsync(JobFile file, UploadMode mode, CancellationToken cancel = default)
        {
            var result = await _client.UploadAsync(file.Name, file.Content, mode != UploadMode.Store, mode == UploadMode.Start, cancel);
            return new JobUpload(result.Name, result.NotOnPrinter);
        }

        public Task StartAsync(CancellationToken cancel = default) => _client.SendJobCommandAsync("start", null, cancel);

        public Task PauseAsync(CancellationToken cancel = default) => _client.SendJobCommandAsync("pause", "pause", cancel);

        public Task ResumeAsync(CancellationToken cancel = default) => _client.SendJobCommandAsync("pause", "resume", cancel);

        public Task StopAsync(CancellationToken cancel = default) => _client.SendJobCommandAsync("cancel", null, cancel);

        public ValueTask DisposeAsync()
        {
            IsConnected = false;
            _client.Dispose();
            return ValueTask.CompletedTask;
        }
    }
}
