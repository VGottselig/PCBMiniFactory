using PCBMiniFactory.Core;
using PCBMiniFactory.Machine;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace PCBMiniFactory.Tests
{
    /// <summary>Checks the device connections against simulated servers, without a network and without a machine.</summary>
    public class MachineConnectionTests
    {
        private const string Token = "test-token";

        /// <summary>Simulates the Snapmaker: one session, 401 without it. Logs "path" or "code:G-code".</summary>
        private sealed class FakeSnapmaker : HttpMessageHandler
        {
            public readonly List<string> Log = new();
            public string LastBody = "", LastQuery = "";
            public bool Session, Busy, PhotoFails;
            public string ReturnedToken = Token, Status = "IDLE", Head = "TOOLHEAD_LASER_2", Homed = "true", Focus = "40", Enclosure = "true", Led = "100", Fan = "0", ProbeQuery = "", PhotoQuery = "";
            public bool ProbeFails;

            // Permission on the touchscreen: "Expired" rejects the known token, "Pending" is the number of empty status answers.
            public bool Expired, Refused;
            public int Pending;
            public string Current = Token;

            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
            {
                string body = request.Content == null ? "" : await request.Content.ReadAsStringAsync(cancel);
                string path = request.RequestUri.AbsolutePath.Split('/').Last();
                bool none = path == "connect" && !body.Contains("token=");
                if (!none) Assert.Contains(path == "connect" ? "token=" : Current, body + request.RequestUri.Query);
                if (path == "connect")
                {
                    Log.Add(none ? "connect:none" : path);
                    if (Busy) return Reply(HttpStatusCode.Forbidden, "Failed to connect");
                    if (Expired && !none) return Reply(HttpStatusCode.Unauthorized, "");
                    Session = true;
                    Current = none ? "fresh" : ReturnedToken;
                    return Reply(HttpStatusCode.OK, "{\"token\":\"" + Current + "\",\"series\":\"Snapmaker 2.0 A350\",\"headType\":4}");
                }
                if (!Session)
                {
                    Log.Add(path + ":401");
                    return Reply(HttpStatusCode.Unauthorized, "Machine is not connected yet.");
                }
                Log.Add(path == "execute_code" ? "code:" + WebUtility.UrlDecode(body.Split("code=")[1]) : path);
                if (path != "status") (LastBody, LastQuery) = (body, request.RequestUri.Query);
                switch (path)
                {
                    case "disconnect":
                        Session = false;
                        return Reply(HttpStatusCode.OK, "");
                    case "status" when Pending > 0:
                        Pending--;
                        return new HttpResponseMessage(HttpStatusCode.NoContent);
                    case "status" when Refused:
                        Session = false;
                        return Reply(HttpStatusCode.Unauthorized, "");
                    case "status":
                        return Reply(HttpStatusCode.OK, "{\"status\":\"" + Status + "\",\"x\":129.5,\"y\":54.5,\"z\":-13.728,\"homed\":" + Homed
                            + ",\"offsetX\":-102.5,\"offsetY\":-123.5,\"offsetZ\":-41.728,\"toolHead\":\"" + Head + "\",\"laserFocalLength\":" + Focus
                            + ",\"currentLine\":10,\"totalLines\":200,\"remainingTime\":90}");
                    case "enclosure":
                        if (request.Method == HttpMethod.Post)
                        {
                            foreach (var pair in body.Split((char)38).Select(p => p.Split((char)61)))
                                if (pair[0] == "led") Led = pair[1]; else if (pair[0] == "fan") Fan = pair[1];
                            return Reply(HttpStatusCode.OK, "");
                        }
                        return Reply(HttpStatusCode.OK, "{\"isReady\":" + Enclosure + ",\"isDoorEnabled\":false,\"led\":" + Led + ",\"fan\":" + Fan + "}");
                    case "request_capture_photo":
                        PhotoQuery = request.RequestUri.Query;
                        // Like the device: after taking a photo the session is gone.
                        Session = false;
                        return Reply(HttpStatusCode.OK, PhotoFails ? "{\"status\":false}" : "{\"status\":true}");
                    case "get_camera_image":
                        return Reply(HttpStatusCode.OK, "JPEG");
                    case "request_10w_laser_camera_calibration":
                        return Reply(HttpStatusCode.OK, "{\"points\":[{\"x\":363,\"y\":508},{\"x\":657,\"y\":501},{\"x\":665,\"y\":777},{\"x\":370,\"y\":782}],"
                            + "\"corners\":[{\"x\":122,\"y\":228},{\"x\":222,\"y\":228},{\"x\":222,\"y\":128},{\"x\":122,\"y\":128}]}");
                    case "request_Laser_Material_Thickness":
                        ProbeQuery = request.RequestUri.Query;
                        if (ProbeFails) return Reply(HttpStatusCode.OK, "{\"status\":false}");
                        return Reply(HttpStatusCode.OK, "{\"status\":true,\"thickness\":3.05}");
                    default:
                        return Reply(HttpStatusCode.OK, "ok");
                }
            }

            public IEnumerable<string> Moves => Log.Where(l => l.StartsWith("code:") || l.StartsWith("request_capture") || l.StartsWith("request_Laser"));
        }

        private static HttpResponseMessage Reply(HttpStatusCode status, string text) => new(status) { Content = new StringContent(text, Encoding.UTF8) };

        private static CancellationToken Cancel => TestContext.Current.CancellationToken;

        private static async Task<SnapmakerConnection> Connected(FakeSnapmaker server)
        {
            var connection = new SnapmakerConnection("snapmaker.test", Token, server);
            await connection.ConnectAsync(Cancel);
            server.Log.Clear();
            return connection;
        }

        [Fact]
        public async Task Snapmaker_SpindleOrigin_IsReloaded_WithoutMoving()
        {
            var server = new FakeSnapmaker { Head = "TOOLHEAD_CNC_1" };
            await using var connection = new SnapmakerConnection("snapmaker.test", Token, server) { SettleTime = TimeSpan.FromMilliseconds(8) };
            await connection.ConnectAsync(Cancel);

            var status = await connection.ReadSpindleOriginAsync(Cancel);

            Assert.Equal(41.728, status.MachinePosition.Value.Z - status.Position.Value.Z, 3);
            Assert.Equal(new[] { "code:G53", "code:G54" }, server.Moves);
        }

        [Theory]
        [InlineData("TOOLHEAD_LASER_2", "IDLE", "true")]
        [InlineData("TOOLHEAD_CNC_1", "RUNNING", "true")]
        [InlineData("TOOLHEAD_CNC_1", "IDLE", "false")]
        public async Task Snapmaker_SpindleOrigin_WrongHeadOrNotReady_SendsNothing(string head, string state, string homed)
        {
            var server = new FakeSnapmaker { Head = head, Status = state, Homed = homed };
            await using var connection = await Connected(server);

            var ex = await Assert.ThrowsAsync<MachineConnectionException>(() => connection.ReadSpindleOriginAsync(Cancel));

            Assert.Equal(ConnectionProblem.NotReady, ex.Problem);
            Assert.Empty(server.Moves);
        }

        [Fact]
        public void Devices_OfferOnlyWhatTheyCan()
        {
            object snapmaker = new SnapmakerConnection("snapmaker.test", Token);
            object octoPrint = new OctoPrintConnection("octopi.test", "");

            Assert.True(snapmaker is IMachineConnection and IJobControl and IFocusSource and IThicknessProbe and IBedCamera);
            Assert.True(octoPrint is IMachineConnection and IJobControl);
            Assert.False(octoPrint is IFocusSource or IThicknessProbe or IBedCamera);
        }

        [Theory]
        [InlineData("snapmaker.local", "http://snapmaker.local:8080/")]
        [InlineData("http://192.168.1.5:9000/", "http://192.168.1.5:9000/")]
        public void Snapmaker_AddressGetsThePort(string input, string expected) =>
            Assert.Equal(expected, SnapmakerConnection.NormalizeAddress(input).ToString());

        [Fact]
        public async Task Snapmaker_ConnectsAndFreesTheDeviceOnDispose()
        {
            var server = new FakeSnapmaker();
            var connection = new SnapmakerConnection("snapmaker.test", Token, server);

            var info = await connection.ConnectAsync(Cancel);

            Assert.Equal("Snapmaker 2.0 A350", info.Name);
            Assert.True(connection.IsConnected);
            await connection.DisposeAsync();
            Assert.False(server.Session);
            Assert.Equal(new[] { "connect", "status", "disconnect" }, server.Log);
        }

        [Fact]
        public async Task Snapmaker_Busy_IsReported_WithoutRetry()
        {
            var server = new FakeSnapmaker { Busy = true };
            await using var connection = new SnapmakerConnection("snapmaker.test", Token, server);

            var ex = await Assert.ThrowsAsync<MachineConnectionException>(() => connection.ConnectAsync(Cancel));

            Assert.Equal(ConnectionProblem.Busy, ex.Problem);
            Assert.False(connection.IsConnected);
            Assert.Single(server.Log);
        }

        [Fact]
        public async Task Snapmaker_KnownToken_AsksNothing()
        {
            var server = new FakeSnapmaker();
            var (connection, log) = Requesting(server, Token);
            await using var _ = connection;

            await connection.ConnectAsync(Cancel);

            Assert.Equal(new[] { "connect", "status" }, server.Log);
            Assert.Equal(new[] { "accepted " + Token }, log);
        }

        [Theory]
        [InlineData(null, false, "", "connect:none")]
        [InlineData(Token, true, "", "connect,connect:none")]
        [InlineData(Token, false, "new", "connect")]
        public async Task Snapmaker_NoOrExpiredToken_GetsANewOne_AfterConfirmation(string token, bool expired, string returned, string connects)
        {
            var server = new FakeSnapmaker { Expired = expired, Pending = 3 };
            if (returned != "") server.ReturnedToken = returned;
            var (connection, log) = Requesting(server, token);
            await using var _ = connection;

            var info = await connection.ConnectAsync(Cancel);

            Assert.Equal("Snapmaker 2.0 A350", info.Name);
            Assert.True(connection.IsConnected);
            Assert.Equal(connects.Split(','), server.Log.Where(l => l.StartsWith("connect")));
            Assert.Equal(new[] { "waiting True", "accepted " + (returned == "" ? "fresh" : returned), "waiting False" }, log);
            Assert.Equal(MachineState.Idle, (await connection.GetStatusAsync(Cancel)).State);
        }

        [Theory]
        [InlineData(1, true, "refused")]
        [InlineData(int.MaxValue, false, "not confirmed")]
        public async Task Snapmaker_NotConfirmed_IsReported_AndReleased(int pending, bool refused, string message)
        {
            var server = new FakeSnapmaker { Expired = true, Pending = pending, Refused = refused };
            var (connection, log) = Requesting(server, Token);
            await using var _ = connection;

            var ex = await Assert.ThrowsAsync<MachineConnectionException>(() => connection.ConnectAsync(Cancel));

            Assert.Equal(ConnectionProblem.AccessDenied, ex.Problem);
            Assert.Contains(message, ex.Message);
            Assert.Equal(new[] { "waiting True", "waiting False" }, log);
            Assert.False(server.Session);
            Assert.False(connection.IsConnected);
        }

        [Fact]
        public async Task Snapmaker_Cancelled_WhileWaiting_ReleasesThePrinter()
        {
            var server = new FakeSnapmaker { Pending = int.MaxValue };
            var (connection, log) = Requesting(server, null);
            await using var _ = connection;
            using var cancel = new CancellationTokenSource();
            connection.AwaitingConfirmation += waiting => { if (waiting) cancel.Cancel(); };

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => connection.ConnectAsync(cancel.Token));

            Assert.Equal("disconnect", server.Log.Last());
            Assert.False(server.Session);
        }

        [Fact]
        public async Task Snapmaker_Busy_NeverRequestsANewToken()
        {
            var server = new FakeSnapmaker { Busy = true, Expired = true };
            var (connection, log) = Requesting(server, Token);
            await using var _ = connection;

            for (int i = 0; i < 3; i++) await Assert.ThrowsAsync<MachineConnectionException>(() => connection.ConnectAsync(Cancel));

            Assert.Equal(new[] { "connect", "connect", "connect" }, server.Log);
            Assert.Empty(log);
        }

        [Fact]
        public async Task Snapmaker_LostSession_DoesNotAskInTheMiddleOfTheWork()
        {
            var server = new FakeSnapmaker();
            await using var connection = await Connected(server);
            (server.Session, server.Expired) = (false, true);

            var ex = await Assert.ThrowsAsync<MachineConnectionException>(() => connection.SetLightAsync(true, Cancel));

            Assert.Equal(ConnectionProblem.AccessDenied, ex.Problem);
            Assert.DoesNotContain("connect:none", server.Log);
        }

        private static (SnapmakerConnection, List<string>) Requesting(FakeSnapmaker server, string token)
        {
            var log = new List<string>();
            var connection = new SnapmakerConnection("snapmaker.test", token, server)
                { ConfirmPoll = TimeSpan.FromMilliseconds(5), ConfirmTimeout = TimeSpan.FromMilliseconds(500) };
            connection.AwaitingConfirmation += waiting => log.Add("waiting " + waiting);
            connection.TokenAccepted += accepted => log.Add("accepted " + accepted);
            return (connection, log);
        }

        [Fact]
        public void Tokens_StoredOneWins_OldOneFromTheProfileStays()
        {
            string root = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "pcbmf-" + Guid.NewGuid());
            try
            {
                var tokens = new SnapmakerTokens(root);
                var profile = new MachineProfile { SnapmakerUrl = "Snapmaker.test", SnapmakerToken = " old " };
                var address = SnapmakerConnection.NormalizeAddress(profile.SnapmakerUrl);
                Assert.Equal("old", tokens.For(profile));
                Assert.Null(tokens.For(profile with { SnapmakerToken = "" }));

                tokens.Save(address, "new");
                tokens.Save(SnapmakerConnection.NormalizeAddress("other.test"), "second");

                tokens = new SnapmakerTokens(root);
                Assert.Equal("new", tokens.For(profile with { SnapmakerUrl = "http://snapmaker.test:8080" }));
                Assert.Equal("second", tokens.For(profile with { SnapmakerUrl = "other.test" }));
                Assert.Equal("old", tokens.For(profile with { SnapmakerUrl = "third.test" }));
            }
            finally
            {
                if (System.IO.Directory.Exists(root)) System.IO.Directory.Delete(root, true);
            }
        }

        [Fact]
        public async Task Snapmaker_LostSession_ReconnectsWithTheSameToken()
        {
            var server = new FakeSnapmaker();
            await using var connection = await Connected(server);
            server.Session = false;

            await connection.GetStatusAsync(Cancel);

            Assert.Equal(new[] { "status:401", "connect", "status" }, server.Log);
        }

        [Fact]
        public async Task Snapmaker_Status_HasWorkAndMachinePosition()
        {
            await using var connection = await Connected(new FakeSnapmaker { Status = "RUNNING" });

            var status = await connection.GetStatusAsync(Cancel);

            Assert.Equal(MachineState.Running, status.State);
            Assert.Equal(new MachinePosition(129.5, 54.5, -13.728), status.Position);
            Assert.Equal(232, status.MachinePosition.Value.X, 6);
            Assert.Equal(178, status.MachinePosition.Value.Y, 6);
            Assert.Equal(28, status.MachinePosition.Value.Z, 6);
            Assert.Equal((10, 200, TimeSpan.FromSeconds(90)), (status.CurrentLine, status.TotalLines, status.Remaining));
        }

        [Fact]
        public async Task Snapmaker_MoveToFocus_UsesTheCurrentFocusInMachineCoordinates()
        {
            var server = new FakeSnapmaker();
            await using var connection = await Connected(server);

            double z = await connection.MoveToFocusAsync(3, -0.5, Cancel);

            Assert.Equal(42.5, z, 6);
            Assert.Equal(new[] { "code:G53", "code:G0 Z42.5 F1500", "code:G54" }, server.Moves);
        }

        [Theory]
        [InlineData("RUNNING", "TOOLHEAD_LASER_2", "true", "40")]
        [InlineData("IDLE", "TOOLHEAD_3DPRINTING_1", "true", "40")]
        [InlineData("IDLE", "TOOLHEAD_LASER_2", "false", "40")]
        [InlineData("IDLE", "TOOLHEAD_LASER_2", "true", "0")]
        public async Task Snapmaker_NotReady_NeverMoves(string state, string head, string homed, string focus)
        {
            var server = new FakeSnapmaker { Status = state, Head = head, Homed = homed, Focus = focus };
            await using var connection = await Connected(server);

            var ex = await Assert.ThrowsAsync<MachineConnectionException>(() => connection.MoveToFocusAsync(3, 0, Cancel));

            Assert.Equal(ConnectionProblem.NotReady, ex.Problem);
            Assert.Empty(server.Moves);
        }

        [Theory]
        [InlineData(-1, 0)]
        [InlineData(double.NaN, 0)]
        [InlineData(3, -30)]
        [InlineData(3, double.NaN)]
        public async Task Snapmaker_BadHeight_NeverMoves(double thickness, double correction)
        {
            var server = new FakeSnapmaker();
            await using var connection = await Connected(server);

            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => connection.MoveToFocusAsync(thickness, correction, Cancel));

            Assert.Empty(server.Moves);
        }

        [Fact]
        public async Task Snapmaker_Probe_MovesTheHeadBesideThePoint()
        {
            var server = new FakeSnapmaker();
            await using var connection = await Connected(server);

            Assert.Equal(3.05, await connection.MeasureThicknessAsync(new Point2D(100, 50), Cancel));

            // First up, in machine coordinates, then the work origin again.
            Assert.Equal(new[] { "code:G53", "code:G0 Z170 F3000", "code:M400", "request_Laser_Material_Thickness", "code:G54" }, server.Moves);
            Assert.Contains("&x=175.34&y=55&", server.ProbeQuery);
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => connection.MeasureThicknessAsync(new Point2D(260, 50), Cancel));
        }

        [Fact]
        public async Task Snapmaker_FailedProbe_StillRestoresTheOrigin_AndBadPointsNeverMove()
        {
            var server = new FakeSnapmaker { ProbeFails = true };
            await using var connection = await Connected(server);

            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => connection.MeasureThicknessAsync(new Point2D(-1, 50), Cancel));
            Assert.Empty(server.Moves);
            await Assert.ThrowsAsync<MachineConnectionException>(() => connection.MeasureThicknessAsync(new Point2D(100, 50), Cancel));
            Assert.Equal("code:G54", server.Moves.Last());
        }

        [Fact]
        public async Task Snapmaker_Enclosure_SwitchesLightAndFanSeparately()
        {
            var server = new FakeSnapmaker();
            await using var connection = await Connected(server);

            Assert.Equal(new EnclosureStatus(true, false), await connection.GetEnclosureAsync(Cancel));
            await connection.SetFanAsync(true, Cancel);
            Assert.Equal(new EnclosureStatus(true, true), await connection.GetEnclosureAsync(Cancel));
            await connection.SetLightAsync(false, Cancel);
            Assert.Equal(new EnclosureStatus(false, true), await connection.GetEnclosureAsync(Cancel));
            Assert.Empty(server.Moves);

            server.Enclosure = "false";
            Assert.Null(await connection.GetEnclosureAsync(Cancel));
        }

        [Fact]
        public async Task Snapmaker_Photo_ComesWithMapping_AndRestoresTheOrigin()
        {
            var server = new FakeSnapmaker();
            await using var connection = await Connected(server);

            var photo = await connection.TakePhotoAsync(0, Cancel);

            Assert.Equal("JPEG", Encoding.UTF8.GetString(photo.Jpeg));
            var corner = photo.Mapping.ToBed(new Point2D(363, 508));
            Assert.Equal(122, corner.X, 6);
            Assert.Equal(228, corner.Y, 6);
            Assert.Equal(new[] { "code:G53", "request_capture_photo", "code:G54" }, server.Moves);
        }

        [Fact]
        public async Task Snapmaker_DetailPhoto_GoesUpThenAsideThenDown_AndRestoresTheOrigin()
        {
            var server = new FakeSnapmaker();
            await using var connection = await Connected(server);

            var photo = await connection.TakeDetailPhotoAsync(new Point2D(200, 100), 3, Cancel);

            Assert.Equal(new[] { "code:G53", "code:G0 Z123 F3000", "code:G0 X260 Y100.85 F3000", "code:M400", "request_capture_photo", "code:G54" }, server.Moves);
            Assert.Contains("&x=260&y=100.85&z=123&", server.PhotoQuery);
            var area = photo.Mapping.Visible(1024, 1280);
            Assert.InRange((area.MinX + area.MaxX) / 2, 190, 210);
            Assert.InRange((area.MinY + area.MaxY) / 2, 85, 115);
        }

        [Fact]
        public async Task Snapmaker_DetailPhoto_StaysOnTheBed_AndBadPointsNeverMove()
        {
            var server = new FakeSnapmaker();
            await using var connection = await Connected(server);

            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => connection.TakeDetailPhotoAsync(new Point2D(-1, 100), 0, Cancel));
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => connection.TakeDetailPhotoAsync(new Point2D(100, 100), 60, Cancel));
            Assert.Empty(server.Moves);

            var photo = await connection.TakeDetailPhotoAsync(new Point2D(320, 350), 0, Cancel);
            Assert.Contains("&x=320&y=350&z=120&", server.PhotoQuery);
            Assert.True(photo.Mapping.Visible(1024, 1280).MaxX >= 320);
        }

        [Fact]
        public async Task Snapmaker_DetailView_ShowsWhatThePhotoWillShow_WithoutMoving()
        {
            var server = new FakeSnapmaker();
            await using var connection = await Connected(server);

            var view = await connection.GetDetailViewAsync(Cancel);
            Assert.Empty(server.Moves);
            Assert.Equal(new Bounds2D(0, 0, 320, 350), view.Area);

            // At the edge as well, where the head cannot go further.
            foreach (var point in new Point2D[] { new(200, 100), new(320, 350), new(0, 0) })
            {
                var shown = Bounds2D.Of(view.Outline(point).Points);
                Assert.True(shown.Contains(point));
                var photo = (await connection.TakeDetailPhotoAsync(point, 3, Cancel)).Mapping.Visible(1024, 1280);
                Assert.Equal(photo.MinX, shown.MinX, 3);
                Assert.Equal(photo.MaxY, shown.MaxY, 3);
            }
        }

        [Fact]
        public async Task Snapmaker_ProbeArea_IsExactlyWhereItMeasures()
        {
            var server = new FakeSnapmaker();
            await using var connection = new SnapmakerConnection("snapmaker.test", Token, server);
            Assert.Null(connection.ProbeArea);
            await connection.ConnectAsync(Cancel);

            var area = connection.ProbeArea.Value;
            Assert.Equal(244.66, area.MaxX, 2);
            Assert.Equal(345, area.MaxY, 2);
            await connection.MeasureThicknessAsync(new Point2D(area.MaxX, area.MaxY), Cancel);
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => connection.MeasureThicknessAsync(new Point2D(area.MaxX + 0.1, 100), Cancel));
        }

        [Fact]
        public async Task Snapmaker_FailedDetailPhoto_StillRestoresTheOrigin()
        {
            var server = new FakeSnapmaker { PhotoFails = true };
            await using var connection = await Connected(server);
            await Assert.ThrowsAsync<MachineConnectionException>(() => connection.TakeDetailPhotoAsync(new Point2D(200, 100), 0, Cancel));
            Assert.Equal("code:G54", server.Moves.Last());
        }

        [Theory]
        [InlineData(0, "&z=290&")]
        [InlineData(20.2, "&z=310.2&")]
        public async Task Snapmaker_Photo_IsTakenHigherByTheMaterial(double thickness, string expected)
        {
            var server = new FakeSnapmaker();
            await using var connection = await Connected(server);

            await connection.TakePhotoAsync(thickness, Cancel);

            Assert.Contains(expected, server.PhotoQuery);
        }

        [Theory]
        [InlineData(-1)]
        [InlineData(60)]
        [InlineData(double.NaN)]
        public async Task Snapmaker_Photo_OutOfReach_NeverMoves(double thickness)
        {
            var server = new FakeSnapmaker();
            await using var connection = await Connected(server);

            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => connection.TakePhotoAsync(thickness, Cancel));

            Assert.Empty(server.Moves);
        }

        [Fact]
        public async Task Snapmaker_FailedPhoto_StillRestoresTheOrigin()
        {
            var server = new FakeSnapmaker { PhotoFails = true };
            await using var connection = await Connected(server);

            await Assert.ThrowsAsync<MachineConnectionException>(() => connection.TakePhotoAsync(0, Cancel));

            Assert.Equal("code:G54", server.Moves.Last());
        }

        [Theory]
        [InlineData(UploadMode.Store, new[] { "upload" })]
        [InlineData(UploadMode.Select, new[] { "prepare_print" })]
        [InlineData(UploadMode.Start, new[] { "prepare_print", "start_print" })]
        public async Task Snapmaker_Upload_StartsOnlyWhenAsked(UploadMode mode, string[] expected)
        {
            var server = new FakeSnapmaker();
            await using var connection = await Connected(server);

            await connection.UploadAsync(new JobFile("teil.nc", "G0 X1\n", Tool.Laser), mode, Cancel);

            Assert.Equal(expected, server.Log);
            if (mode == UploadMode.Select)
            {
                Assert.Matches(@"name=""type""\s+Laser", server.LastBody);
                Assert.Contains("name=\"file\"; filename=\"teil.nc\"", server.LastBody);
            }
        }

        [Fact]
        public void BedMapping_GoesBothWays()
        {
            var mapping = new BedMapping(
                new[] { new Point2D(363, 508), new Point2D(657, 501), new Point2D(665, 777), new Point2D(370, 782) },
                new[] { new Point2D(122, 228), new Point2D(222, 228), new Point2D(222, 128), new Point2D(122, 128) });

            var pixel = mapping.ToPixel(mapping.ToBed(new Point2D(512, 640)));

            Assert.Equal(512, pixel.X, 6);
            Assert.Equal(640, pixel.Y, 6);
        }

        [Fact]
        public void BedMapping_PointsOnALine_AreRefused()
        {
            var line = new[] { new Point2D(0, 0), new Point2D(1, 1), new Point2D(2, 2), new Point2D(3, 3) };
            Assert.Throws<ArgumentException>(() => new BedMapping(line, line));
        }

        private static async Task<MonitorState> WaitFor(MachineMonitor monitor, Func<MonitorState, bool> condition)
        {
            for (int i = 0; i < 500; i++)
            {
                var state = monitor.State;
                if (condition(state)) return state;
                await Task.Delay(10, Cancel);
            }
            throw new TimeoutException("Zuletzt: " + monitor.State);
        }

        private static MachineMonitor FastMonitor() => new(TimeSpan.FromMilliseconds(10), TimeSpan.FromMilliseconds(10));

        [Fact]
        public async Task Monitor_WaitsWhileBusy_StaysConnected_AndFreesOnStop()
        {
            var server = new FakeSnapmaker { Busy = true };
            var monitor = FastMonitor();
            Assert.False(monitor.IsActive);

            monitor.Start(new SnapmakerConnection("snapmaker.test", Token, server));
            var waiting = await WaitFor(monitor, s => s.Phase == MonitorPhase.Waiting);
            Assert.Contains("busy", waiting.Message);
            Assert.Null(monitor.Connection);

            server.Busy = false;
            var connected = await WaitFor(monitor, s => s.Phase == MonitorPhase.Connected);
            Assert.Equal(129.5, connected.Status.Position.Value.X);
            Assert.NotNull(monitor.Connection);

            await monitor.StopAsync();
            Assert.Equal(MonitorPhase.Disconnected, monitor.State.Phase);
            Assert.False(server.Session);
        }

        [Fact]
        public async Task Monitor_LostToAnotherProgram_WaitsAndComesBack()
        {
            var server = new FakeSnapmaker();
            var monitor = FastMonitor();
            monitor.Start(new SnapmakerConnection("snapmaker.test", Token, server));
            await WaitFor(monitor, s => s.Phase == MonitorPhase.Connected);

            server.Busy = true;
            server.Session = false;
            await WaitFor(monitor, s => s.Phase == MonitorPhase.Waiting);
            server.Busy = false;
            await WaitFor(monitor, s => s.Phase == MonitorPhase.Connected);

            await monitor.StopAsync();
        }

        [Fact]
        public async Task Monitor_ReportsTheQuestionOnTheTouchscreen()
        {
            var server = new FakeSnapmaker { Pending = 20 };
            var monitor = FastMonitor();
            monitor.Start(new SnapmakerConnection("snapmaker.test", null, server) { ConfirmPoll = TimeSpan.FromMilliseconds(10) });
            await WaitFor(monitor, s => s.Phase == MonitorPhase.Confirming);
            Assert.True(monitor.IsActive);
            Assert.Null(monitor.Connection);
            await WaitFor(monitor, s => s.Phase == MonitorPhase.Connected);
            await monitor.StopAsync();
            Assert.False(server.Session);
        }

        [Fact]
        public async Task Monitor_Refused_GivesUp_AndCanStartAgain()
        {
            var monitor = FastMonitor();
            monitor.Start(new SnapmakerConnection("snapmaker.test", Token, new FakeSnapmaker { ReturnedToken = "new", Refused = true }));
            var failed = await WaitFor(monitor, s => s.Phase == MonitorPhase.Failed);
            Assert.Contains("refused", failed.Message);
            Assert.False(monitor.IsActive);
            await monitor.StopAsync();

            monitor.Start(new SnapmakerConnection("snapmaker.test", Token, new FakeSnapmaker()));
            await WaitFor(monitor, s => s.Phase == MonitorPhase.Connected);
            await monitor.StopAsync();
        }

        [Fact]
        public async Task Profile_DirectSnapmaker_GoesBeforeOctoPrint()
        {
            var profile = new MachineProfile { OctoPrintUrl = "octopi.test" };
            await using var octoPrint = MachineConnections.Create(profile);
            await using var direct = MachineConnections.Create(profile with { SnapmakerUrl = "snapmaker.test", SnapmakerToken = Token });

            Assert.IsType<OctoPrintConnection>(octoPrint);
            Assert.IsType<SnapmakerConnection>(direct);
            Assert.False(MachineConnections.IsConfigured(new MachineProfile()));
        }

        private sealed class FakeOctoPrint : HttpMessageHandler
        {
            public readonly List<string> Log = new();
            public string State = "{\"state\":{\"text\":\"Printing\",\"flags\":{\"ready\":false}}}";

            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
            {
                Log.Add(request.RequestUri.AbsolutePath + " " + (request.Content == null ? "" : await request.Content.ReadAsStringAsync(cancel)));
                return Reply(HttpStatusCode.OK, request.RequestUri.AbsolutePath == "/api/version" ? "{\"text\":\"OctoPrint 1.10.2\"}" : State);
            }
        }

        [Fact]
        public async Task OctoPrint_ConnectsControlsAndReportsState()
        {
            var server = new FakeOctoPrint();
            await using var connection = new OctoPrintConnection("octopi.test", "", server);

            Assert.Equal("OctoPrint 1.10.2", (await connection.ConnectAsync(Cancel)).Name);
            Assert.Equal(MachineState.Running, (await connection.GetStatusAsync(Cancel)).State);
            server.Log.Clear();
            await connection.StartAsync(Cancel);
            await connection.PauseAsync(Cancel);
            await connection.ResumeAsync(Cancel);
            await connection.StopAsync(Cancel);

            Assert.Equal(new[]
            {
                "/api/job {\"command\":\"start\"}",
                "/api/job {\"command\":\"pause\",\"action\":\"pause\"}",
                "/api/job {\"command\":\"pause\",\"action\":\"resume\"}",
                "/api/job {\"command\":\"cancel\"}",
            }, server.Log);
        }
    }
}
