using PCBMiniFactory.Machine;
using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace PCBMiniFactory.Tests
{
    /// <summary>Prüft die Anbindung gegen einen nachgebildeten OctoPrint-Server, ohne Netzwerk.</summary>
    public class OctoPrintTests
    {
        private sealed class FakeServer : HttpMessageHandler
        {
            public readonly List<(HttpRequestMessage Request, string Body)> Requests = new();
            public Func<HttpRequestMessage, HttpResponseMessage> Respond = _ => Json(HttpStatusCode.OK, "{}");

            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                string body = request.Content == null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
                Requests.Add((request, body));
                return Respond(request);
            }
        }

        private static HttpResponseMessage Json(HttpStatusCode status, string json) =>
            new HttpResponseMessage(status) { Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json") };

        [Theory]
        [InlineData("octopi.local", "http://octopi.local/")]
        [InlineData("http://192.168.1.50:5000", "http://192.168.1.50:5000/")]
        [InlineData(" https://print.example/octo/ ", "https://print.example/octo/")]
        public void Url_IsNormalized(string input, string expected) =>
            Assert.Equal(expected, OctoPrintClient.NormalizeUrl(input).ToString());

        [Fact]
        public void MissingUrl_IsAClearError() =>
            Assert.Throws<OctoPrintException>(() => new OctoPrintClient("", "key"));

        [Fact]
        public async Task WithoutKey_NoKeyHeaderIsSent()
        {
            // sm2uploader liest den Schlüssel als Schalter für seine 3D-Nachbearbeitung; leer heißt: keiner.
            var server = new FakeServer { Respond = _ => Json(HttpStatusCode.OK, "{\"done\":true}") };
            using var client = new OctoPrintClient("docker:8844", " ", server);

            await client.UploadAsync("a.nc", "G0\n", select: false, print: false);

            Assert.False(server.Requests[0].Request.Headers.Contains("X-Api-Key"));
        }

        [Fact]
        public async Task Sm2uploader_StoredOnly_IsReportedAsNotOnPrinter()
        {
            var server = new FakeServer { Respond = _ => Json(HttpStatusCode.OK, "{\"done\": true, \"stored\": true}") };
            using var client = new OctoPrintClient("docker:8844", "", server);

            var result = await client.UploadAsync("laser.nc", "G0\n", select: true, print: true);

            Assert.True(result.NotOnPrinter);
            Assert.Equal("laser.gcode", result.Name);
            Assert.Matches(@"name=""mode""\s+print", server.Requests[0].Body);
        }

        [Theory]
        [InlineData("teil.gcode", "teil.gcode")]
        [InlineData("teil.nc", "teil.gcode")]
        [InlineData("teil_2_Fraesen.cnc", "teil_2_Fraesen.gcode")]
        public void UploadName_UsesAnExtensionOctoPrintAccepts(string name, string expected) =>
            Assert.Equal(expected, OctoPrintClient.UploadName(name));

        [Fact]
        public async Task Upload_PostsFileWithKey_AndStartsWhenAsked()
        {
            var server = new FakeServer { Respond = _ => Json(HttpStatusCode.Created, "{\"done\":true,\"files\":{\"local\":{\"name\":\"teil.gcode\",\"origin\":\"local\"}}}") };
            using var client = new OctoPrintClient("octopi.local", "ABC123", server);

            var stored = await client.UploadAsync("teil.nc", "G90\nG1 X1 Y2 S255\n", select: true, print: true);

            Assert.Equal("teil.gcode", stored.Name);
            Assert.False(stored.NotOnPrinter);
            var (request, body) = Assert.Single(server.Requests);
            Assert.Equal(HttpMethod.Post, request.Method);
            Assert.Equal("http://octopi.local/api/files/local", request.RequestUri.ToString());
            Assert.Equal("ABC123", Assert.Single(request.Headers.GetValues("X-Api-Key")));
            Assert.Contains("name=\"file\"; filename=\"teil.gcode\"", body);
            Assert.Contains("G90\nG1 X1 Y2 S255\n", body);
            Assert.Matches(@"name=""print""\s+true", body);
            Assert.Matches(@"name=""select""\s+true", body);
        }

        [Fact]
        public async Task Upload_WithoutStart_SendsPrintFalse()
        {
            var server = new FakeServer { Respond = _ => Json(HttpStatusCode.Created, "{}") };
            using var client = new OctoPrintClient("octopi.local", "k", server);

            await client.UploadAsync("a.gcode", "G0\n", select: false, print: false);

            Assert.Matches(@"name=""print""\s+false", server.Requests[0].Body);
            // sm2uploader: auf den Drucker legen, nicht nur bei sich ablegen.
            Assert.Matches(@"name=""mode""\s+upload", server.Requests[0].Body);
        }

        [Theory]
        [InlineData(HttpStatusCode.Forbidden, "API-Schlüssel")]
        [InlineData(HttpStatusCode.Conflict, "nicht verbunden")]
        [InlineData(HttpStatusCode.UnsupportedMediaType, "Dateityp")]
        public async Task Errors_GiveUnderstandableMessages(HttpStatusCode status, string expected)
        {
            var server = new FakeServer { Respond = _ => Json(status, "{\"error\":\"detail\"}") };
            using var client = new OctoPrintClient("octopi.local", "k", server);

            var ex = await Assert.ThrowsAsync<OctoPrintException>(() => client.UploadAsync("a.gcode", "G0\n", true, true));

            Assert.Contains(expected, ex.Message);
            Assert.Contains("detail", ex.Message);
        }

        [Fact]
        public async Task Version_AndPrinterState_AreRead()
        {
            var server = new FakeServer
            {
                Respond = r => r.RequestUri.AbsolutePath == "/api/version"
                    ? Json(HttpStatusCode.OK, "{\"api\":\"0.1\",\"server\":\"1.10.2\",\"text\":\"OctoPrint 1.10.2\"}")
                    : Json(HttpStatusCode.OK, "{\"state\":{\"text\":\"Operational\",\"flags\":{\"ready\":true,\"printing\":false}}}"),
            };
            using var client = new OctoPrintClient("octopi.local", "k", server);

            Assert.Equal("OctoPrint 1.10.2", await client.GetVersionAsync());
            Assert.Equal((true, "Operational"), await client.GetPrinterStateAsync());
        }

        [Fact]
        public async Task UploadOnlyServer_LikeSm2uploader_GivesUnknownState()
        {
            // sm2uploader beantwortet /api/printer mit seiner HTML-Seite.
            var server = new FakeServer
            {
                Respond = _ => new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("<!doctype html><html><title>sm2uploader</title></html>", System.Text.Encoding.UTF8, "text/html"),
                },
            };
            using var client = new OctoPrintClient("docker:8844", "k", server);

            var (ready, _) = await client.GetPrinterStateAsync();

            Assert.Null(ready);
        }

        [Fact]
        public async Task PrinterNotConnected_IsNotReady()
        {
            var server = new FakeServer { Respond = _ => Json(HttpStatusCode.Conflict, "{\"error\":\"Printer is not operational\"}") };
            using var client = new OctoPrintClient("octopi.local", "k", server);

            var (ready, _) = await client.GetPrinterStateAsync();

            Assert.False(ready);
        }

        [Fact]
        public void ProfileWithoutOctoPrint_StillLoads()
        {
            var loaded = MachineProfileStore.FromJson(MachineProfileStore.ToJson(MachineProfile.SnapmakerA350T with { OctoPrintUrl = "octopi.local", OctoPrintApiKey = "k" }));
            Assert.Equal("octopi.local", loaded.OctoPrintUrl);
            Assert.Equal("", MachineProfile.Default.OctoPrintUrl);
        }
    }
}
