using System.Net;
using System.Text.Json;
using Rex.Media.Library;
using Rex.Media.Net;

namespace Rex.Media.AppCore.Remote;

/// <summary>
/// Owns the local zero-server LAN HTTP server, UDP discovery responder, QR encoder,
/// pairing auth, and SSE state broadcaster for Fire TV and Phone remotes.
/// </summary>
public sealed class RemoteHub : IDisposable
{
    private const string DevicesStoreKey = "remote/devices";

    private readonly object _gate = new();
    private readonly RexStore? _store;
    private readonly Func<MediaLibrary?> _getLibrary;
    private readonly Func<CompanionCommand, PairedDeviceRecord?, Task<(bool Ok, string? Error)>> _onCommand;
    private readonly Action<RegisteredMedia, string> _onPhoneUploaded;
    private readonly Action? _onStateRefreshRequested;
    private readonly string _hostName;
    private readonly string _appVersion;

    private LocalHttpServer? _http;
    private LanDiscoveryResponder? _discovery;
    private IReadOnlyList<LanInterface> _interfaces = [];
    private string? _selectedInterfaceIp;
    private string _outputTarget = "desktop";

    public RemoteHub(
        string hostName,
        string appVersion,
        string sharedMediaRoot,
        RexStore? store,
        Func<MediaLibrary?> getLibrary,
        Func<CompanionCommand, PairedDeviceRecord?, Task<(bool Ok, string? Error)>> onCommand,
        Action<RegisteredMedia, string> onPhoneUploaded,
        Action? onStateRefreshRequested = null,
        TimeProvider? time = null)
    {
        _hostName = string.IsNullOrWhiteSpace(hostName) ? "rexplayer" : hostName;
        _appVersion = string.IsNullOrWhiteSpace(appVersion) ? "0.0.0" : appVersion;
        _store = store;
        _getLibrary = getLibrary ?? throw new ArgumentNullException(nameof(getLibrary));
        _onCommand = onCommand ?? throw new ArgumentNullException(nameof(onCommand));
        _onPhoneUploaded = onPhoneUploaded ?? throw new ArgumentNullException(nameof(onPhoneUploaded));
        _onStateRefreshRequested = onStateRefreshRequested;

        var initialDevices = PairingAuth.DeserializeDevices(_store?.Get(DevicesStoreKey));
        Auth = new PairingAuth(initialDevices, time);
        Media = new MediaRegistry(sharedMediaRoot);
        Events = new SseEventHub(new CompanionState
        {
            HostName = _hostName,
            AppVersion = _appVersion,
            OutputTarget = _outputTarget,
        });
        Router = new RemoteRouter(new RemoteRouterContext
        {
            Auth = Auth,
            Media = Media,
            Events = Events,
            HostName = _hostName,
            AppVersion = _appVersion,
            GetLibrary = _getLibrary,
            OnCommand = _onCommand,
            OnDevicesChanged = PersistAndRefresh,
            OnPhoneUploaded = HandlePhoneUploaded,
        });
    }

    public PairingAuth Auth { get; }
    public MediaRegistry Media { get; }
    public SseEventHub Events { get; }
    public RemoteRouter Router { get; }

    public bool IsRunning
    {
        get
        {
            lock (_gate)
            {
                return _http is not null;
            }
        }
    }

    public int Port
    {
        get
        {
            lock (_gate)
            {
                return _http?.Port ?? 0;
            }
        }
    }

    public int DiscoveryPort
    {
        get
        {
            lock (_gate)
            {
                return _discovery?.LocalPort ?? 0;
            }
        }
    }

    public string OutputTarget
    {
        get
        {
            lock (_gate)
            {
                return _outputTarget;
            }
        }
        set
        {
            lock (_gate)
            {
                _outputTarget = string.IsNullOrWhiteSpace(value) ? "desktop" : value;
            }

            _onStateRefreshRequested?.Invoke();
        }
    }

    public IReadOnlyList<LanInterface> Interfaces
    {
        get
        {
            lock (_gate)
            {
                return _interfaces;
            }
        }
    }

    public string LanUrl
    {
        get
        {
            var port = Port;
            if (port <= 0)
            {
                return string.Empty;
            }

            var ip = SelectedLanAddress();
            return $"http://{ip}:{port}";
        }
    }

    public string QrUrl
    {
        get
        {
            var baseUrl = LanUrl;
            return baseUrl.Length == 0 ? string.Empty : $"{baseUrl}/?token={Auth.QrToken}";
        }
    }

    public QrMatrix? QrMatrix => QrUrl.Length == 0 ? null : QrCode.Encode(QrUrl);

    public IReadOnlyList<CompanionDevice> PairedDevices =>
        [.. Auth.Devices.Select(d => new CompanionDevice(
            d.Id,
            d.Name,
            d.Kind,
            Events.IsDeviceConnected(d.Id),
            d.PairedAt,
            d.LastSeen,
            Media.SharedFolderCountFor(d.Id)))];

