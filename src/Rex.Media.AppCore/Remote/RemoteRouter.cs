using System.Globalization;
using System.Text.Json;
using Rex.Media.Library;
using Rex.Media.Net;
using Rex.Media.Subtitles;

namespace Rex.Media.AppCore.Remote;

/// <summary>Dependencies supplied to <see cref="RemoteRouter"/> for handling HTTP requests purely or live.</summary>
public sealed record RemoteRouterContext
{
    public required PairingAuth Auth { get; init; }
    public required MediaRegistry Media { get; init; }
    public required SseEventHub Events { get; init; }
    public required string HostName { get; init; }
    public required string AppVersion { get; init; }
    public required Func<MediaLibrary?> GetLibrary { get; init; }
    public required Func<CompanionCommand, PairedDeviceRecord?, Task<(bool Ok, string? Error)>> OnCommand { get; init; }
    public required Action OnDevicesChanged { get; init; }
    public required Action<RegisteredMedia, string> OnPhoneUploaded { get; init; }
    public TimeSpan SseHeartbeat { get; init; } = TimeSpan.FromSeconds(3);
}

/// <summary>Routes HTTP requests for the Fire TV app, Phone QR remote, media streaming, and folder sharing.</summary>
public sealed class RemoteRouter
{
    private readonly RemoteRouterContext _ctx;

    public RemoteRouter(RemoteRouterContext context)
    {
        _ctx = context ?? throw new ArgumentNullException(nameof(context));
    }

    public static bool IsStreamingUploadPath(string path) =>
        path.Equals("/api/v1/phone/upload", StringComparison.Ordinal);

    public async Task<HttpResponseData> HandleAsync(HttpRequestData request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (request.Method == "GET" && TryStaticAsset(request.Path, out var mime, out var resourceName))
        {
            string? setCookie = null;
            if (request.Path == "/"
                && request.Query.TryGetValue("token", out var qToken)
                && _ctx.Auth.TryVerifyToken(qToken, out var qDevice, out var isQr))
            {
                if (isQr && qDevice is null)
                {
                    var paired = _ctx.Auth.TryPairWithQrToken(qToken, "Phone", "phone");
                    if (paired is { } p)
                    {
                        setCookie = PairingAuth.FormatSessionCookie(p.PlainToken);
                        _ctx.OnDevicesChanged();
                    }
                }
                else
                {
                    setCookie = PairingAuth.FormatSessionCookie(qToken);
                }
            }

            var bytes = LoadEmbeddedAsset(resourceName);
            return HttpResponseData.Bytes(200, mime, bytes, setCookie, "no-cache");
        }

        if (request.Method == "GET" && request.Path == "/api/v1/info")
        {
            var info = new CompanionInfoResponse(1, _ctx.HostName, _ctx.AppVersion, RequiresPairing: true);
            return HttpResponseData.Json(200, JsonSerializer.Serialize(info, CompanionJson.Default.CompanionInfoResponse));
        }

        if (request.Method == "POST" && request.Path == "/api/v1/pair")
        {
            return HandlePair(request);
        }

        if (!_ctx.Auth.IsAuthorized(request.Headers, request.Query, out var callerDevice, out _))
        {
            return HttpResponseData.Json(401, "{\"error\":\"Authentication required.\"}");
        }

        if (request.Method == "POST")
        {
            request.Headers.TryGetValue("Content-Type", out var contentType);
            request.Headers.TryGetValue("Origin", out var origin);
            request.Headers.TryGetValue("Host", out var host);
            if (!HttpWire.IsSameOriginPost(request.Method, contentType, origin, host, requireJson: !IsStreamingUploadPath(request.Path)))
            {
                return HttpResponseData.Json(403, "{\"error\":\"Cross-origin or non-JSON POST rejected.\"}");
            }
        }

        return (request.Method, request.Path) switch
        {
            ("GET", "/api/v1/state") => HttpResponseData.Json(200, JsonSerializer.Serialize(_ctx.Events.Latest, CompanionJson.Default.CompanionState)),
            ("GET", "/api/v1/events") => HttpResponseData.Sse((writer, ct) => _ctx.Events.StreamClientAsync(writer, callerDevice?.Id, _ctx.SseHeartbeat, ct)),
            ("POST", "/api/v1/command") => await HandleCommandAsync(request, callerDevice).ConfigureAwait(false),
            ("GET", "/api/v1/library") => HandleLibrary(request),
            ("GET", "/api/v1/devices") => HandleGetDevices(),
            ("POST", "/api/v1/devices/revoke") => HandleRevokeDevice(request),
            ("POST", "/api/v1/devices/folders") => HandlePhoneFolders(request, callerDevice),
            ("POST", "/api/v1/phone/upload") => await HandlePhoneUploadAsync(request, callerDevice, cancellationToken).ConfigureAwait(false),
            ("GET" or "HEAD", _) when request.Path.StartsWith("/api/v1/media/", StringComparison.Ordinal) => HandleMediaStream(request),
            ("GET", _) when request.Path.StartsWith("/api/v1/subtitles/", StringComparison.Ordinal) => HandleSubtitles(request),
            ("GET", _) when request.Path.StartsWith("/api/v1/artwork/", StringComparison.Ordinal) => HandleArtwork(request),
            _ => HttpResponseData.Json(404, "{\"error\":\"Not found.\"}"),
        };
    }

