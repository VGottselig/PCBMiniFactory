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
    /// <summary>Fehler bei der Verbindung zu OctoPrint, mit einer Meldung für den Anwender.</summary>
    public sealed class OctoPrintException : MachineConnectionException
    {
        public OctoPrintException(string message, Exception inner = null) : base(message, inner) { }

        public HttpStatusCode? StatusCode { get; init; }
    }

    /// <summary>
    /// Lädt G-Code über die REST-API von OctoPrint hoch und startet ihn auf Wunsch
    /// (POST /api/files/local, Kopfzeile X-Api-Key).
    /// </summary>
    public sealed class OctoPrintClient : IDisposable
    {
        private readonly HttpClient _http;

        /// <param name="baseUrl">z. B. http://octopi.local oder http://192.168.1.50:5000</param>
        /// <param name="apiKey">
        /// Unter OctoPrint: Einstellungen → Anwendungsschlüssel oder API. Leer: ohne Schlüssel, z. B. für sm2uploader,
        /// der den Schlüssel als Schalter für seine 3D-Nachbearbeitung liest.
        /// </param>
        /// <param name="handler">Nur für Tests.</param>
        public OctoPrintClient(string baseUrl, string apiKey, HttpMessageHandler handler = null)
        {
            BaseUri = NormalizeUrl(baseUrl);
            _http = handler == null ? new HttpClient() : new HttpClient(handler);
            _http.BaseAddress = BaseUri;
            _http.Timeout = TimeSpan.FromMinutes(5);
            if (!string.IsNullOrWhiteSpace(apiKey)) _http.DefaultRequestHeaders.Add("X-Api-Key", apiKey.Trim());
        }

        public Uri BaseUri { get; }

        /// <summary>„octopi.local“ wird zu „http://octopi.local/“; ein abschließender Schrägstrich wird ergänzt.</summary>
        public static Uri NormalizeUrl(string url)
        {
            if (string.IsNullOrWhiteSpace(url)) throw new OctoPrintException("Im Maschinenprofil ist keine OctoPrint-Adresse eingetragen.");
            string text = url.Trim();
            if (!text.Contains("://")) text = "http://" + text;
            if (!text.EndsWith("/")) text += "/";
            if (!Uri.TryCreate(text, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
                throw new OctoPrintException("Die OctoPrint-Adresse „" + url + "“ ist ungültig.");
            return uri;
        }

        /// <summary>
        /// OctoPrint nimmt standardmäßig nur .gcode, .gco und .g an. Andere Endungen (Snapmaker: .nc, .cnc) werden
        /// zu .gcode, der Inhalt bleibt gleich.
        /// </summary>
        public static string UploadName(string fileName)
        {
            string ext = Path.GetExtension(fileName).ToLowerInvariant();
            return ext == ".gcode" || ext == ".gco" || ext == ".g" ? fileName : Path.GetFileNameWithoutExtension(fileName) + ".gcode";
        }

        /// <summary>Prüft Adresse und Schlüssel; liefert z. B. „OctoPrint 1.10.2“.</summary>
        public async Task<string> GetVersionAsync(CancellationToken cancel = default)
        {
            using var response = await Send(() => _http.GetAsync("api/version", cancel));
            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancel));
            return doc.RootElement.TryGetProperty("text", out var text) ? text.GetString() : "OctoPrint";
        }

        /// <summary>
        /// Ob ein Drucker verbunden und bereit ist (nicht druckend). Ohne Verbindung: false. null: unbekannt, weil der
        /// Server nur das Hochladen nachbildet (z. B. sm2uploader für den Snapmaker) und keinen Status liefert.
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
                return (false, "Kein Drucker mit OctoPrint verbunden");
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

        /// <summary>Ergebnis eines Uploads.</summary>
        /// <param name="Name">Der Name, unter dem der Server die Datei abgelegt hat.</param>
        /// <param name="NotOnPrinter">
        /// Nur sm2uploader: Die Datei liegt bei ihm, ist aber nicht auf dem Drucker angekommen (Drucker belegt, offline,
        /// druckt noch, falsches Modul). Starten dann über dessen Weboberfläche.
        /// </param>
        public sealed record UploadResult(string Name, bool NotOnPrinter);

        /// <summary>Lädt die Datei in den lokalen Speicher von OctoPrint, wählt sie auf Wunsch aus und startet sie.</summary>
        public async Task<UploadResult> UploadAsync(string fileName, string content, bool select, bool print, CancellationToken cancel = default)
        {
            string name = UploadName(fileName);
            using var form = new MultipartFormDataContent();
            var file = new ByteArrayContent(new UTF8Encoding(false).GetBytes(content));
            file.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
            // Namen in Anführungszeichen, wie Browser und curl sie senden; .NET ließe sie sonst weg.
            file.Headers.ContentDisposition = new ContentDispositionHeaderValue("form-data") { Name = Quote("file"), FileName = Quote(name) };
            form.Add(file);
            form.Add(Field("select", select || print ? "true" : "false"));
            form.Add(Field("print", print ? "true" : "false"));
            // Nur sm2uploader wertet „mode“ aus: upload legt die Datei auf den Drucker, ohne zu starten; ohne das Feld
            // bliebe sie nur bei ihm. Echtes OctoPrint ignoriert das Feld.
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

        /// <summary>Steuert den ausgewählten Auftrag: start, cancel oder pause mit action pause/resume.</summary>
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
                throw new OctoPrintException("OctoPrint unter " + BaseUri + " ist nicht erreichbar: " + ex.Message, ex) { Problem = ConnectionProblem.Unreachable };
            }
            catch (TaskCanceledException ex)
            {
                throw new OctoPrintException("OctoPrint unter " + BaseUri + " antwortet nicht.", ex) { Problem = ConnectionProblem.Unreachable };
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
                HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => "OctoPrint lehnt den API-Schlüssel ab. Bitte im Maschinenprofil prüfen.",
                HttpStatusCode.Conflict => "OctoPrint kann das gerade nicht ausführen: Der Drucker ist nicht verbunden oder arbeitet gerade.",
                HttpStatusCode.UnsupportedMediaType => "OctoPrint nimmt diesen Dateityp nicht an.",
                HttpStatusCode.NotFound => "Unter dieser Adresse läuft kein OctoPrint (404).",
                _ => "OctoPrint meldet Fehler " + (int)response.StatusCode + ".",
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
