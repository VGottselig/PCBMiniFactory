using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace PCBMiniFactory.Machine
{
    /// <summary>Error in the connection to OctoPrint, with a message for the user.</summary>
    public sealed class OctoPrintException : MachineConnectionException
    {
        public OctoPrintException(string message, Exception inner = null) : base(message, inner) { }

        public HttpStatusCode? StatusCode { get; init; }
    }

    /// <summary>
    /// Uploads G-code via the REST API of OctoPrint and starts it on request
    /// (POST /api/files/local, header X-Api-Key).
    /// </summary>
    public sealed class OctoPrintClient : IDisposable
    {
        private readonly HttpClient _http;

        /// <param name="baseUrl">e.g. http://octopi.local or http://192.168.1.50:5000</param>
        /// <param name="apiKey">
        /// In OctoPrint: Settings → Application Keys or API. Empty: without a key, e.g. for sm2uploader,
        /// which reads the key as a switch for its 3D post-processing.
        /// </param>
        /// <param name="handler">For tests only.</param>
        public OctoPrintClient(string baseUrl, string apiKey, HttpMessageHandler handler = null)
        {
            BaseUri = NormalizeUrl(baseUrl);
            _http = handler == null ? new HttpClient() : new HttpClient(handler);
            _http.BaseAddress = BaseUri;
            _http.Timeout = TimeSpan.FromMinutes(5);
            if (!string.IsNullOrWhiteSpace(apiKey)) _http.DefaultRequestHeaders.Add("X-Api-Key", apiKey.Trim());
        }

        public Uri BaseUri { get; }

        /// <summary>"octopi.local" becomes "http://octopi.local/"; a trailing slash is added.</summary>
        public static Uri NormalizeUrl(string url)
        {
            if (string.IsNullOrWhiteSpace(url)) throw new OctoPrintException("No OctoPrint address is entered in the machine profile.");
            string text = url.Trim();
            if (!text.Contains("://")) text = "http://" + text;
            if (!text.EndsWith("/")) text += "/";
            if (!Uri.TryCreate(text, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
                throw new OctoPrintException("The OctoPrint address “" + url + "” is invalid.");
            return uri;
        }

        /// <summary>
        /// By default OctoPrint only accepts .gcode, .gco and .g. Other extensions (Snapmaker: .nc, .cnc) become
        /// .gcode, the content stays the same.
        /// </summary>
        public static string UploadName(string fileName)
        {
            string ext = Path.GetExtension(fileName).ToLowerInvariant();
            return ext == ".gcode" || ext == ".gco" || ext == ".g" ? fileName : Path.GetFileNameWithoutExtension(fileName) + ".gcode";
        }

        /// <summary>Checks address and key; returns e.g. "OctoPrint 1.10.2".</summary>
        public async Task<string> GetVersionAsync(CancellationToken cancel = default)
        {
            using var response = await Send(() => _http.GetAsync("api/version", cancel));
            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancel));
            return doc.RootElement.TryGetProperty("text", out var text) ? text.GetString() : "OctoPrint";
        }

        /// <summary>
        /// Whether a printer is connected and ready (not printing). Without a connection: false. null: unknown, because the
        /// server only imitates uploading (e.g. sm2uploader for the Snapmaker) and provides no status.
        /// </summary>
        public async Task<(bool? Ready, string State)> GetPrinterStateAsync(CancellationToken cancel = default)
        {
            HttpResponseMessage answer;
            try
            {
                answer = await Send(() => _http.GetAsync("api/printer?exclude=temperature,sd", cancel));
            }
            catch (OctoPrintException ex) when (ex.StatusCode == HttpStatusCode.Conflict)
            {
                return (false, "No printer connected to OctoPrint");
            }
            catch (OctoPrintException ex) when (ex.StatusCode == HttpStatusCode.NotFound)
            {
                return (null, "");
            }
            using var response = answer;
            try
            {
                using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancel));
                if (doc.RootElement.ValueKind != JsonValueKind.Object || !doc.RootElement.TryGetProperty("state", out var state)) return (null, "");
                string text = state.TryGetProperty("text", out var t) ? t.GetString() ?? "" : "";
                bool ready = state.TryGetProperty("flags", out var flags) && flags.TryGetProperty("ready", out var r) && r.ValueKind == JsonValueKind.True;
                return (ready, text);
            }
            catch (JsonException)
            {
                return (null, "");
            }
        }

        /// <summary>Result of an upload.</summary>
        /// <param name="Name">The name under which the server stored the file.</param>
        /// <param name="NotOnPrinter">
        /// sm2uploader only: it has the file, but the file did not reach the printer (printer busy, offline,
        /// still printing, wrong module). Start it from its web interface then.
        /// </param>
        public sealed record UploadResult(string Name, bool NotOnPrinter);

        /// <summary>Uploads the file to the local storage of OctoPrint, selects it on request and starts it.</summary>
        public async Task<UploadResult> UploadAsync(string fileName, string content, bool select, bool print, CancellationToken cancel = default)
        {
            string name = UploadName(fileName);
            using var form = new MultipartFormDataContent();
            var file = new ByteArrayContent(new UTF8Encoding(false).GetBytes(content));
            file.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
            // Names in quotation marks, as browsers and curl send them; .NET would omit them otherwise.
            file.Headers.ContentDisposition = new ContentDispositionHeaderValue("form-data") { Name = Quote("file"), FileName = Quote(name) };
            form.Add(file);
            form.Add(Field("select", select || print ? "true" : "false"));
            form.Add(Field("print", print ? "true" : "false"));
            // Only sm2uploader evaluates "mode": upload puts the file on the printer without starting; without the field
            // it would stay on the server. Real OctoPrint ignores the field.
            form.Add(Field("mode", print ? "print" : "upload"));

            using var response = await Send(() => _http.PostAsync("api/files/local", form, cancel));
            try
            {
                using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancel));
                var root = doc.RootElement;
                if (root.ValueKind != JsonValueKind.Object) return new UploadResult(name, false);
                bool notOnPrinter = root.TryGetProperty("stored", out var s) && s.ValueKind == JsonValueKind.True;
                if (root.TryGetProperty("files", out var files) && files.TryGetProperty("local", out var local)
                    && local.TryGetProperty("name", out var stored) && stored.ValueKind == JsonValueKind.String)
                    name = stored.GetString();
                return new UploadResult(name, notOnPrinter);
            }
            catch (JsonException)
            {
                return new UploadResult(name, false);
            }
        }

        /// <summary>Controls the selected job: start, cancel, or pause with action pause/resume.</summary>
        public async Task SendJobCommandAsync(string command, string action = null, CancellationToken cancel = default)
        {
            string json = action == null ? JsonSerializer.Serialize(new { command }) : JsonSerializer.Serialize(new { command, action });
            (await Send(() => _http.PostAsync("api/job", new StringContent(json, Encoding.UTF8, "application/json"), cancel))).Dispose();
        }

        private static string Quote(string value) => "\"" + value.Replace("\"", "") + "\"";

        private static StringContent Field(string name, string value)
        {
            var content = new StringContent(value);
            content.Headers.ContentType = null;
            content.Headers.ContentDisposition = new ContentDispositionHeaderValue("form-data") { Name = Quote(name) };
            return content;
        }

        private async Task<HttpResponseMessage> Send(Func<Task<HttpResponseMessage>> request)
        {
            HttpResponseMessage response;
            try
            {
                response = await request().ConfigureAwait(false);
            }
            catch (HttpRequestException ex)
            {
                throw new OctoPrintException("OctoPrint at " + BaseUri + " is not reachable: " + ex.Message, ex) { Problem = ConnectionProblem.Unreachable };
            }
            catch (TaskCanceledException ex)
            {
                throw new OctoPrintException("OctoPrint at " + BaseUri + " does not answer.", ex) { Problem = ConnectionProblem.Unreachable };
            }
            await Check(response);
            return response;
        }

        private static async Task Check(HttpResponseMessage response)
        {
            if (response.IsSuccessStatusCode) return;
            string body = "";
            try { body = (await response.Content.ReadAsStringAsync()).Trim(); } catch (IOException) { }
            string detail = ErrorText(body);
            string message = response.StatusCode switch
            {
                HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => "OctoPrint rejects the API key. Please check it in the machine profile.",
                HttpStatusCode.Conflict => "OctoPrint cannot do that right now: the printer is not connected or is busy.",
                HttpStatusCode.UnsupportedMediaType => "OctoPrint does not accept this file type.",
                HttpStatusCode.NotFound => "There is no OctoPrint running at this address (404).",
                _ => "OctoPrint reports error " + (int)response.StatusCode + ".",
            };
            response.Dispose();
            throw new OctoPrintException(detail.Length > 0 ? message + " (" + detail + ")" : message)
            {
                StatusCode = response.StatusCode,
                Problem = response.StatusCode switch
                {
                    HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => ConnectionProblem.AccessDenied,
                    HttpStatusCode.Conflict => ConnectionProblem.NotReady,
                    _ => ConnectionProblem.Failed,
                },
            };
        }

        private static string ErrorText(string body)
        {
            if (body.Length == 0) return "";
            try
            {
                using var doc = JsonDocument.Parse(body);
                if (doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("error", out var error))
                    return error.GetString() ?? "";
            }
            catch (JsonException) { }
            return body.Length > 200 ? body.Substring(0, 200) + " …" : body;
        }

        public void Dispose() => _http.Dispose();
    }
}