    private HttpResponseData HandlePair(HttpRequestData request)
    {
        request.Headers.TryGetValue("Content-Type", out var contentType);
        request.Headers.TryGetValue("Origin", out var origin);
        request.Headers.TryGetValue("Host", out var host);
        if (!HttpWire.IsSameOriginPost(request.Method, contentType, origin, host, requireJson: true))
        {
            return HttpResponseData.Json(403, "{\"error\":\"Forbidden.\"}");
        }

        PairRequest? body;
        try
        {
            body = JsonSerializer.Deserialize(request.Body, CompanionJson.Default.PairRequest);
        }
        catch (JsonException)
        {
            return HttpResponseData.Json(400, "{\"error\":\"Expected valid JSON.\"}");
        }

        if (body is null)
        {
            return HttpResponseData.Json(400, "{\"error\":\"Empty pairing payload.\"}");
        }

        var deviceName = body.DeviceName ?? "Device";
        var deviceKind = body.DeviceKind ?? "phone";

        if (!string.IsNullOrWhiteSpace(body.Token) && _ctx.Auth.TryVerifyToken(body.Token, out var existing, out var isQr))
        {
            if (existing is not null)
            {
                var reply = new PairResponse(true, existing.Id, existing.Name, existing.Kind, body.Token.Trim(), _ctx.HostName);
                return HttpResponseData.Json(200, JsonSerializer.Serialize(reply, CompanionJson.Default.PairResponse), PairingAuth.FormatSessionCookie(body.Token.Trim()));
            }

            if (isQr && _ctx.Auth.TryPairWithQrToken(body.Token, deviceName, deviceKind) is { } qrPaired)
            {
                _ctx.OnDevicesChanged();
                var reply = new PairResponse(true, qrPaired.Device.Id, qrPaired.Device.Name, qrPaired.Device.Kind, qrPaired.PlainToken, _ctx.HostName);
                return HttpResponseData.Json(200, JsonSerializer.Serialize(reply, CompanionJson.Default.PairResponse), PairingAuth.FormatSessionCookie(qrPaired.PlainToken));
            }
        }

        var (outcome, device, plainToken) = _ctx.Auth.TryPairWithPin(request.RemoteAddress, body.Pin, deviceName, deviceKind);
        if (outcome == PairAttemptOutcome.RateLimited)
        {
            return HttpResponseData.Json(429, "{\"error\":\"Too many pairing attempts. Wait 30 seconds before trying again.\"}");
        }

        if (outcome != PairAttemptOutcome.Accepted || device is null || plainToken is null)
        {
            return HttpResponseData.Json(401, "{\"error\":\"Invalid pairing code.\"}");
        }

        _ctx.OnDevicesChanged();
        var okReply = new PairResponse(true, device.Id, device.Name, device.Kind, plainToken, _ctx.HostName);
        return HttpResponseData.Json(
            200,
            JsonSerializer.Serialize(okReply, CompanionJson.Default.PairResponse),
            PairingAuth.FormatSessionCookie(plainToken));
    }

    private async Task<HttpResponseData> HandleCommandAsync(HttpRequestData request, PairedDeviceRecord? caller)
    {
        CompanionCommand? cmd;
        try
        {
            cmd = JsonSerializer.Deserialize(request.Body, CompanionJson.Default.CompanionCommand);
        }
        catch (JsonException)
        {
            return HttpResponseData.Json(400, "{\"error\":\"Invalid command JSON.\"}");
        }

        if (cmd is null || string.IsNullOrWhiteSpace(cmd.Action))
        {
            return HttpResponseData.Json(400, "{\"error\":\"Missing command action.\"}");
        }

        var (ok, error) = await _ctx.OnCommand(cmd, caller).ConfigureAwait(false);
        return ok
            ? HttpResponseData.Json(200, "{\"ok\":true}")
            : HttpResponseData.Json(400, JsonSerializer.Serialize(new RevokeDeviceRequest(error ?? "Command failed."), CompanionJson.Default.RevokeDeviceRequest).Replace("\"deviceId\":", "\"error\":", StringComparison.Ordinal));
    }

