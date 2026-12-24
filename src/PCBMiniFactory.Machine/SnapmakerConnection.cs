using PCBMiniFactory.Core;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace PCBMiniFactory.Machine
{
    /// <summary>
    /// Direkte Verbindung zum Snapmaker 2.0 über die HTTP-Schnittstelle des Touchscreens (Port 8080), siehe
    /// docs/Snapmaker-A350T.md. Der Drucker erlaubt nur eine Sitzung: Solange sie besteht, sind Luban, sm2uploader und
    /// n8n ausgesperrt. Fokus, Messung und Kamera gibt es nur mit dem 10-W-Laser.
    /// </summary>
    public sealed class SnapmakerConnection : IMachineConnection, IJobControl, IFocusSource, ISpindleHead, IThicknessProbe, IBedCamera, IDetailCamera, IEnclosure
    {
        /// <summary>JPEG-Stufe: 0 ist am besten (14 s), 5 sieht gleich aus und braucht rund 4 s.</summary>
        private const int PhotoQuality = 5;

        // Feste Bildgröße der Kamera.
        private const int PhotoWidth = 1024, PhotoHeight = 1280;

        /// <summary>Größter Betrag der Fokus-Korrektur in mm; schützt vor Tippfehlern.</summary>
        public const double MaxCorrection = 10;

        /// <summary>
        /// Beim Messen steht der Kopf neben dem Messpunkt, weil er schräg misst (Luban, FileTransferView.tsx:
        /// 166/√3 − 30 + 19/2 und 10/2).
        /// </summary>
        public static readonly Point2D ProbeOffset = new Point2D(166 / Math.Sqrt(3) - 30 + 9.5, 5);

        /// <summary>Maschinen-Z in mm, auf dem der Kopf zum Messpunkt fährt, wenn er tiefer steht.</summary>
        private const double ProbeTravelHeight = 170;

        private const string Laser10W = "TOOLHEAD_LASER_2";

        /// <summary>Aufnahmeposition der Kamera (Luban, LASER_10W_TAKE_PHOTO_POSITION) und Arbeitsbereich.</summary>
        /// <param name="PhotoHeadroom">
        /// So viele mm darf die Kamera höher stehen. A350: Der Kopf stand am 23.12.2026 schon auf Z 334; andere sind nicht geprüft.
        /// </param>
        /// <param name="Camera">Lage der Kamera, für Nahaufnahmen; null, wenn sie nicht vermessen ist.</param>
        private sealed record Model(string Series, MachinePosition Photo, double SizeX, double SizeY, double PhotoHeadroom = 0, CameraGeometry Camera = null);

        /// <param name="OffsetX">Kamera gegenüber der Kopfposition, mm.</param>
        /// <param name="ZeroHeight">Maschinen-Z, bei dem die Kamera rechnerisch auf dem Bett läge.</param>
        /// <param name="DetailZ">Maschinen-Z für Nahaufnahmen auf dem Bett ohne Material.</param>
        private sealed record CameraGeometry(double OffsetX, double OffsetY, double ZeroHeight, double DetailZ);

        private static readonly Model[] Models =
        {
            new Model("A150", new MachinePosition(155, 82, 150), 160, 160),
            new Model("A250", new MachinePosition(186, 130, 230), 230, 250),
            new Model("A350", new MachinePosition(232, 178, 290), 320, 350, 40,
                // Aus fünf Fotos zwischen Z 90 und Z 290 bestimmt (23.12.2026), siehe docs/Snapmaker-A350T.md.
                new CameraGeometry(-60.0, -0.85, 13.2, 120)),
        };

        private readonly HttpClient _http;
        private readonly string _token;
        private readonly SemaphoreSlim _gate = new SemaphoreSlim(1, 1);
        private MachineInfo _info;
        private bool _disposed;

        /// <param name="address">z. B. http://snapmaker.local:8080; ohne Port wird 8080 ergänzt.</param>
        /// <param name="token">
        /// Fester, am Touchscreen schon bestätigter Token. Ohne Token würde der Drucker einen neuen anlegen und einen
        /// bestehenden verdrängen, deshalb ist er Pflicht.
        /// </param>
        /// <param name="handler">Nur für Tests.</param>
        public SnapmakerConnection(string address, string token, HttpMessageHandler handler = null)
        {
            Address = NormalizeAddress(address);
            if (string.IsNullOrWhiteSpace(token))
                throw new MachineConnectionException("Für den Snapmaker ist kein Token eingetragen.") { Problem = ConnectionProblem.AccessDenied };
            _token = token.Trim();
            _http = handler == null ? new HttpClient() : new HttpClient(handler);
            _http.BaseAddress = Address;
            _http.Timeout = TimeSpan.FromMinutes(5);
        }

        public Uri Address { get; }

        public bool IsConnected => _info != null;

        public static Uri NormalizeAddress(string address)
        {
            string text = (address ?? "").Trim();
            if (text.Length > 0 && !text.Contains("://")) text = "http://" + text;
            if (!Uri.TryCreate(text, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttp)
                throw new MachineConnectionException("Die Snapmaker-Adresse „" + address + "“ ist ungültig.");
            return new UriBuilder(Uri.UriSchemeHttp, uri.Host, uri.IsDefaultPort ? 8080 : uri.Port).Uri;
        }

        // ---- IMachineConnection

        public async Task<MachineInfo> ConnectAsync(CancellationToken cancel = default)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            await _gate.WaitAsync(cancel);
            try
            {
                return await OpenSession(cancel);
            }
            finally
            {
                _gate.Release();
            }
        }

        public async Task DisconnectAsync(CancellationToken cancel = default)
        {
            await _gate.WaitAsync(cancel);
            try
            {
                if (_info == null) return;
                _info = null;
                // 401: Der Drucker hat die Sitzung schon selbst verworfen, etwa nach Home. Dann ist er frei.
                using var response = await Exchange(() => Form("api/v1/disconnect"), cancel);
                if (!response.IsSuccessStatusCode && response.StatusCode != HttpStatusCode.Unauthorized) throw await Error(response);
            }
            finally
            {
                _gate.Release();
            }
        }

        public async Task<MachineStatus> GetStatusAsync(CancellationToken cancel = default) => ToStatus(await ReadStatus(cancel));

        private static MachineStatus ToStatus(JsonElement s)
        {
            string text = Text(s, "status") ?? "";
            var state = text.ToUpperInvariant() switch
            {
                "IDLE" => MachineState.Idle,
                "RUNNING" => MachineState.Running,
                "PAUSED" => MachineState.Paused,
                "" => MachineState.Unknown,
                _ => MachineState.NotReady,
            };
            MachinePosition? work = null, machine = null;
            if (Number(s, "x") is double x && Number(s, "y") is double y && Number(s, "z") is double z)
            {
                work = new MachinePosition(x, y, z);
                if (Number(s, "offsetX") is double ox && Number(s, "offsetY") is double oy && Number(s, "offsetZ") is double oz)
                    machine = new MachinePosition(x - ox, y - oy, z - oz);
            }
            return new MachineStatus(state, text)
            {
                Position = work,
                MachinePosition = machine,
                Homed = Flag(s, "homed"),
                CurrentLine = (int?)Number(s, "currentLine"),
                TotalLines = (int?)Number(s, "totalLines"),
                Remaining = Number(s, "remainingTime") is double sec ? TimeSpan.FromSeconds(sec) : null,
            };
        }

        // ---- IJobControl

        public async Task<JobUpload> UploadAsync(JobFile file, UploadMode mode, CancellationToken cancel = default)
        {
            string type = file.Tool switch
            {
                Tool.Laser => "Laser",
                Tool.Spindle => "CNC",
                _ => throw new ArgumentException("Der Snapmaker braucht das Werkzeug des Auftrags.", nameof(file)),
            };
            bool select = mode != UploadMode.Store;
            (await Request(() =>
            {
                var form = new MultipartFormDataContent();
                form.Add(Part("token", Encoding.UTF8.GetBytes(_token)));
                if (select) form.Add(Part("type", Encoding.UTF8.GetBytes(type)));
                var content = Part("file", new UTF8Encoding(false).GetBytes(file.Content), file.Name);
                content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
                form.Add(content);
                return new HttpRequestMessage(HttpMethod.Post, select ? "api/v1/prepare_print" : "api/v1/upload") { Content = form };
            }, cancel)).Dispose();
            if (mode == UploadMode.Start) await StartAsync(cancel);
            return new JobUpload(file.Name, false);
        }

        /// <summary>
        /// Startet ohne den Ablauf am Touchscreen. Beim Laser vorher <see cref="MoveToFocusAsync"/> aufrufen, sonst
        /// brennt er auf der Höhe, auf der der Kopf gerade steht.
        /// </summary>
        public Task StartAsync(CancellationToken cancel = default) => Command("start_print", cancel);

        // Pause und Stopp warten nicht auf eine laufende Anfrage, etwa ein Foto.
        public Task PauseAsync(CancellationToken cancel = default) => Command("pause_print", cancel, urgent: true);

        public Task ResumeAsync(CancellationToken cancel = default) => Command("resume_print", cancel);

        public Task StopAsync(CancellationToken cancel = default) => Command("stop_print", cancel, urgent: true);

        private async Task Command(string name, CancellationToken cancel, bool urgent = false) =>
            (await Request(() => Form("api/v1/" + name), cancel, urgent)).Dispose();

        // ---- IFocusSource

        public async Task<double> GetFocusAsync(CancellationToken cancel = default) => Focus(await ReadStatus(cancel));

        public async Task<double> MoveToFocusAsync(double materialThickness, double correction = 0, CancellationToken cancel = default)
        {
            if (!double.IsFinite(materialThickness) || materialThickness < 0)
                throw new ArgumentOutOfRangeException(nameof(materialThickness), "Die Materialstärke darf nicht negativ sein.");
            if (!(Math.Abs(correction) <= MaxCorrection))
                throw new ArgumentOutOfRangeException(nameof(correction), "Die Fokus-Korrektur darf höchstens " + MaxCorrection + " mm betragen.");
            var status = await ReadStatus(cancel);
            double z = Focus(status) + materialThickness + correction;
            RequireReady(status);
            await InMachineCoordinates(() => Execute("G0 Z" + Format(z) + " F1500", cancel), cancel);
            return z;
        }

        private static double Focus(JsonElement status)
        {
            RequireLaser(status);
            return Number(status, "laserFocalLength") is double focus && focus > 0
                ? focus
                : throw NotReady("Der Snapmaker meldet keinen Fokus. Bitte den Laser kalibrieren.");
        }

        // ---- ISpindleHead

        /// <summary>So lange passen Position und Nullpunkt im Status nach G53/G54 womöglich nicht zusammen (gemessen: bis 3 s).</summary>
        public TimeSpan SettleTime { get; init; } = TimeSpan.FromSeconds(4);

        public async Task<MachineStatus> ReadSpindleOriginAsync(CancellationToken cancel = default)
        {
            var status = await ReadStatus(cancel);
            // Luban kennt „TOOLHEAD_CNC_1“; die stärkere Spindel heißt vermutlich ähnlich.
            if (Text(status, "toolHead") is not string head || !head.StartsWith("TOOLHEAD_CNC", StringComparison.Ordinal))
                throw NotReady("Am Snapmaker ist kein CNC-Modul montiert.");
            RequireReady(status);
            // Nach Home gilt der gesetzte Nullpunkt nicht mehr, ohne dass das Gerät es zeigt. G53 und G54 laden ihn neu.
            await InMachineCoordinates(() => Task.CompletedTask, cancel);
            await Task.Delay(SettleTime, cancel);
            MachinePosition? last = null;
            for (int i = 0; i < 20; i++)
            {
                var now = ToStatus(await ReadStatus(cancel));
                if (now.Position is MachinePosition w && now.MachinePosition is MachinePosition m)
                {
                    var origin = new MachinePosition(m.X - w.X, m.Y - w.Y, m.Z - w.Z);
                    if (last is MachinePosition l && Math.Abs(l.X - origin.X) < 0.02 && Math.Abs(l.Y - origin.Y) < 0.02 && Math.Abs(l.Z - origin.Z) < 0.02)
                        return now;
                    last = origin;
                }
                await Task.Delay(SettleTime / 8, cancel);
            }
            throw NotReady("Der Snapmaker meldet seinen Nullpunkt nicht verlässlich.");
        }

        // ---- IThicknessProbe

        public Bounds2D? ProbeArea => _info is { } info && Models.FirstOrDefault(m => info.Name.Contains(m.Series, StringComparison.OrdinalIgnoreCase)) is Model model
            ? ProbeAreaOf(model)
            : null;

        /// <summary>Der Kopf steht beim Messen neben dem Punkt und muss selbst auf dem Bett bleiben.</summary>
        private static Bounds2D ProbeAreaOf(Model model) => new Bounds2D(0, 0, model.SizeX - ProbeOffset.X, model.SizeY - ProbeOffset.Y);

        public async Task<double> MeasureThicknessAsync(Point2D point, CancellationToken cancel = default)
        {
            var model = CurrentModel();
            double x = point.X + ProbeOffset.X, y = point.Y + ProbeOffset.Y;
            var area = ProbeAreaOf(model);
            if (!area.Contains(point))
                throw new ArgumentOutOfRangeException(nameof(point), "An dieser Stelle kann der Snapmaker nicht messen. Möglich sind X 0 bis "
                    + Math.Floor(area.MaxX) + " und Y 0 bis " + Math.Floor(area.MaxY) + " mm.");
            await RequireReadyLaser(cancel);
            if (ToStatus(await ReadStatus(cancel)).MachinePosition is not MachinePosition at)
                throw NotReady("Der Snapmaker meldet seine Position nicht.");
            double measured = double.NaN;
            // Wie beim Foto: Der Nullpunkt des Werkstücks darf den Messpunkt nicht verschieben.
            await InMachineCoordinates(async () =>
            {
                // Nach einem Auftrag steht der Kopf dicht über dem Material; erst hoch, dann zur Seite.
                double clear = Math.Min(ProbeTravelHeight, model.Photo.Z);
                if (at.Z < clear)
                {
                    await Execute("G0 Z" + Format(clear) + " F3000", cancel);
                    await Execute("M400", cancel);
                }
                using var response = await Request(() => new HttpRequestMessage(HttpMethod.Get, "api/request_Laser_Material_Thickness?token="
                    + Uri.EscapeDataString(_token) + "&x=" + Format(x) + "&y=" + Format(y) + "&feedRate=1500"), cancel);
                var result = await Json(response, cancel);
                if (Flag(result, "status") != true || Number(result, "thickness") is not double thickness || !double.IsFinite(thickness))
                    throw new MachineConnectionException("Der Snapmaker konnte die Materialstärke dort nicht messen.");
                measured = thickness;
            }, cancel);
            return measured;
        }

        // ---- IEnclosure

        public async Task<EnclosureStatus> GetEnclosureAsync(CancellationToken cancel = default)
        {
            using var response = await Request(() => Get("api/v1/enclosure"), cancel);
            if (response.StatusCode == HttpStatusCode.NoContent) return null;
            var json = await Json(response, cancel);
            return Flag(json, "isReady") == true ? new EnclosureStatus(Number(json, "led") > 0, Number(json, "fan") > 0) : null;
        }

        public Task SetLightAsync(bool on, CancellationToken cancel = default) => SetEnclosure("led", on, cancel);

        public Task SetFanAsync(bool on, CancellationToken cancel = default) => SetEnclosure("fan", on, cancel);

        /// <summary>Wie Luban: nur das Feld, das sich ändern soll, 0 oder 100 %.</summary>
        private async Task SetEnclosure(string field, bool on, CancellationToken cancel) =>
            (await Request(() => Form("api/v1/enclosure", (field, on ? "100" : "0")), cancel)).Dispose();

        // ---- IBedCamera

        public async Task<BedPhoto> TakePhotoAsync(double materialThickness = 0, CancellationToken cancel = default)
        {
            var model = CurrentModel();
            var at = model.Photo;
            RequirePhotoHeight(model, materialThickness);
            // Abstand zur Oberfläche wie bei der Kalibrierung, dann gilt deren Umrechnung dort unverändert.
            double height = at.Z + Math.Min(materialThickness, model.PhotoHeadroom);
            await RequireReadyLaser(cancel);
            var mapping = await ReadMapping(cancel);
            return new BedPhoto(await Capture(at.X, at.Y, height, null, cancel), mapping);
        }

        // ---- IDetailCamera

        public async Task<BedPhoto> TakeDetailPhotoAsync(Point2D point, double materialThickness = 0, CancellationToken cancel = default)
        {
            var model = CurrentModel();
            var camera = RequireCamera(model);
            if (!new Bounds2D(0, 0, model.SizeX, model.SizeY).Contains(point))
                throw new ArgumentOutOfRangeException(nameof(point), "Die Stelle liegt nicht auf dem Bett.");
            RequirePhotoHeight(model, materialThickness);
            var (x, y) = DetailHead(model, camera, point);
            double height = camera.DetailZ + materialThickness;
            await RequireReadyLaser(cancel);
            if (ToStatus(await ReadStatus(cancel)).MachinePosition is not MachinePosition at)
                throw NotReady("Der Snapmaker meldet seine Position nicht.");
            var mapping = DetailMapping(await ReadMapping(cancel), model, camera, x, y);
            var jpeg = await Capture(x, y, height, async () =>
            {
                // Erst hoch, dann zur Seite, zuletzt senkrecht hinunter: Der Kopf streift nichts, was neben der Stelle liegt.
                if (at.Z < height) await Execute("G0 Z" + Format(height) + " F3000", cancel);
                await Execute("G0 X" + Format(x) + " Y" + Format(y) + " F3000", cancel);
                await Execute("M400", cancel);
            }, cancel);
            return new BedPhoto(jpeg, mapping);
        }

        public async Task<DetailView> GetDetailViewAsync(CancellationToken cancel = default)
        {
            var model = CurrentModel();
            var camera = RequireCamera(model);
            var calibrated = await ReadMapping(cancel);
            return new DetailView(new Bounds2D(0, 0, model.SizeX, model.SizeY), PhotoWidth, PhotoHeight, calibrated, point =>
            {
                var (x, y) = DetailHead(model, camera, point);
                return DetailMapping(calibrated, model, camera, x, y);
            });
        }

        private CameraGeometry RequireCamera(Model model) =>
            model.Camera ?? throw NotReady("Für „" + _info.Name + "“ ist die Lage der Kamera nicht vermessen, Detailfotos gehen deshalb nicht.");

        /// <summary>Kopfposition, bei der die Kamera über der Stelle steht, so weit der Kopf auf dem Bett bleibt.</summary>
        private static (double X, double Y) DetailHead(Model model, CameraGeometry camera, Point2D point) =>
            (Math.Clamp(point.X - camera.OffsetX, 0, model.SizeX), Math.Clamp(point.Y - camera.OffsetY, 0, model.SizeY));

        private static BedMapping DetailMapping(BedMapping calibrated, Model model, CameraGeometry camera, double x, double y) => calibrated.From(
            new Point2D(model.Photo.X + camera.OffsetX, model.Photo.Y + camera.OffsetY), model.Photo.Z - camera.ZeroHeight,
            new Point2D(x + camera.OffsetX, y + camera.OffsetY), camera.DetailZ - camera.ZeroHeight);

        private static void RequirePhotoHeight(Model model, double materialThickness)
        {
            if (!(materialThickness >= 0 && materialThickness <= Math.Max(model.PhotoHeadroom, 1)))
                throw new ArgumentOutOfRangeException(nameof(materialThickness), "Bei " + materialThickness.ToString("0.##", CultureInfo.GetCultureInfo("de-DE"))
                    + " mm Materialstärke kann die Kamera nicht hoch genug fahren. Möglich sind bis " + Math.Max(model.PhotoHeadroom, 1) + " mm.");
        }

        /// <summary>Fährt in Maschinenkoordinaten hin, macht das Foto und holt es ab.</summary>
        private async Task<byte[]> Capture(double x, double y, double height, Func<Task> approach, CancellationToken cancel)
        {
            await InMachineCoordinates(async () =>
            {
                if (approach != null) await approach();
                using var response = await Request(() => new HttpRequestMessage(HttpMethod.Get, "api/request_capture_photo?index=0&x="
                    + Format(x) + "&y=" + Format(y) + "&z=" + Format(height) + "&feedRate=3000&photoQuality=" + PhotoQuality
                    + "&token=" + Uri.EscapeDataString(_token)), cancel);
                if (Flag(await Json(response, cancel), "status") != true)
                    throw new MachineConnectionException("Der Snapmaker konnte kein Foto aufnehmen.");
            }, cancel);
            using var image = await Request(() => Get("api/get_camera_image", "index=0&"), cancel);
            return await image.Content.ReadAsByteArrayAsync(cancel);
        }

        private async Task<BedMapping> ReadMapping(CancellationToken cancel)
        {
            using var response = await Request(() => Get("api/request_10w_laser_camera_calibration"), cancel);
            var json = await Json(response, cancel);
            try
            {
                return new BedMapping(Points(json, "points"), Points(json, "corners"));
            }
            catch (ArgumentException ex)
            {
                throw new MachineConnectionException("Die Kamera des Snapmaker ist nicht kalibriert.", ex) { Problem = ConnectionProblem.NotReady };
            }
        }

        private static List<Point2D> Points(JsonElement json, string name) =>
            json.ValueKind == JsonValueKind.Object && json.TryGetProperty(name, out var list) && list.ValueKind == JsonValueKind.Array
                ? list.EnumerateArray().Select(p => new Point2D(Number(p, "x") ?? double.NaN, Number(p, "y") ?? double.NaN)).ToList()
                : new List<Point2D>();

        // ---- Gemeinsames

        /// <summary>
        /// Führt eine Bewegung in Maschinenkoordinaten aus. G53 vorher ist auch nötig, damit G54 danach den gespeicherten
        /// Nullpunkt wirklich lädt: Nach Home hält die Firmware G54 noch für aktiv und ignoriert es sonst.
        /// </summary>
        private async Task InMachineCoordinates(Func<Task> move, CancellationToken cancel)
        {
            await Execute("G53", cancel);
            try
            {
                await move();
            }
            finally
            {
                // Auch nach einem Abbruch zurück auf den Nullpunkt des Werkstücks.
                await Execute("G54", CancellationToken.None);
            }
        }

        private async Task Execute(string gcode, CancellationToken cancel) =>
            (await Request(() => Form("api/v1/execute_code", ("code", gcode)), cancel)).Dispose();

        private async Task<JsonElement> ReadStatus(CancellationToken cancel)
        {
            using var response = await Request(() => Get("api/v1/status"), cancel);
            if (response.StatusCode == HttpStatusCode.NoContent) throw WaitingForAllow();
            return await Json(response, cancel);
        }

        private async Task RequireReadyLaser(CancellationToken cancel)
        {
            var status = await ReadStatus(cancel);
            RequireLaser(status);
            RequireReady(status);
        }

        private static void RequireLaser(JsonElement status)
        {
            if (Text(status, "toolHead") != Laser10W) throw NotReady("Am Snapmaker ist kein 10-W-Laser montiert.");
        }

        private static void RequireReady(JsonElement status)
        {
            var s = ToStatus(status);
            if (s.State != MachineState.Idle) throw NotReady("Der Snapmaker arbeitet gerade (" + s.Text + ").");
            if (s.Homed != true) throw NotReady("Der Snapmaker ist nicht referenziert. Bitte zuerst Home ausführen.");
        }

        private Model CurrentModel()
        {
            var info = _info ?? throw NotConnected();
            return Models.FirstOrDefault(m => info.Name.Contains(m.Series, StringComparison.OrdinalIgnoreCase))
                ?? throw NotReady("Für „" + info.Name + "“ sind Kamera- und Messposition nicht bekannt.");
        }

        private async Task<MachineInfo> OpenSession(CancellationToken cancel)
        {
            _info = null;
            using var response = await Exchange(() => Form("api/v1/connect"), cancel);
            if (response.StatusCode == HttpStatusCode.Forbidden)
                throw new MachineConnectionException("Der Snapmaker ist belegt: Eine andere Verbindung hält ihn, z. B. Luban, sm2uploader oder n8n.")
                    { Problem = ConnectionProblem.Busy };
            if (response.StatusCode == HttpStatusCode.Unauthorized) throw WaitingForAllow();
            if (!response.IsSuccessStatusCode) throw await Error(response);
            var json = await Json(response, cancel);
            if (Text(json, "token") != _token) throw WaitingForAllow();
            string series = Text(json, "series") ?? "Snapmaker";
            var model = Models.FirstOrDefault(m => series.Contains(m.Series, StringComparison.OrdinalIgnoreCase));
            return _info = new MachineInfo(series, Address) { WorkArea = model == null ? null : new Bounds2D(0, 0, model.SizeX, model.SizeY) };
        }

        /// <summary>
        /// Schickt eine Anfrage in der bestehenden Sitzung. Nach Home oder einem Foto verwirft der Drucker die Sitzung
        /// (401) und führt die Anfrage nicht aus; dann einmal mit demselben Token neu verbinden und wiederholen.
        /// </summary>
        private async Task<HttpResponseMessage> Request(Func<HttpRequestMessage> create, CancellationToken cancel, bool urgent = false)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (!urgent) await _gate.WaitAsync(cancel);
            try
            {
                if (_info == null) throw NotConnected();
                var response = await Exchange(create, cancel);
                if (response.StatusCode == HttpStatusCode.Unauthorized)
                {
                    response.Dispose();
                    await OpenSession(cancel);
                    response = await Exchange(create, cancel);
                }
                if (response.IsSuccessStatusCode) return response;
                using (response) throw await Error(response);
            }
            finally
            {
                if (!urgent) _gate.Release();
            }
        }

        private async Task<HttpResponseMessage> Exchange(Func<HttpRequestMessage> create, CancellationToken cancel)
        {
            using var request = create();
            try
            {
                return await _http.SendAsync(request, cancel);
            }
            catch (HttpRequestException ex)
            {
                throw new MachineConnectionException("Der Snapmaker unter " + Address + " ist nicht erreichbar: " + ex.Message, ex)
                    { Problem = ConnectionProblem.Unreachable };
            }
            catch (OperationCanceledException ex) when (!cancel.IsCancellationRequested)
            {
                throw new MachineConnectionException("Der Snapmaker unter " + Address + " antwortet nicht.", ex) { Problem = ConnectionProblem.Unreachable };
            }
        }

        private HttpRequestMessage Get(string path, string query = "") =>
            new HttpRequestMessage(HttpMethod.Get, path + "?" + query + "token=" + Uri.EscapeDataString(_token));

        private HttpRequestMessage Form(string path, params (string Name, string Value)[] fields) =>
            new HttpRequestMessage(HttpMethod.Post, path)
            {
                Content = new FormUrlEncodedContent(fields.Prepend(("token", _token)).Select(f => new KeyValuePair<string, string>(f.Item1, f.Item2))),
            };

        private static ByteArrayContent Part(string name, byte[] data, string fileName = null)
        {
            var part = new ByteArrayContent(data);
            // Namen in Anführungszeichen, wie Browser sie senden; .NET ließe sie sonst weg.
            part.Headers.ContentDisposition = new ContentDispositionHeaderValue("form-data") { Name = "\"" + name + "\"" };
            if (fileName != null) part.Headers.ContentDisposition.FileName = "\"" + fileName.Replace("\"", "") + "\"";
            return part;
        }

        private static async Task<JsonElement> Json(HttpResponseMessage response, CancellationToken cancel)
        {
            try
            {
                using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancel));
                return doc.RootElement.Clone();
            }
            catch (JsonException ex)
            {
                throw new MachineConnectionException("Der Snapmaker hat unerwartet geantwortet.", ex);
            }
        }

        private static async Task<MachineConnectionException> Error(HttpResponseMessage response)
        {
            string body = (await response.Content.ReadAsStringAsync()).Trim();
            if (body.Length > 200) body = body.Substring(0, 200) + " …";
            return new MachineConnectionException("Der Snapmaker meldet Fehler " + (int)response.StatusCode + (body.Length > 0 ? ": " + body : "."));
        }

        private static MachineConnectionException NotConnected() => NotReady("Der Snapmaker ist nicht verbunden.");

        private static MachineConnectionException NotReady(string message) => new MachineConnectionException(message) { Problem = ConnectionProblem.NotReady };

        private static MachineConnectionException WaitingForAllow() =>
            new MachineConnectionException("Der Snapmaker nimmt den Token nicht an. Eine Abfrage am Touchscreen bitte nicht bestätigen, sondern den Token im Profil prüfen.")
                { Problem = ConnectionProblem.AccessDenied };

        private static string Format(double value) => value.ToString("0.###", CultureInfo.InvariantCulture);

        private static double? Number(JsonElement json, string name) =>
            json.ValueKind == JsonValueKind.Object && json.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null;

        private static string Text(JsonElement json, string name) =>
            json.ValueKind == JsonValueKind.Object && json.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

        private static bool? Flag(JsonElement json, string name) =>
            json.ValueKind == JsonValueKind.Object && json.TryGetProperty(name, out var v)
                ? v.ValueKind == JsonValueKind.True ? true : v.ValueKind == JsonValueKind.False ? false : null
                : null;

        public async ValueTask DisposeAsync()
        {
            if (_disposed) return;
            try
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
                await DisconnectAsync(timeout.Token).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is MachineConnectionException || ex is OperationCanceledException)
            {
                // Beim Schließen nicht mehr zu retten.
            }
            _disposed = true;
            _http.Dispose();
        }
    }
}
