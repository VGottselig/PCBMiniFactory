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
    /// Direct connection to the Snapmaker 2.0 via the HTTP interface of the touchscreen (port 8080), see
    /// docs/Snapmaker-A350T.md. The printer allows only one session: while it lasts, Luban, sm2uploader and other
    /// programs are locked out. Focus, measuring and camera are only available with the 10 W laser.
    /// </summary>
    public sealed class SnapmakerConnection : IMachineConnection, IJobControl, IFocusSource, ISpindleHead, IThicknessProbe, IBedCamera, IDetailCamera, IEnclosure, IAccessRequest
    {
        /// <summary>JPEG level: 0 is best (14 s), 5 looks the same and takes about 4 s.</summary>
        private const int PhotoQuality = 5;

        // Fixed image size of the camera.
        private const int PhotoWidth = 1024, PhotoHeight = 1280;

        /// <summary>Largest amount of the focus correction in mm; protects against typing errors.</summary>
        public const double MaxCorrection = 10;

        /// <summary>
        /// When measuring, the head is beside the measuring point because it measures at an angle (Luban, FileTransferView.tsx:
        /// 166/√3 − 30 + 19/2 and 10/2).
        /// </summary>
        public static readonly Point2D ProbeOffset = new Point2D(166 / Math.Sqrt(3) - 30 + 9.5, 5);

        /// <summary>Machine Z in mm at which the head moves to the measuring point if it is lower.</summary>
        private const double ProbeTravelHeight = 170;

        private const string Laser10W = "TOOLHEAD_LASER_2";

        /// <summary>Photo position of the camera (Luban, LASER_10W_TAKE_PHOTO_POSITION) and work area.</summary>
        /// <param name="PhotoHeadroom">
        /// The camera may be this many mm higher. A350: the head was already at Z 334 on 2026-12-23; others are untested.
        /// </param>
        /// <param name="Camera">Position of the camera, for close-ups; null if it has not been measured.</param>
        private sealed record Model(string Series, MachinePosition Photo, double SizeX, double SizeY, double PhotoHeadroom = 0, CameraGeometry Camera = null);

        /// <param name="OffsetX">Camera relative to the head position, mm.</param>
        /// <param name="ZeroHeight">Machine Z at which the camera would theoretically be on the bed.</param>
        /// <param name="DetailZ">Machine Z for close-ups on the bed without material.</param>
        private sealed record CameraGeometry(double OffsetX, double OffsetY, double ZeroHeight, double DetailZ);

        private static readonly Model[] Models =
        {
            new Model("A150", new MachinePosition(155, 82, 150), 160, 160),
            new Model("A250", new MachinePosition(186, 130, 230), 230, 250),
            new Model("A350", new MachinePosition(232, 178, 290), 320, 350, 40,
                // Determined from five photos between Z 90 and Z 290 (2026-12-23), see docs/Snapmaker-A350T.md.
                new CameraGeometry(-60.0, -0.85, 13.2, 120)),
        };

        private readonly HttpClient _http;
        private string _token;
        private readonly SemaphoreSlim _gate = new SemaphoreSlim(1, 1);
        private MachineInfo _info;
        private bool _disposed;

        /// <param name="address">e.g. http://192.168.1.60:8080; without a port, 8080 is added.</param>
        /// <param name="token">
        /// Token already confirmed on the touchscreen. Empty or no longer valid: <see cref="ConnectAsync"/> gets a new one,
        /// which the user has to confirm on the touchscreen. The printer remembers only a few, so never omit a known one.
        /// </param>
        /// <param name="handler">For tests only.</param>
        public SnapmakerConnection(string address, string token, HttpMessageHandler handler = null)
        {
            Address = NormalizeAddress(address);
            _token = string.IsNullOrWhiteSpace(token) ? null : token.Trim();
            _http = handler == null ? new HttpClient() : new HttpClient(handler);
            _http.BaseAddress = Address;
            _http.Timeout = TimeSpan.FromMinutes(5);
        }

        public Uri Address { get; }

        public bool IsConnected => _info != null;

        public event Action<bool> AwaitingConfirmation;

        /// <summary>Connected; this token is valid and should be kept.</summary>
        public event Action<string> TokenAccepted;

        /// <summary>For this long, <see cref="ConnectAsync"/> waits for the user to confirm on the touchscreen.</summary>
        public TimeSpan ConfirmTimeout { get; init; } = TimeSpan.FromMinutes(2);

        /// <summary>Interval of the queries while waiting for the confirmation.</summary>
        public TimeSpan ConfirmPoll { get; init; } = TimeSpan.FromSeconds(1);

        public static Uri NormalizeAddress(string address)
        {
            string text = (address ?? "").Trim();
            if (text.Length > 0 && !text.Contains("://")) text = "http://" + text;
            if (!Uri.TryCreate(text, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttp)
                throw new MachineConnectionException("The Snapmaker address “" + address + "” is invalid.");
            return new UriBuilder(Uri.UriSchemeHttp, uri.Host, uri.IsDefaultPort ? 8080 : uri.Port).Uri;
        }

        // ---- IMachineConnection

        public async Task<MachineInfo> ConnectAsync(CancellationToken cancel = default)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            await _gate.WaitAsync(cancel);
            try
            {
                return await RequestAccess(cancel);
            }
            finally
            {
                _gate.Release();
            }
        }

        /// <summary>
        /// Opens the session and gets a new token if there is none or the printer rejects it. As in Luban: the printer names
        /// the token in its answer and reports an empty status until the user has confirmed on the touchscreen.
        /// </summary>
        private async Task<MachineInfo> RequestAccess(CancellationToken cancel)
        {
            string known = _token;
            bool opened = false, waiting = false, first = true;
            try
            {
                var info = await OpenSession(cancel, anyToken: true);
                opened = true;
                _info = null;
                var until = DateTime.UtcNow + ConfirmTimeout;
                while (true)
                {
                    using var response = await Exchange(() => Get("api/v1/status"), cancel);
                    if (response.IsSuccessStatusCode)
                    {
                        if (response.StatusCode != HttpStatusCode.NoContent && (await response.Content.ReadAsStringAsync(cancel)).Trim() is not ("" or "{}")) break;
                    }
                    else if (_token == known && !waiting) break; // The token was fine; the session itself is handled as usual.
                    else if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
                        throw Denied("The connection was refused on the touchscreen of the Snapmaker.");
                    else throw await Error(response);
                    if (DateTime.UtcNow >= until) throw Denied("The connection was not confirmed on the touchscreen of the Snapmaker.");
                    // With a known token a single empty answer is not yet a question on the touchscreen.
                    if (!waiting && (_token != known || !first)) AwaitingConfirmation?.Invoke(waiting = true);
                    first = false;
                    await Task.Delay(ConfirmPoll, cancel);
                }
                _info = info;
                try { TokenAccepted?.Invoke(_token); }
                catch (Exception ex) when (ex is System.IO.IOException || ex is UnauthorizedAccessException)
                {
                    // The connection works; only the printer will ask again next time.
                }
                return info;
            }
            catch
            {
                if (opened) await Abandon();
                // An unconfirmed token is worthless; the known one stays.
                _token = known;
                throw;
            }
            finally
            {
                if (waiting) AwaitingConfirmation?.Invoke(false);
            }
        }

        /// <summary>Releases the printer after an attempt that did not succeed.</summary>
        private async Task Abandon()
        {
            _info = null;
            try
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
                (await Exchange(() => Form("api/v1/disconnect"), timeout.Token)).Dispose();
            }
            catch (Exception ex) when (ex is MachineConnectionException || ex is OperationCanceledException) { }
        }

        public async Task DisconnectAsync(CancellationToken cancel = default)
        {
            await _gate.WaitAsync(cancel);
            try
            {
                if (_info == null) return;
                _info = null;
                // 401: the printer has already dropped the session itself, e.g. after homing. Then it is free.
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
                _ => throw new ArgumentException("The Snapmaker needs the tool of the job.", nameof(file)),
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
        /// Starts without the touchscreen procedure. For the laser call <see cref="MoveToFocusAsync"/> first, otherwise
        /// it burns at whatever height the head happens to be.
        /// </summary>
        public Task StartAsync(CancellationToken cancel = default) => Command("start_print", cancel);

        // Pause and stop do not wait for a running request, such as a photo.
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
                throw new ArgumentOutOfRangeException(nameof(materialThickness), "The material thickness must not be negative.");
            if (!(Math.Abs(correction) <= MaxCorrection))
                throw new ArgumentOutOfRangeException(nameof(correction), "The focus correction must be at most " + MaxCorrection + " mm.");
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
                : throw NotReady("The Snapmaker reports no focus. Please calibrate the laser.");
        }

        // ---- ISpindleHead

        /// <summary>For this long, position and origin in the status may disagree after G53/G54 (measured: up to 3 s).</summary>
        public TimeSpan SettleTime { get; init; } = TimeSpan.FromSeconds(4);

        public async Task<MachineStatus> ReadSpindleOriginAsync(CancellationToken cancel = default)
        {
            var status = await ReadStatus(cancel);
            // Luban knows "TOOLHEAD_CNC_1"; the stronger spindle is probably named similarly.
            if (Text(status, "toolHead") is not string head || !head.StartsWith("TOOLHEAD_CNC", StringComparison.Ordinal))
                throw NotReady("No CNC module is mounted on the Snapmaker.");
            RequireReady(status);
            // After homing, the origin set no longer applies, without the device showing it. G53 and G54 load it again.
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
            throw NotReady("The Snapmaker does not report its origin reliably.");
        }

        // ---- IThicknessProbe

        public Bounds2D? ProbeArea => _info is { } info && Models.FirstOrDefault(m => info.Name.Contains(m.Series, StringComparison.OrdinalIgnoreCase)) is Model model
            ? ProbeAreaOf(model)
            : null;

        /// <summary>While measuring, the head is beside the point and has to stay above the bed itself.</summary>
        private static Bounds2D ProbeAreaOf(Model model) => new Bounds2D(0, 0, model.SizeX - ProbeOffset.X, model.SizeY - ProbeOffset.Y);

        public async Task<double> MeasureThicknessAsync(Point2D point, CancellationToken cancel = default)
        {
            var model = CurrentModel();
            double x = point.X + ProbeOffset.X, y = point.Y + ProbeOffset.Y;
            var area = ProbeAreaOf(model);
            if (!area.Contains(point))
                throw new ArgumentOutOfRangeException(nameof(point), "The Snapmaker cannot measure at this point. Possible are X 0 to "
                    + Math.Floor(area.MaxX) + " and Y 0 to " + Math.Floor(area.MaxY) + " mm.");
            await RequireReadyLaser(cancel);
            if (ToStatus(await ReadStatus(cancel)).MachinePosition is not MachinePosition at)
                throw NotReady("The Snapmaker does not report its position.");
            double measured = double.NaN;
            // As for the photo: the work origin must not shift the measuring point.
            await InMachineCoordinates(async () =>
            {
                // After a job the head is close above the material; first up, then sideways.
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
                    throw new MachineConnectionException("The Snapmaker could not measure the material thickness there.");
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

        /// <summary>Like Luban: only the field that should change, 0 or 100 %.</summary>
        private async Task SetEnclosure(string field, bool on, CancellationToken cancel) =>
            (await Request(() => Form("api/v1/enclosure", (field, on ? "100" : "0")), cancel)).Dispose();

        // ---- IBedCamera

        public async Task<BedPhoto> TakePhotoAsync(double materialThickness = 0, CancellationToken cancel = default)
        {
            var model = CurrentModel();
            var at = model.Photo;
            RequirePhotoHeight(model, materialThickness);
            // Same distance to the surface as during calibration, so its mapping applies there unchanged.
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
                throw new ArgumentOutOfRangeException(nameof(point), "The point is not on the bed.");
            RequirePhotoHeight(model, materialThickness);
            var (x, y) = DetailHead(model, camera, point);
            double height = camera.DetailZ + materialThickness;
            await RequireReadyLaser(cancel);
            if (ToStatus(await ReadStatus(cancel)).MachinePosition is not MachinePosition at)
                throw NotReady("The Snapmaker does not report its position.");
            var mapping = DetailMapping(await ReadMapping(cancel), model, camera, x, y);
            var jpeg = await Capture(x, y, height, async () =>
            {
                // First up, then sideways, finally straight down: the head does not brush anything lying next to the point.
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
            model.Camera ?? throw NotReady("For “" + _info.Name + "” the camera position has not been measured, so detail photos are not possible.");

        /// <summary>Head position at which the camera is above the point, as far as the head stays above the bed.</summary>
        private static (double X, double Y) DetailHead(Model model, CameraGeometry camera, Point2D point) =>
            (Math.Clamp(point.X - camera.OffsetX, 0, model.SizeX), Math.Clamp(point.Y - camera.OffsetY, 0, model.SizeY));

        private static BedMapping DetailMapping(BedMapping calibrated, Model model, CameraGeometry camera, double x, double y) => calibrated.From(
            new Point2D(model.Photo.X + camera.OffsetX, model.Photo.Y + camera.OffsetY), model.Photo.Z - camera.ZeroHeight,
            new Point2D(x + camera.OffsetX, y + camera.OffsetY), camera.DetailZ - camera.ZeroHeight);

        private static void RequirePhotoHeight(Model model, double materialThickness)
        {
            if (!(materialThickness >= 0 && materialThickness <= Math.Max(model.PhotoHeadroom, 1)))
                throw new ArgumentOutOfRangeException(nameof(materialThickness), "With " + materialThickness.ToString("0.##", CultureInfo.InvariantCulture)
                    + " mm of material the camera cannot move high enough. The limit is " + Math.Max(model.PhotoHeadroom, 1) + " mm.");
        }

        /// <summary>Moves there in machine coordinates, takes the photo and fetches it.</summary>
        private async Task<byte[]> Capture(double x, double y, double height, Func<Task> approach, CancellationToken cancel)
        {
            await InMachineCoordinates(async () =>
            {
                if (approach != null) await approach();
                using var response = await Request(() => new HttpRequestMessage(HttpMethod.Get, "api/request_capture_photo?index=0&x="
                    + Format(x) + "&y=" + Format(y) + "&z=" + Format(height) + "&feedRate=3000&photoQuality=" + PhotoQuality
                    + "&token=" + Uri.EscapeDataString(_token)), cancel);
                if (Flag(await Json(response, cancel), "status") != true)
                    throw new MachineConnectionException("The Snapmaker could not take a photo.");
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
                throw new MachineConnectionException("The camera of the Snapmaker is not calibrated.", ex) { Problem = ConnectionProblem.NotReady };
            }
        }

        private static List<Point2D> Points(JsonElement json, string name) =>
            json.ValueKind == JsonValueKind.Object && json.TryGetProperty(name, out var list) && list.ValueKind == JsonValueKind.Array
                ? list.EnumerateArray().Select(p => new Point2D(Number(p, "x") ?? double.NaN, Number(p, "y") ?? double.NaN)).ToList()
                : new List<Point2D>();

        // ---- Shared

        /// <summary>
        /// Executes a move in machine coordinates. G53 beforehand is also necessary so that G54 afterwards really loads the
        /// stored origin: after homing, the firmware still considers G54 active and otherwise ignores it.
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
                // Return to the work origin even after a cancellation.
                await Execute("G54", CancellationToken.None);
            }
        }

        private async Task Execute(string gcode, CancellationToken cancel) =>
            (await Request(() => Form("api/v1/execute_code", ("code", gcode)), cancel)).Dispose();

        private async Task<JsonElement> ReadStatus(CancellationToken cancel)
        {
            using var response = await Request(() => Get("api/v1/status"), cancel);
            if (response.StatusCode == HttpStatusCode.NoContent) throw Denied("The Snapmaker is waiting for permission on its touchscreen. Please connect again.");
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
            if (Text(status, "toolHead") != Laser10W) throw NotReady("No 10 W laser is mounted on the Snapmaker.");
        }

        private static void RequireReady(JsonElement status)
        {
            var s = ToStatus(status);
            if (s.State != MachineState.Idle) throw NotReady("The Snapmaker is busy (" + s.Text + ").");
            if (s.Homed != true) throw NotReady("The Snapmaker is not homed. Please run Home first.");
        }

        private Model CurrentModel()
        {
            var info = _info ?? throw NotConnected();
            return Models.FirstOrDefault(m => info.Name.Contains(m.Series, StringComparison.OrdinalIgnoreCase))
                ?? throw NotReady("For “" + info.Name + "” the camera and measuring positions are not known.");
        }

        /// <param name="anyToken">Accept a new token. Not within a session, where the user is not expecting a question.</param>
        private async Task<MachineInfo> OpenSession(CancellationToken cancel, bool anyToken = false)
        {
            _info = null;
            using var response = await Exchange(() => Form("api/v1/connect"), cancel);
            // Forbidden means busy: the token may well be valid, so it must be kept.
            if (response.StatusCode == HttpStatusCode.Forbidden)
                throw new MachineConnectionException("The Snapmaker is busy: another connection holds it, e.g. Luban or sm2uploader.")
                    { Problem = ConnectionProblem.Busy };
            if (response.StatusCode == HttpStatusCode.Unauthorized)
            {
                if (!anyToken || _token == null) throw Denied("The Snapmaker refuses the connection.");
                string known = _token;
                _token = null;
                try { return await OpenSession(cancel, true); }
                catch { _token = known; throw; }
            }
            if (!response.IsSuccessStatusCode) throw await Error(response);
            var json = await Json(response, cancel);
            string token = Text(json, "token");
            if (string.IsNullOrEmpty(token)) throw Denied("The Snapmaker did not grant access.");
            if (token != _token && !anyToken) throw Denied("The Snapmaker no longer accepts the access of the app. Please connect again.");
            _token = token;
            string series = Text(json, "series") ?? "Snapmaker";
            var model = Models.FirstOrDefault(m => series.Contains(m.Series, StringComparison.OrdinalIgnoreCase));
            return _info = new MachineInfo(series, Address) { WorkArea = model == null ? null : new Bounds2D(0, 0, model.SizeX, model.SizeY) };
        }

        /// <summary>
        /// Sends a request in the existing session. After homing or a photo the printer drops the session
        /// (401) and does not execute the request; then reconnect once with the same token and repeat it.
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
                throw new MachineConnectionException("The Snapmaker at " + Address + " is not reachable: " + ex.Message, ex)
                    { Problem = ConnectionProblem.Unreachable };
            }
            catch (OperationCanceledException ex) when (!cancel.IsCancellationRequested)
            {
                throw new MachineConnectionException("The Snapmaker at " + Address + " does not answer.", ex) { Problem = ConnectionProblem.Unreachable };
            }
        }

        private HttpRequestMessage Get(string path, string query = "") =>
            new HttpRequestMessage(HttpMethod.Get, path + "?" + query + "token=" + Uri.EscapeDataString(_token ?? ""));

        private HttpRequestMessage Form(string path, params (string Name, string Value)[] fields) =>
            new HttpRequestMessage(HttpMethod.Post, path)
            {
                Content = new FormUrlEncodedContent((_token == null ? fields : fields.Prepend(("token", _token))).Select(f => new KeyValuePair<string, string>(f.Item1, f.Item2))),
            };

        private static ByteArrayContent Part(string name, byte[] data, string fileName = null)
        {
            var part = new ByteArrayContent(data);
            // Names in quotation marks, as browsers send them; .NET would omit them otherwise.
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
                throw new MachineConnectionException("The Snapmaker gave an unexpected answer.", ex);
            }
        }

        private static async Task<MachineConnectionException> Error(HttpResponseMessage response)
        {
            string body = (await response.Content.ReadAsStringAsync()).Trim();
            if (body.Length > 200) body = body.Substring(0, 200) + " …";
            return new MachineConnectionException("The Snapmaker reports error " + (int)response.StatusCode + (body.Length > 0 ? ": " + body : "."));
        }

        private static MachineConnectionException NotConnected() => NotReady("The Snapmaker is not connected.");

        private static MachineConnectionException NotReady(string message) => new MachineConnectionException(message) { Problem = ConnectionProblem.NotReady };

        private static MachineConnectionException Denied(string message) => new MachineConnectionException(message) { Problem = ConnectionProblem.AccessDenied };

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
                // Nothing more can be done while closing.
            }
            _disposed = true;
            _http.Dispose();
        }
    }
}