    private HttpResponseData HandleLibrary(HttpRequestData request)
    {
        var view = request.Query.GetValueOrDefault("view") ?? "All";
        var folderFilter = request.Query.GetValueOrDefault("folder");
        var deviceFilter = request.Query.GetValueOrDefault("device");
        var search = (request.Query.GetValueOrDefault("q") ?? string.Empty).Trim();
        var offset = int.TryParse(request.Query.GetValueOrDefault("offset"), NumberStyles.None, CultureInfo.InvariantCulture, out var o) ? o : 0;
        var limit = int.TryParse(request.Query.GetValueOrDefault("limit"), NumberStyles.None, CultureInfo.InvariantCulture, out var l) ? Math.Clamp(l, 1, 200) : 100;

        var folders = new List<CompanionFolder>();
        var items = new List<CompanionLibraryItem>();
        var playingPath = _ctx.Events.Latest.Playback.ItemId;

        if (_ctx.GetLibrary() is { } library)
        {
            var entries = library.Entries;
            foreach (var f in library.Folders)
            {
                var fid = MediaRegistry.FolderIdFor(MediaRegistry.DesktopDeviceId, f);
                var count = entries.Count(e => MediaLibrary.Holds(f, e.Path));
                folders.Add(new CompanionFolder(fid, Path.GetFileName(f.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)), MediaRegistry.DesktopDeviceId, _ctx.HostName, "desktop", count, Synced: true, ReadOnly: true));
            }

            foreach (var entry in entries)
            {
                var matchedFolder = library.Folders.FirstOrDefault(f => MediaLibrary.Holds(f, entry.Path)) ?? Path.GetDirectoryName(entry.Path) ?? entry.Path;
                var fid = MediaRegistry.FolderIdFor(MediaRegistry.DesktopDeviceId, matchedFolder);
                var itemId = _ctx.Media.FindIdForPath(entry.Path) ?? _ctx.Media.RegisterLocalFile(entry.Path, entry.Title, entry.Artist, entry.Album, entry.Kind.ToString(), entry.Duration?.TotalSeconds, fid, _ctx.HostName, entry.Size);
                if (!MatchesView(entry, view))
                {
                    continue;
                }

                var subtitle = entry.Kind == LibraryKind.Music
                    ? string.Join(" · ", new[] { entry.Artist, entry.Album }.Where(s => !string.IsNullOrWhiteSpace(s)))
                    : Path.GetFileName(matchedFolder);
                items.Add(new CompanionLibraryItem(
                    itemId,
                    entry.Title,
                    subtitle,
                    entry.Artist,
                    entry.Album,
                    entry.Kind.ToString(),
                    entry.Duration?.TotalSeconds,
                    fid,
                    MediaRegistry.DesktopDeviceId,
                    _ctx.HostName,
                    $"/api/v1/media/{itemId}",
                    MediaRegistry.FindArtworkPath(entry.Path) is not null ? $"/api/v1/artwork/{itemId}" : null,
                    SubtitleSidecars.Find(entry.Path).Count > 0 ? $"/api/v1/subtitles/{itemId}" : null,
                    0,
                    itemId == playingPath,
                    entry.Size));
            }
        }

        foreach (var phoneFolder in _ctx.Media.GetPhoneFolders())
        {
            folders.Add(phoneFolder);
        }

        foreach (var uploaded in _ctx.Media.GetUploadedItems())
        {
            if (!MatchesKindView(uploaded.Kind, view))
            {
                continue;
            }

            items.Add(new CompanionLibraryItem(
                uploaded.ItemId,
                uploaded.Title,
                uploaded.DeviceName,
                uploaded.Artist,
                uploaded.Album,
                uploaded.Kind,
                uploaded.DurationSeconds,
                uploaded.FolderId,
                uploaded.DeviceId,
                uploaded.DeviceName,
                $"/api/v1/media/{uploaded.ItemId}",
                null,
                null,
                0,
                uploaded.ItemId == playingPath,
                uploaded.SizeBytes));
        }