    public void Start(int httpPort = 45870, string? interfaceIp = null, int udpDiscoveryPort = LanDiscoveryProtocol.DefaultUdpPort, bool bindLoopbackOnly = false)
    {
        lock (_gate)
        {
            if (_http is not null)
            {
                return;
            }

            _selectedInterfaceIp = interfaceIp;
            _interfaces = LanInterfaces.DiscoverSystemInterfaces();
            var bindAddr = bindLoopbackOnly ? IPAddress.Loopback : IPAddress.Any;
            _http = new LocalHttpServer(bindAddr, httpPort, Router.HandleAsync, RemoteRouter.IsStreamingUploadPath);
            var activePort = _http.Port;
            try
            {
                _discovery = new LanDiscoveryResponder(udpDiscoveryPort, () => new LanAnnouncement(1, _hostName, activePort, _appVersion));
            }
            catch (System.Net.Sockets.SocketException)
            {
                // Port 45871 may be held by another instance on this PC; HTTP + QR + manual IP still work.
                _discovery = null;
            }
        }

        _onStateRefreshRequested?.Invoke();
    }

    public void Stop()
    {
        LocalHttpServer? http;
        LanDiscoveryResponder? discovery;
        lock (_gate)
        {
            http = _http;
            discovery = _discovery;
            _http = null;
            _discovery = null;
        }

        Events.CloseAll();
        discovery?.Dispose();
        http?.Dispose();
    }

    public void RefreshInterfaces(string? preferredIp = null)
    {
        var found = LanInterfaces.DiscoverSystemInterfaces();
        lock (_gate)
        {
            _interfaces = found;
            if (preferredIp is not null)
            {
                _selectedInterfaceIp = preferredIp;
            }
        }
    }

    public void SelectInterface(string? interfaceIp)
    {
        lock (_gate)
        {
            _selectedInterfaceIp = string.IsNullOrWhiteSpace(interfaceIp) ? null : interfaceIp.Trim();
        }
    }

    public string RegeneratePin()
    {
        var pin = Auth.RegeneratePin();
        return pin;
    }

    public bool RevokeDevice(string deviceId)
    {
        var removed = Auth.RevokeDevice(deviceId);
        if (removed)
        {
            Events.NotifyDeviceRevoked(deviceId);
            PersistAndRefresh();
        }

        return removed;
    }

    public CompanionState PublishState(CompanionState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (_getLibrary() is { } lib)
        {
            Media.SyncFromLibrary(lib, _hostName);
        }

        var mergedFolders = new List<CompanionFolder>();
        if (_getLibrary() is { } library)
        {
            var entries = library.Entries;
            foreach (var f in library.Folders)
            {
                var fid = MediaRegistry.FolderIdFor(MediaRegistry.DesktopDeviceId, f);
                mergedFolders.Add(new CompanionFolder(
                    fid,
                    Path.GetFileName(f.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)),
                    MediaRegistry.DesktopDeviceId,
                    _hostName,
                    "desktop",
                    entries.Count(e => MediaLibrary.Holds(f, e.Path)),
                    Synced: true,
                    ReadOnly: true));
            }
        }

        mergedFolders.AddRange(Media.GetPhoneFolders());
        var fullState = state with
        {
            OutputTarget = OutputTarget,
            WatchedFolders = mergedFolders,
            ConnectedDevices = PairedDevices,
        };
        return Events.PublishState(fullState);
    }

    public void NotifyPlayOnTv(CompanionPlayback playback)
    {
        ArgumentNullException.ThrowIfNull(playback);
        var json = JsonSerializer.Serialize(playback, CompanionJson.Default.CompanionPlayback);
        Events.BroadcastEvent("play_on_tv", json);
    }

    private IPAddress SelectedLanAddress()
    {
        IPAddress? preferred = null;
        IReadOnlyList<LanInterface> interfaces;
        lock (_gate)
        {
            interfaces = _interfaces;
            if (!string.IsNullOrWhiteSpace(_selectedInterfaceIp) && IPAddress.TryParse(_selectedInterfaceIp, out var parsed))
            {
                preferred = parsed;
            }
        }

        return LanInterfaces.PickBest(interfaces, preferred) ?? IPAddress.Loopback;
    }

    private void PersistAndRefresh()
    {
        _store?.Set(DevicesStoreKey, Auth.SerializeDevices());
        _onStateRefreshRequested?.Invoke();
    }

    private void HandlePhoneUploaded(RegisteredMedia media, string playOn)
    {
        _onPhoneUploaded(media, playOn);
        _onStateRefreshRequested?.Invoke();
    }

    public void Dispose()
    {
        Stop();
    }
}
