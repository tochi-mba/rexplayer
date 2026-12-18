using System.Net;
using System.Text;
using System.Text.Json;
using Rex.Media.AppCore.Remote;
using Rex.Media.Library;
using Rex.Media.Net;
using Rex.Media.TestKit;

namespace Rex.Media.Tests.Remote;

public sealed class RemoteHubTests
{
    [Fact]
    [Capability("TOOL-04")]
    [Capability("SEC-04")]
    public async Task EndToEndPairingMirroringLibraryStreamingUploadAndRevocation()
    {
        var ct = TestContext.Current.CancellationToken;
        var tempDir = Path.Combine(Path.GetTempPath(), "rex-remote-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            var sharedRoot = Path.Combine(tempDir, "shared");
            var libDir = Path.Combine(tempDir, "Videos");
            var noCoverDir = Path.Combine(tempDir, "Music");
            var vttDir = Path.Combine(tempDir, "Clips");
            Directory.CreateDirectory(libDir);
            Directory.CreateDirectory(noCoverDir);
            Directory.CreateDirectory(vttDir);

            var videoPath = Path.Combine(libDir, "demo.mp4");
            var songPath = Path.Combine(noCoverDir, "track.mp3");
            var vttVideoPath = Path.Combine(vttDir, "clip.mp4");
            await File.WriteAllBytesAsync(videoPath, "VIDEO-BYTES-0123456789"u8.ToArray(), ct);
            await File.WriteAllBytesAsync(songPath, "AUDIO-BYTES"u8.ToArray(), ct);
            await File.WriteAllBytesAsync(vttVideoPath, "VIDEO2"u8.ToArray(), ct);
            await File.WriteAllTextAsync(Path.Combine(libDir, "demo.srt"), "1\n00:00:01,000 --> 00:00:03,000\nHello World\n", ct);
            await File.WriteAllTextAsync(Path.Combine(vttDir, "clip.vtt"), "WEBVTT\n\n00:00:01.000 --> 00:00:02.000\nHi\n", ct);
            await File.WriteAllBytesAsync(Path.Combine(libDir, "cover.jpg"), [0xFF, 0xD8, 0xFF, 0xD9], ct);

            var store = RexStore.InMemory();
            var lib = new MediaLibrary(store);
            lib.AddFolder(libDir);
            lib.AddFolder(noCoverDir);
            lib.AddFolder(vttDir);
            lib.Scan(libDir, [new LibraryFile(videoPath, 22, DateTime.UtcNow)], _ => LibraryKind.Video);
            lib.Scan(noCoverDir, [new LibraryFile(songPath, 11, DateTime.UtcNow)], _ => LibraryKind.Music);
            lib.Scan(vttDir, [new LibraryFile(vttVideoPath, 6, DateTime.UtcNow)], _ => LibraryKind.Video);

            var receivedCommands = new List<CompanionCommand>();
            var uploadedItems = new List<string>();
            var refreshCount = 0;

            using var portBlocker = new LanDiscoveryResponder(0, () => new LanAnnouncement(1, "Other", 1, "0"));
            using var hub = new RemoteHub(
                "TestHost",
                "0.36.0",
                sharedRoot,
                store,
                () => lib,
                (cmd, _) =>
                {
                    receivedCommands.Add(cmd);
                    return Task.FromResult(cmd.Action == "fail" ? (false, "Boom") : (true, (string?)null));
                },
                (media, playOn) => uploadedItems.Add($"{media.ItemId}:{playOn}"),
                () => refreshCount++);

            Assert.False(hub.IsRunning);
            Assert.Empty(hub.LanUrl);
            Assert.Equal(0, hub.DiscoveryPort);

            // Start while UDP discovery port is already occupied to exercise SocketException fallback.
            hub.Start(httpPort: 0, interfaceIp: "127.0.0.1", udpDiscoveryPort: portBlocker.LocalPort, bindLoopbackOnly: true);
            hub.Start(httpPort: 0, bindLoopbackOnly: true); // idempotent when already running
            Assert.True(hub.IsRunning);
            Assert.True(hub.Port > 0);
            Assert.Equal(0, hub.DiscoveryPort);
            Assert.NotEmpty(hub.LanUrl);
            Assert.NotEmpty(hub.QrUrl);
            Assert.NotNull(hub.QrMatrix);
            _ = hub.Interfaces;
            hub.RefreshInterfaces("127.0.0.1");
            hub.SelectInterface(hub.Interfaces.FirstOrDefault()?.Address.ToString());
            Assert.StartsWith("http://", hub.LanUrl, StringComparison.Ordinal);
            hub.SelectInterface(null);
            _ = hub.RegeneratePin();

            hub.OutputTarget = " ";
            Assert.Equal("desktop", hub.OutputTarget);
            hub.OutputTarget = "tv";
            Assert.Equal("tv", hub.OutputTarget);
            Assert.True(refreshCount > 0);

            // Exercise MediaRegistry helpers directly.
            Assert.Equal(Path.GetFullPath(sharedRoot), hub.Media.SharedRoot);
            Assert.Null(hub.Media.Resolve(null));
            Assert.Null(hub.Media.FindIdForPath(null));
            Assert.Null(MediaRegistry.FindArtworkPath(string.Empty));
            Assert.Null(MediaRegistry.FindArtworkPath(songPath));
            Assert.Null(MediaRegistry.ReadWebVttSubtitles(songPath));
            var vttDirect = MediaRegistry.ReadWebVttSubtitles(vttVideoPath);
            Assert.Contains("WEBVTT", vttDirect, StringComparison.Ordinal);
            Assert.Equal("fallback", MediaRegistry.SanitizeSegment("!!!", "fallback"));

            using var http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{hub.Port}") };

            var unauth = await http.GetAsync("/api/v1/state", ct);
            Assert.Equal(HttpStatusCode.Unauthorized, unauth.StatusCode);

            var infoJson = await http.GetStringAsync("/api/v1/info", ct);
            Assert.Contains("TestHost", infoJson, StringComparison.Ordinal);

            var html = await http.GetAsync($"/?token={hub.Auth.QrToken}", ct);
            Assert.Equal(HttpStatusCode.OK, html.StatusCode);
            Assert.Contains("rexplayer", await html.Content.ReadAsStringAsync(ct), StringComparison.OrdinalIgnoreCase);

            var css = await http.GetAsync("/remote.css", ct);
            var js = await http.GetAsync("/remote.js", ct);
            var manifest = await http.GetAsync("/manifest.webmanifest", ct);
            var icon = await http.GetAsync("/icon.svg", ct);
            Assert.Equal(HttpStatusCode.OK, css.StatusCode);
            Assert.Equal(HttpStatusCode.OK, js.StatusCode);
            Assert.Equal(HttpStatusCode.OK, manifest.StatusCode);
            Assert.Equal(HttpStatusCode.OK, icon.StatusCode);

            // Pair error paths + valid QR & PIN pairing.
            var nonJsonPair = await http.PostAsync("/api/v1/pair", new StringContent("{}", Encoding.UTF8, "text/plain"), ct);
            Assert.Equal(HttpStatusCode.Forbidden, nonJsonPair.StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, (await http.PostAsync("/api/v1/pair", new StringContent("{bad", Encoding.UTF8, "application/json"), ct)).StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, (await http.PostAsync("/api/v1/pair", new StringContent("null", Encoding.UTF8, "application/json"), ct)).StatusCode);

            var qrPairJson = JsonSerializer.Serialize(new PairRequest(null, hub.Auth.QrToken, "Pixel", "phone"), CompanionJson.Default.PairRequest);
            var qrPairResp = await http.PostAsync("/api/v1/pair", new StringContent(qrPairJson, Encoding.UTF8, "application/json"), ct);
            Assert.Equal(HttpStatusCode.OK, qrPairResp.StatusCode);
            var qrPairResult = JsonSerializer.Deserialize(await qrPairResp.Content.ReadAsStringAsync(ct), CompanionJson.Default.PairResponse)!;

            // Existing token passed to /pair returns existing device cleanly.
            var rePairJson = JsonSerializer.Serialize(new PairRequest(null, qrPairResult.Token, "Pixel", "phone"), CompanionJson.Default.PairRequest);
            Assert.Equal(HttpStatusCode.OK, (await http.PostAsync("/api/v1/pair", new StringContent(rePairJson, Encoding.UTF8, "application/json"), ct)).StatusCode);

            // GET /?token=<deviceToken> sets cookie for existing device.
            Assert.Equal(HttpStatusCode.OK, (await http.GetAsync($"/?token={qrPairResult.Token}", ct)).StatusCode);

            var pairJson = JsonSerializer.Serialize(new PairRequest(hub.Auth.Pin, null, "Fire Stick", "tv"), CompanionJson.Default.PairRequest);
            var pairResp = await http.PostAsync("/api/v1/pair", new StringContent(pairJson, Encoding.UTF8, "application/json"), ct);
            Assert.Equal(HttpStatusCode.OK, pairResp.StatusCode);
            var pairResult = JsonSerializer.Deserialize(await pairResp.Content.ReadAsStringAsync(ct), CompanionJson.Default.PairResponse)!;

            // Bad PIN brute force -> 401 then 429 rate-limited.
            var badPinJson = JsonSerializer.Serialize(new PairRequest("000000", null, "Attacker", "phone"), CompanionJson.Default.PairRequest);
            for (var i = 0; i < 5; i++)
            {
                Assert.Equal(HttpStatusCode.Unauthorized, (await http.PostAsync("/api/v1/pair", new StringContent(badPinJson, Encoding.UTF8, "application/json"), ct)).StatusCode);
            }

            Assert.Equal(HttpStatusCode.TooManyRequests, (await http.PostAsync("/api/v1/pair", new StringContent(badPinJson, Encoding.UTF8, "application/json"), ct)).StatusCode);

            http.DefaultRequestHeaders.Authorization = new("Bearer", pairResult.Token);

            var itemId = MediaRegistry.ItemIdFor(Path.GetFullPath(videoPath));
            var songId = MediaRegistry.ItemIdFor(Path.GetFullPath(songPath));
            hub.PublishState(new CompanionState
            {
                HostName = "TestHost",
                AppVersion = "0.36.0",
                ActiveSurface = "library",
                LibraryView = "Videos",
                OutputTarget = "tv",
                Playback = new CompanionPlayback
                {
                    State = "Playing",
                    ItemId = itemId,
                    Title = "demo",
                    StreamUrl = $"/api/v1/media/{itemId}",
                    SubtitleUrl = $"/api/v1/subtitles/{itemId}",
                    ArtworkUrl = $"/api/v1/artwork/{itemId}",
                },
                Queue = [new CompanionQueueItem(0, itemId, "demo", "Artist", "Video", 120, true, "TestHost", $"/api/v1/media/{itemId}")],
            });

            var stateText = await http.GetStringAsync("/api/v1/state", ct);
            Assert.Contains("demo", stateText, StringComparison.Ordinal);

            Assert.Contains(itemId, await http.GetStringAsync("/api/v1/library?view=Videos&q=demo", ct), StringComparison.Ordinal);
            Assert.Contains(songId, await http.GetStringAsync("/api/v1/library?view=Songs", ct), StringComparison.Ordinal);
            _ = await http.GetStringAsync("/api/v1/library?view=Pictures", ct);
            _ = await http.GetStringAsync("/api/v1/library?view=All", ct);

            // Range media streaming, subtitles SRT->WebVTT conversion, artwork, and 404 misses.
            var rangeReq = new HttpRequestMessage(HttpMethod.Get, $"/api/v1/media/{itemId}");
            rangeReq.Headers.TryAddWithoutValidation("Range", "bytes=0-4");
            var mediaRange = await http.SendAsync(rangeReq, ct);
            Assert.Equal(HttpStatusCode.PartialContent, mediaRange.StatusCode);
            Assert.Equal("VIDEO", await mediaRange.Content.ReadAsStringAsync(ct));

            var vtt = await http.GetStringAsync($"/api/v1/subtitles/{itemId}", ct);
            Assert.StartsWith("WEBVTT", vtt, StringComparison.Ordinal);
            Assert.Contains("00:00:01.000 --> 00:00:03.000", vtt, StringComparison.Ordinal);

            Assert.Equal(HttpStatusCode.OK, (await http.GetAsync($"/api/v1/artwork/{itemId}", ct)).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await http.GetAsync("/api/v1/media/missing", ct)).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await http.GetAsync("/api/v1/subtitles/missing", ct)).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await http.GetAsync($"/api/v1/subtitles/{songId}", ct)).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await http.GetAsync("/api/v1/artwork/missing", ct)).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await http.GetAsync("/api/v1/nope", ct)).StatusCode);

            // Phone folder sync (twice + Shared=false) and validation failures.
            Assert.Equal(HttpStatusCode.BadRequest, (await http.PostAsync("/api/v1/devices/folders", new StringContent("{bad", Encoding.UTF8, "application/json"), ct)).StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, (await http.PostAsync("/api/v1/devices/folders", new StringContent("null", Encoding.UTF8, "application/json"), ct)).StatusCode);

            var folderSync = new PhoneFolderSyncRequest(
                pairResult.DeviceId,
                "Phone",
                [
                    new PhoneFolderEntry("dcim", "Camera Roll", true, [new PhoneFileEntry("f1", "clip.mp4", "Video", 123, "video/mp4", null)]),
                    new PhoneFolderEntry("priv", "Private", false, []),
                ]);
            Assert.Equal(HttpStatusCode.OK, (await http.PostAsync("/api/v1/devices/folders", new StringContent(JsonSerializer.Serialize(folderSync, CompanionJson.Default.PhoneFolderSyncRequest), Encoding.UTF8, "application/json"), ct)).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await http.PostAsync("/api/v1/devices/folders", new StringContent(JsonSerializer.Serialize(folderSync, CompanionJson.Default.PhoneFolderSyncRequest), Encoding.UTF8, "application/json"), ct)).StatusCode);

            // Phone upload error + valid video + valid photo + browse across Pictures/Songs/All.
            var emptyUpload = await http.PostAsync("/api/v1/phone/upload", new ByteArrayContent([]), ct);
            Assert.Equal(HttpStatusCode.BadRequest, emptyUpload.StatusCode);

            var badExtMsg = new HttpRequestMessage(HttpMethod.Post, "/api/v1/phone/upload")
            {
                Content = new ByteArrayContent("BADEXE"u8.ToArray()),
            };
            badExtMsg.Headers.Add("X-Rex-Filename", "malware.exe");
            Assert.Equal(HttpStatusCode.BadRequest, (await http.SendAsync(badExtMsg, ct)).StatusCode);

            var uploadMsg = new HttpRequestMessage(HttpMethod.Post, "/api/v1/phone/upload")
            {
                Content = new ByteArrayContent("PHONE-CLIP-DATA"u8.ToArray()),
            };
            uploadMsg.Headers.Add("X-Rex-Filename", "clip.mp4");
            uploadMsg.Headers.Add("X-Rex-Folder-Id", "dcim");
            uploadMsg.Headers.Add("X-Rex-Folder-Name", "Camera Roll");
            uploadMsg.Headers.Add("X-Rex-Play-On", "tv");
            var upResp = await http.SendAsync(uploadMsg, ct);
            Assert.Equal(HttpStatusCode.OK, upResp.StatusCode);
            var upBody = JsonSerializer.Deserialize(await upResp.Content.ReadAsStringAsync(ct), CompanionJson.Default.UploadReply)!;
            Assert.Contains(upBody.ItemId, await http.GetStringAsync("/api/v1/library?view=Videos", ct), StringComparison.Ordinal);
            Assert.Single(uploadedItems);

            // Direct RemoteRouter call with in-memory Body covers non-streaming upload delegate fallback + CORS rejection.
            var directRouterResp = await hub.Router.HandleAsync(new HttpRequestData
            {
                Method = "POST",
                RawTarget = "/api/v1/phone/upload",
                Path = "/api/v1/phone/upload",
                Query = new Dictionary<string, string>(),
                Headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["Authorization"] = $"Bearer {pairResult.Token}",
                    ["X-Rex-Filename"] = "photo.jpg",
                },
                Body = [1, 2, 3],
                RemoteAddress = IPAddress.Loopback,
            }, ct);
            Assert.Equal(200, directRouterResp.StatusCode);
            Assert.Contains("photo", await http.GetStringAsync("/api/v1/library?view=Pictures", ct), StringComparison.Ordinal);

            var audioMsg = new HttpRequestMessage(HttpMethod.Post, "/api/v1/phone/upload")
            {
                Content = new ByteArrayContent("MP3-DATA"u8.ToArray()),
            };
            audioMsg.Headers.Add("X-Rex-Filename", "voice.mp3");
            Assert.Equal(HttpStatusCode.OK, (await http.SendAsync(audioMsg, ct)).StatusCode);
            Assert.Contains("voice", await http.GetStringAsync("/api/v1/library?view=Songs", ct), StringComparison.Ordinal);
            Assert.Contains("voice", await http.GetStringAsync("/api/v1/library?view=All", ct), StringComparison.Ordinal);

            // Command validation, cross-origin rejection, and failure return.
            var crossOriginCmd = new HttpRequestMessage(HttpMethod.Post, "/api/v1/command")
            {
                Content = new StringContent("{\"action\":\"play-pause\"}", Encoding.UTF8, "application/json"),
            };
            crossOriginCmd.Headers.Add("Origin", "http://evil.invalid");
            Assert.Equal(HttpStatusCode.Forbidden, (await http.SendAsync(crossOriginCmd, ct)).StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, (await http.PostAsync("/api/v1/command", new StringContent("{bad", Encoding.UTF8, "application/json"), ct)).StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, (await http.PostAsync("/api/v1/command", new StringContent("{\"action\":\"\"}", Encoding.UTF8, "application/json"), ct)).StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, (await http.PostAsync("/api/v1/command", new StringContent("{\"action\":\"fail\"}", Encoding.UTF8, "application/json"), ct)).StatusCode);

            var cmdJson = JsonSerializer.Serialize(new CompanionCommand { Action = "play-pause" }, CompanionJson.Default.CompanionCommand);
            Assert.Equal(HttpStatusCode.OK, (await http.PostAsync("/api/v1/command", new StringContent(cmdJson, Encoding.UTF8, "application/json"), ct)).StatusCode);

            // SSE stream + heartbeat ping + PublishState broadcast + device revocation via HTTP POST /api/v1/devices/revoke.
            var sseRouter = new SseEventHub(hub.Events.Latest);
            var fastContext = new RemoteRouterContext
            {
                Auth = hub.Auth,
                Media = hub.Media,
                Events = sseRouter,
                HostName = "TestHost",
                AppVersion = "0.36.0",
                GetLibrary = () => lib,
                OnCommand = (_, _) => Task.FromResult((true, (string?)null)),
                OnDevicesChanged = () => { },
                OnPhoneUploaded = (_, _) => { },
                SseHeartbeat = TimeSpan.FromMilliseconds(40),
            };
            var routerInstance = new RemoteRouter(fastContext);
            using var sseHttp = new LocalHttpServer(IPAddress.Loopback, 0, routerInstance.HandleAsync);
            using var sseClient = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{sseHttp.Port}") };
            sseClient.DefaultRequestHeaders.Authorization = new("Bearer", pairResult.Token);

            using var sseResponse = await sseClient.GetAsync("/api/v1/events", HttpCompletionOption.ResponseHeadersRead, ct);
            await using var sseStream = await sseResponse.Content.ReadAsStreamAsync(ct);
            using var sseReader = new StreamReader(sseStream, Encoding.UTF8);

            var initialData = await ReadUntilEventAsync(sseReader, "state", ct);
            Assert.Contains("TestHost", initialData, StringComparison.Ordinal);
            Assert.Equal(1, sseRouter.ConnectedCount);
            Assert.True(sseRouter.IsDeviceConnected(pairResult.DeviceId));

            // Heartbeat ping fires after 40ms, then state update pushes live to active subscriber.
            _ = await ReadUntilEventAsync(sseReader, "ping", ct);
            sseRouter.PublishState(hub.Events.Latest with { LibraryView = "Songs" });
            var updatedPush = await ReadUntilEventAsync(sseReader, "state", ct);
            Assert.Contains("Songs", updatedPush, StringComparison.Ordinal);
            sseRouter.BroadcastEvent("play_on_tv", "{\"title\":\"PingTest\"}");
            var tvPush = await ReadUntilEventAsync(sseReader, "play_on_tv", ct);
            Assert.Contains("PingTest", tvPush, StringComparison.Ordinal);

            // Second active SSE subscriber paired with a distinct device receives bye when CloseAll runs.
            var sseDev2 = hub.Auth.TryPairWithQrToken(hub.Auth.QrToken, "Tablet", "phone")!;
            using var sseClient2 = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{sseHttp.Port}") };
            sseClient2.DefaultRequestHeaders.Authorization = new("Bearer", sseDev2.Value.PlainToken);
            using var sseResp2 = await sseClient2.GetAsync("/api/v1/events", HttpCompletionOption.ResponseHeadersRead, ct);
            await using var sseStream2 = await sseResp2.Content.ReadAsStreamAsync(ct);
            using var sseReader2 = new StreamReader(sseStream2, Encoding.UTF8);
            _ = await ReadUntilEventAsync(sseReader2, "state", ct);

            // Revoke via HTTP endpoint and confirm SSE sends bye and closes cleanly.
            Assert.Equal(HttpStatusCode.BadRequest, (await http.PostAsync("/api/v1/devices/revoke", new StringContent("{bad", Encoding.UTF8, "application/json"), ct)).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await http.PostAsync("/api/v1/devices/revoke", new StringContent("{\"deviceId\":\"missing\"}", Encoding.UTF8, "application/json"), ct)).StatusCode);

            var revokeBody = JsonSerializer.Serialize(new RevokeDeviceRequest(qrPairResult.DeviceId), CompanionJson.Default.RevokeDeviceRequest);
            Assert.Equal(HttpStatusCode.OK, (await http.PostAsync("/api/v1/devices/revoke", new StringContent(revokeBody, Encoding.UTF8, "application/json"), ct)).StatusCode);

            sseRouter.NotifyDeviceRevoked(pairResult.DeviceId);
            var byePayload = await ReadUntilEventAsync(sseReader, "bye", ct);
            Assert.Contains("revoked", byePayload, StringComparison.Ordinal);
            sseRouter.CloseAll();
            var stoppedPayload = await ReadUntilEventAsync(sseReader2, "bye", ct);
            Assert.Contains("stopped", stoppedPayload, StringComparison.Ordinal);
            using var closedMs = new MemoryStream();
            await sseRouter.StreamClientAsync(new SseWriter(closedMs), null, TimeSpan.FromSeconds(1), ct);

            // Verify devices list, play_on_tv, second RemoteHub loading persisted store with active UDP discovery, and idempotent Stop.
            var devicesJson = await http.GetStringAsync("/api/v1/devices", ct);
            Assert.Contains("Fire Stick", devicesJson, StringComparison.Ordinal);
            hub.NotifyPlayOnTv(new CompanionPlayback { ItemId = itemId, Title = "demo", StreamUrl = $"/api/v1/media/{itemId}" });
            Assert.True(hub.RevokeDevice(pairResult.DeviceId));
            Assert.Equal(HttpStatusCode.Unauthorized, (await http.GetAsync("/api/v1/state", ct)).StatusCode);

            // Persist a device and verify reloading RemoteHub from RexStore works with UDP discovery.
            var reAdded = hub.Auth.TryPairWithQrToken(hub.Auth.QrToken, "Second", "phone");
            Assert.NotNull(reAdded);
            Assert.True(hub.RevokeDevice(reAdded.Value.Device.Id));

            using var hubReloaded = new RemoteHub(
                " ",
                " ",
                sharedRoot,
                store,
                () => null,
                (_, _) => Task.FromResult((true, (string?)null)),
                (_, _) => { });
            hubReloaded.Start(httpPort: 0, udpDiscoveryPort: 0, bindLoopbackOnly: true);
            Assert.True(hubReloaded.DiscoveryPort > 0);
            var announcements = await LanDiscoveryResponder.ProbeAsync(
                new IPEndPoint(IPAddress.Loopback, hubReloaded.DiscoveryPort),
                TimeSpan.FromMilliseconds(350),
                ct);
            Assert.Single(announcements);
            hubReloaded.Stop();

            hub.Stop();
            hub.Stop();
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    private static async Task<string> ReadUntilEventAsync(StreamReader reader, string targetEvent, CancellationToken ct)
    {
        var currentEvent = string.Empty;
        while (true)
        {
            var line = await reader.ReadLineAsync(ct);
            Assert.NotNull(line);
            if (line.StartsWith("event:", StringComparison.Ordinal))
            {
                currentEvent = line[6..].Trim();
            }
            else if (line.StartsWith("data:", StringComparison.Ordinal) && currentEvent == targetEvent)
            {
                return line[5..].Trim();
            }
        }
    }
}