        var filtered = items
            .Where(i => string.IsNullOrEmpty(folderFilter) || i.FolderId == folderFilter)
            .Where(i => string.IsNullOrEmpty(deviceFilter) || i.DeviceId == deviceFilter)
            .Where(i => string.IsNullOrEmpty(search)
                || i.Title.Contains(search, StringComparison.OrdinalIgnoreCase)
                || (i.Artist?.Contains(search, StringComparison.OrdinalIgnoreCase) ?? false)
                || (i.Album?.Contains(search, StringComparison.OrdinalIgnoreCase) ?? false)
                || i.DeviceName.Contains(search, StringComparison.OrdinalIgnoreCase))
            .OrderBy(i => i.Title, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var page = filtered.Skip(offset).Take(limit).ToList();
        var response = new LibraryBrowseResponse(filtered.Count, folders, page);
        return HttpResponseData.Json(200, JsonSerializer.Serialize(response, CompanionJson.Default.LibraryBrowseResponse));
    }

    private HttpResponseData HandleGetDevices()
    {
        var devices = _ctx.Auth.Devices
            .Select(d => new CompanionDevice(
                d.Id,
                d.Name,
                d.Kind,
                _ctx.Events.IsDeviceConnected(d.Id),
                d.PairedAt,
                d.LastSeen,
                _ctx.Media.SharedFolderCountFor(d.Id)))
            .ToList();
        return HttpResponseData.Json(200, JsonSerializer.Serialize((IReadOnlyList<CompanionDevice>)devices, CompanionJson.Default.IReadOnlyListCompanionDevice));
    }

    private HttpResponseData HandleRevokeDevice(HttpRequestData request)
    {
        RevokeDeviceRequest? req;
        try
        {
            req = JsonSerializer.Deserialize(request.Body, CompanionJson.Default.RevokeDeviceRequest);
        }
        catch (JsonException)
        {
            return HttpResponseData.Json(400, "{\"error\":\"Invalid JSON.\"}");
        }

        if (req is null || string.IsNullOrWhiteSpace(req.DeviceId) || !_ctx.Auth.RevokeDevice(req.DeviceId))
        {
            return HttpResponseData.Json(404, "{\"error\":\"Device not found.\"}");
        }

        _ctx.Events.NotifyDeviceRevoked(req.DeviceId);
        _ctx.OnDevicesChanged();
        return HttpResponseData.Json(200, "{\"ok\":true}");
    }

    private HttpResponseData HandlePhoneFolders(HttpRequestData request, PairedDeviceRecord? caller)
    {
        PhoneFolderSyncRequest? sync;
        try
        {
            sync = JsonSerializer.Deserialize(request.Body, CompanionJson.Default.PhoneFolderSyncRequest);
        }
        catch (JsonException)
        {
            return HttpResponseData.Json(400, "{\"error\":\"Invalid folder manifest JSON.\"}");
        }

        if (sync is null)
        {
            return HttpResponseData.Json(400, "{\"error\":\"Missing folder manifest.\"}");
        }

        var normalized = sync with
        {
            DeviceId = caller?.Id ?? sync.DeviceId,
            DeviceName = caller?.Name ?? sync.DeviceName,
        };
        _ctx.Media.SyncPhoneFolders(normalized);
        _ctx.OnDevicesChanged();
        return HttpResponseData.Json(200, "{\"ok\":true}");
    }

    private async Task<HttpResponseData> HandlePhoneUploadAsync(HttpRequestData request, PairedDeviceRecord? caller, CancellationToken cancellationToken)
    {
        var copyBody = request.CopyBodyToAsync;
        if (copyBody is null && request.Body.Length > 0)
        {
            copyBody = (dest, ct) => dest.WriteAsync(request.Body, 0, request.Body.Length, ct);
        }
        if (copyBody is null)
        {
            return HttpResponseData.Json(400, "{\"error\":\"Missing media upload stream.\"}");
        }

        var fileName = Uri.UnescapeDataString(request.Headers.GetValueOrDefault("X-Rex-Filename") ?? "upload.mp4");
        var folderId = request.Headers.GetValueOrDefault("X-Rex-Folder-Id") ?? "phone-folder";
        var folderName = Uri.UnescapeDataString(request.Headers.GetValueOrDefault("X-Rex-Folder-Name") ?? "Phone Folder");
        var playOn = (request.Headers.GetValueOrDefault("X-Rex-Play-On") ?? "none").Trim().ToLowerInvariant();
        var deviceId = caller?.Id ?? request.Headers.GetValueOrDefault("X-Rex-Device-Id") ?? "phone";
        var deviceName = caller?.Name ?? "Phone";

        RegisteredMedia saved;
        try
        {
            saved = await _ctx.Media.SaveUploadedFileAsync(deviceId, deviceName, folderId, folderName, fileName, copyBody, cancellationToken).ConfigureAwait(false);
        }
        catch (InvalidDataException ex)
        {
            return HttpResponseData.Json(400, $"{{\"error\":\"{ex.Message.Replace("\"", "\\\"", StringComparison.Ordinal)}\"}}");
        }

        _ctx.OnPhoneUploaded(saved, playOn);
        var reply = new UploadReply(true, saved.ItemId, saved.Title, $"/api/v1/media/{saved.ItemId}", playOn);
        return HttpResponseData.Json(200, JsonSerializer.Serialize(reply, CompanionJson.Default.UploadReply));
    }

    private HttpResponseData HandleMediaStream(HttpRequestData request)
    {
        var itemId = request.Path["/api/v1/media/".Length..];
        var media = _ctx.Media.Resolve(itemId);
        if (media is null || !File.Exists(media.FilePath))
        {
            return HttpResponseData.Json(404, "{\"error\":\"Media not found.\"}");
        }

        request.Headers.TryGetValue("Range", out var range);
        var mime = HttpWire.ContentTypeForExtension(Path.GetExtension(media.FilePath));
        return HttpResponseData.File(media.FilePath, mime, range);
    }

    private HttpResponseData HandleSubtitles(HttpRequestData request)
    {
        var itemId = request.Path["/api/v1/subtitles/".Length..];
        var media = _ctx.Media.Resolve(itemId);
        if (media is null)
        {
            return HttpResponseData.Json(404, "{\"error\":\"Media not found.\"}");
        }

        var vtt = MediaRegistry.ReadWebVttSubtitles(media.FilePath);
        return vtt is null
            ? HttpResponseData.Json(404, "{\"error\":\"No subtitles found.\"}")
            : HttpResponseData.Text(200, "text/vtt; charset=utf-8", vtt);
    }

    private HttpResponseData HandleArtwork(HttpRequestData request)
    {
        var itemId = request.Path["/api/v1/artwork/".Length..];
        var media = _ctx.Media.Resolve(itemId);
        if (media is null || MediaRegistry.FindArtworkPath(media.FilePath) is not { } artPath)
        {
            return HttpResponseData.Json(404, "{\"error\":\"Artwork not found.\"}");
        }

        var mime = HttpWire.ContentTypeForExtension(Path.GetExtension(artPath));
        return HttpResponseData.File(artPath, mime, null);
    }

    private static bool MatchesView(LibraryEntry entry, string view) => view.ToLowerInvariant() switch
    {
        "movies" or "tvshows" or "videos" => entry.Kind == LibraryKind.Video,
        "music" or "songs" or "albums" or "artists" or "audiobooks" or "podcasts" => entry.Kind == LibraryKind.Music,
        "pictures" => entry.Kind == LibraryKind.Picture,
        _ => true,
    };

    private static bool MatchesKindView(string kind, string view) => view.ToLowerInvariant() switch
    {
        "movies" or "tvshows" or "videos" => kind == "Video",
        "music" or "songs" or "albums" or "artists" or "audiobooks" or "podcasts" => kind == "Music",
        "pictures" => kind == "Picture",
        _ => true,
    };

    internal static bool TryStaticAsset(string path, out string mime, out string resourceName)
    {
        (mime, resourceName) = path switch
        {
            "/" or "/index.html" => ("text/html; charset=utf-8", "Remote.remote.html"),
            "/remote.css" => ("text/css; charset=utf-8", "Remote.remote.css"),
            "/remote.js" => ("text/javascript; charset=utf-8", "Remote.remote.js"),
            "/manifest.webmanifest" => ("application/manifest+json; charset=utf-8", "Remote.manifest.webmanifest"),
            "/icon.svg" => ("image/svg+xml", "Remote.icon.svg"),
            _ => (string.Empty, string.Empty),
        };
        return resourceName.Length > 0;
    }

    private static byte[] LoadEmbeddedAsset(string resourceName)
    {
        using var stream = typeof(RemoteRouter).Assembly.GetManifestResourceStream(resourceName)
            ?? throw new InvalidOperationException($"Missing embedded remote asset '{resourceName}'.");
        using var ms = new MemoryStream();
        stream.CopyTo(ms);
        return ms.ToArray();
    }
}
