using Rex.Media.AppCore.Commands;
using Rex.Media.AppCore.Design;
using Rex.Media.AppCore.Remote;
using Rex.Media.Net;
using Rex.Media.Primitives;
using Rex.Media.Settings;

namespace Rex.Media.App.Mac;

/// <summary>
/// Zero-server LAN companion hub on macOS (TOOL-04, SEC-04): QR pairing for phones,
/// 6-digit code pairing for Amazon Fire TV, mirrored UI state, and cross-device playback.
/// </summary>
public sealed partial class MainWindow
{
    private RemoteHub? _remoteHub;
    private NSWindow? _remoteWindow;
    private long _macLastRemotePublishMs;
    private bool _macMutedForTv;
    private bool _macWasMutedBeforeTv;

    private void InitializeRemote()
    {
        var sharedRoot = Path.Combine(_roots.Root, "shared-devices");
        _remoteHub = new RemoteHub(
            Environment.MachineName,
            RunningVersion,
            sharedRoot,
            _player.Memory.Store,
            () => _mediaLibrary,
            HandleMacRemoteCommandAsync,
            HandleMacPhoneUploaded,
            () => OnWindowThread(PublishMacRemoteState));

        _player.Changed += (_, _) => PublishMacRemoteState();
        _player.PositionChanged += (_, _) =>
        {
            if (_remoteHub is { IsRunning: true, Events.ConnectedCount: > 0 })
            {
                var now = Environment.TickCount64;
                if (now - _macLastRemotePublishMs >= 500)
                {
                    _macLastRemotePublishMs = now;
                    PublishMacRemoteState();
                }
            }
        };

        if (_mediaLibrary is not null)
        {
            _mediaLibrary.Changed += (_, _) => OnWindowThread(PublishMacRemoteState);
        }

        if (_settings.RemoteEnabled)
        {
            _remoteHub.Start(_settings.RemotePort, _settings.RemoteInterfaceIp);
            PublishMacRemoteState();
        }
    }

    private void DisposeRemote()
    {
        if (_macMutedForTv)
        {
            _player.SetMuted(_macWasMutedBeforeTv);
            _macMutedForTv = false;
        }

        _remoteWindow?.Close();
        _remoteWindow?.Dispose();
        _remoteWindow = null;
        _remoteHub?.Dispose();
        _remoteHub = null;
    }

    private void PublishMacRemoteState()
    {
        if (_remoteHub is not { IsRunning: true } hub)
        {
            return;
        }

        var currentLoc = _player.Item?.Location;
        var hasVideo = _player.Info?.FirstTrack(MediaKind.Video) is not null;
        string? currentId = null;
        if (!string.IsNullOrEmpty(currentLoc))
        {
            currentId = hub.Media.FindIdForPath(currentLoc)
                ?? hub.Media.RegisterLocalFile(
                    currentLoc,
                    _player.Title,
                    _player.Artist,
                    null,
                    hasVideo ? "Video" : "Music",
                    _player.Duration > TimeSpan.Zero ? _player.Duration.TotalSeconds : null,
                    hostName: Environment.MachineName);
        }

        var queue = _player.Playlist.Items.Select((item, idx) =>
        {
            var id = hub.Media.FindIdForPath(item.Location)
                ?? hub.Media.RegisterLocalFile(item.Location, item.Title, item.Artist, hostName: Environment.MachineName);
            var registered = hub.Media.Resolve(id);
            return new CompanionQueueItem(
                idx,
                id,
                item.Title,
                item.Artist,
                registered?.Kind ?? "Video",
                _mediaLibrary?.Entry(item.Location)?.Duration?.TotalSeconds,
                idx == _player.Playlist.CurrentIndex,
                registered?.DeviceName ?? Environment.MachineName,
                $"/api/v1/media/{id}");
        }).ToList();

        var hasArt = !string.IsNullOrEmpty(currentLoc) && MediaRegistry.FindArtworkPath(currentLoc) is not null;
        var hasSubs = !string.IsNullOrEmpty(currentLoc) && Rex.Media.Subtitles.SubtitleSidecars.Find(currentLoc).Count > 0;
        var playback = new CompanionPlayback
        {
            State = _player.State.ToString(),
            ItemId = currentId,
            Title = _player.Title,
            Artist = _player.Artist,
            Kind = currentLoc is null ? null : hasVideo ? "Video" : Rex.Media.AppCore.Player.MediaFiles.IsPicture(currentLoc) ? "Picture" : "Music",
            HasVideo = hasVideo,
            PositionSeconds = _player.Position.TotalSeconds,
            DurationSeconds = _player.Duration > TimeSpan.Zero ? _player.Duration.TotalSeconds : 0,
            CanSeek = _player.CanSeek,
            Speed = _player.Speed,
            Volume = _player.Volume,
            Muted = _player.Muted,
            Repeat = _player.Playlist.Repeat.ToString(),
            Shuffle = _player.Playlist.Shuffle,
            StreamUrl = currentId is null ? null : $"/api/v1/media/{currentId}",
            ArtworkUrl = currentId is not null && hasArt ? $"/api/v1/artwork/{currentId}" : null,
            SubtitleUrl = currentId is not null && hasSubs ? $"/api/v1/subtitles/{currentId}" : null,
            Failure = _player.Failure,
        };

        hub.PublishState(new CompanionState
        {
            HostName = Environment.MachineName,
            AppVersion = RunningVersion,
            ActiveSurface = LibraryShown ? "library" : "stage",
            LibraryView = "Home",
            LibrarySearch = _librarySearch?.StringValue ?? "",
            PlaylistVisible = QueueShown,
            FullScreen = IsFullScreen,
            MinimalInterface = _minimalInterface,
            Visualizer = _settings.Visualizer.ToString(),
            ShowLyrics = _settings.ShowLyrics,
            SubtitlesEnabled = _player.Subtitles is not null,
            OutputTarget = hub.OutputTarget,
            Playback = playback,
            Queue = queue,
        });
    }

    private Task<(bool Ok, string? Error)> HandleMacRemoteCommandAsync(CompanionCommand cmd, PairedDeviceRecord? caller)
    {
        var tcs = new TaskCompletionSource<(bool, string?)>(TaskCreationOptions.RunContinuationsAsynchronously);
        OnWindowThread(() =>
        {
            try
            {
                tcs.SetResult(ExecuteMacRemoteCommand(cmd, caller));
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                tcs.SetResult((false, ex.Message));
            }
        });
        return tcs.Task;
    }

    private (bool Ok, string? Error) ExecuteMacRemoteCommand(CompanionCommand cmd, PairedDeviceRecord? caller)
    {
        switch (cmd.Action.ToLowerInvariant())
        {
            case "command" when !string.IsNullOrWhiteSpace(cmd.CommandId) && CommandCatalog.Find(cmd.CommandId) is not null:
                Run(cmd.CommandId);
                break;
            case "play-pause":
                Run(CommandCatalog.PlayPause);
                break;
            case "stop":
                Run(CommandCatalog.Stop);
                break;
            case "next":
                Run(CommandCatalog.Next);
                break;
            case "previous":
                Run(CommandCatalog.Previous);
                break;
            case "seek":
                _player.Seek(TimeSpan.FromSeconds(Math.Max(0, cmd.PositionSeconds ?? 0)));
                break;
            case "set-volume":
                _player.SetVolume(cmd.Volume ?? 1);
                break;
            case "set-speed":
                _player.SetSpeed(cmd.Speed ?? 1);
                break;
            case "play-queue-index" when cmd.QueueIndex is >= 0 and var idx && idx < _player.Playlist.Items.Count:
                _player.PlayAt(idx);
                break;
            case "set-output":
                ApplyMacOutputTarget(cmd.OutputTarget ?? "desktop");
                break;
            case "play-item" or "enqueue-item":
                if (_remoteHub?.Media.Resolve(cmd.ItemId) is not { } media)
                {
                    return (false, "Media item not found.");
                }

                if (!string.IsNullOrWhiteSpace(cmd.OutputTarget))
                {
                    var target = cmd.OutputTarget == "tv" && caller?.Kind == "tv"
                        ? "tv:" + caller.Id
                        : cmd.OutputTarget == "tv"
                            ? (_remoteHub.PairedDevices.FirstOrDefault(d => d.Kind == "tv") is { } tv ? "tv:" + tv.Id : "desktop")
                            : cmd.OutputTarget;
                    ApplyMacOutputTarget(target);
                }

                _player.Open([media.FilePath], enqueue: cmd.Action.Equals("enqueue-item", StringComparison.OrdinalIgnoreCase));
                if (cmd.Action.Equals("play-item", StringComparison.OrdinalIgnoreCase) && _remoteHub.OutputTarget != "desktop")
                {
                    PublishMacRemoteState();
                    _remoteHub.NotifyPlayOnTv(_remoteHub.Events.Latest.Playback);
                }

                break;
            case "navigate-library":
                if (cmd.Surface?.Equals("library", StringComparison.OrdinalIgnoreCase) == true)
                {
                    ShowLibrary();
                }
                else if (cmd.Surface?.Equals("stage", StringComparison.OrdinalIgnoreCase) == true)
                {
                    HideLibrary();
                }

                if (cmd.LibrarySearch is not null && _librarySearch is not null)
                {
                    _librarySearch.StringValue = cmd.LibrarySearch;
                    ChangeLibraryView();
                }

                break;
            default:
                return (false, $"Unsupported remote action '{cmd.Action}'.");
        }

        PublishMacRemoteState();
        return (true, null);
    }

    private void ApplyMacOutputTarget(string target)
    {
        if (_remoteHub is null)
        {
            return;
        }

        var tvOnly = target.StartsWith("tv:", StringComparison.Ordinal);
        if (tvOnly && !_macMutedForTv)
        {
            _macWasMutedBeforeTv = _player.Muted;
            _macMutedForTv = true;
            _player.SetMuted(true);
        }
        else if (!tvOnly && _macMutedForTv)
        {
            _macMutedForTv = false;
            _player.SetMuted(_macWasMutedBeforeTv);
        }

        _remoteHub.OutputTarget = target;
        if (target != "desktop" && _player.Item is not null)
        {
            PublishMacRemoteState();
            _remoteHub.NotifyPlayOnTv(_remoteHub.Events.Latest.Playback);
        }
    }

    private void HandleMacPhoneUploaded(RegisteredMedia media, string playOn)
    {
        OnWindowThread(() =>
        {
            if (playOn is "desktop" or "tv" or "both")
            {
                if (playOn == "tv")
                {
                    var tv = _remoteHub?.PairedDevices.FirstOrDefault(d => d.Kind == "tv");
                    ApplyMacOutputTarget(tv is not null ? "tv:" + tv.Id : "both");
                }
                else
                {
                    ApplyMacOutputTarget(playOn);
                }

                _player.Open([media.FilePath], enqueue: false);
            }

            PublishMacRemoteState();
        });
    }

    private void ShowTvAndPhone()
    {
        if (_remoteHub is null)
        {
            return;
        }

        _remoteHub.RefreshInterfaces(_settings.RemoteInterfaceIp);
        if (_remoteWindow is null)
        {
            _remoteWindow = MacToolViews.ToolWindow("TV and phone - rexplayer", 560, 620, 480, 480);
            _remoteWindow.Center();
        }

        RenderMacRemoteWindow();
        _remoteWindow.MakeKeyAndOrderFront(null);
    }

    private void RenderMacRemoteWindow()
    {
        if (_remoteHub is null || _remoteWindow is null)
        {
            return;
        }

        var enableCheck = MacSettings.Check(_remoteHub.IsRunning);
        enableCheck.Title = "Allow TV and phone connections on this Wi-Fi";
        enableCheck.Activated += (_, _) =>
        {
            if (enableCheck.State == NSCellStateValue.On)
            {
                _remoteHub.Start(_settings.RemotePort, _settings.RemoteInterfaceIp);
                _settings = _settings with { RemoteEnabled = true };
                PublishMacRemoteState();
            }
            else
            {
                _remoteHub.Stop();
                _settings = _settings with { RemoteEnabled = false };
            }

            SettingsStore.Save(_roots.SettingsPath, _settings);
            RenderMacRemoteWindow();
        };

        var setupViews = new List<NSView>
        {
            MacToolViews.ToolCheck(enableCheck, "No external servers are used. Devices on your Wi-Fi connect directly to this Mac."),
            MacToolViews.ToolValue("Pairing code", _remoteHub.IsRunning ? _remoteHub.Auth.Pin : "------", monospaced: true),
            MacToolViews.ToolValue("Phone URL", _remoteHub.IsRunning ? _remoteHub.LanUrl : "Off"),
        };

        if (_remoteHub.IsRunning && _remoteHub.QrMatrix is { } qr)
        {
            var qrView = new NSImageView
            {
                Image = BuildMacQrImage(qr, 160),
                ImageScaling = NSImageScale.ProportionallyUpOrDown,
                TranslatesAutoresizingMaskIntoConstraints = false,
            };
            qrView.WidthAnchor.ConstraintEqualTo(160).Active = true;
            qrView.HeightAnchor.ConstraintEqualTo(160).Active = true;
            setupViews.Add(qrView);
        }

        var newPinBtn = MacTheme.TextButton("New code", () =>
        {
            _remoteHub.RegeneratePin();
            RenderMacRemoteWindow();
        });
        newPinBtn.Enabled = _remoteHub.IsRunning;

        var copyBtn = MacTheme.TextButton("Copy phone link", () =>
        {
            if (_remoteHub.QrUrl.Length > 0)
            {
                var pb = NSPasteboard.GeneralPasteboard;
                pb.ClearContents();
                pb.SetStringForType(_remoteHub.QrUrl, NSPasteboardType.String.GetConstant()!);
                Say("Phone link copied.");
            }
        });
        copyBtn.Enabled = _remoteHub.IsRunning;
        setupViews.Add(MacToolViews.ToolButtons(newPinBtn, copyBtn));

        var targetKeys = new List<string> { "desktop" };
        var targetLabels = new List<string> { "This Mac" };
        foreach (var tv in _remoteHub.PairedDevices.Where(d => d.Kind == "tv"))
        {
            targetKeys.Add("tv:" + tv.Id);
            targetLabels.Add(tv.Name);
        }

        if (targetKeys.Count > 1)
        {
            targetKeys.Add("both");
            targetLabels.Add("This Mac + Fire TV");
        }

        var selectedOut = Math.Max(0, targetKeys.IndexOf(_remoteHub.OutputTarget));
        var outPopup = MacSettings.Choices([.. targetLabels], selectedOut);
        outPopup.Activated += (_, _) =>
        {
            var idx = (int)outPopup.IndexOfSelectedItem;
            if (idx >= 0 && idx < targetKeys.Count)
            {
                ApplyMacOutputTarget(targetKeys[idx]);
            }
        };

        var deviceViews = new List<NSView>
        {
            MacToolViews.ToolRow("Play on", "Choose whether playback runs on this Mac, a paired Fire TV, or both.", outPopup),
        };
        if (_remoteHub.PairedDevices.Count == 0)
        {
            deviceViews.Add(MacTheme.Label("No Fire TVs or phones paired yet.", 2, DesignRole.TextSecondary));
        }
        else
        {
            foreach (var dev in _remoteHub.PairedDevices)
            {
                var remove = MacTheme.TextButton("Remove", () =>
                {
                    _remoteHub.RevokeDevice(dev.Id);
                    RenderMacRemoteWindow();
                });
                deviceViews.Add(MacToolViews.ToolRow(
                    $"{dev.Name} ({dev.Kind.ToUpperInvariant()})",
                    $"{(dev.Online ? "Online" : "Paired")} · {dev.SharedFolderCount} shared folder(s)",
                    remove));
            }
        }

        var page = MacToolViews.ToolPage(
            "TV and phone",
            "Connect an Amazon Fire TV or scan the QR code with a phone on the same Wi-Fi.",
            MacToolViews.ToolCard("Local connection", [.. setupViews]),
            MacToolViews.ToolCard("Devices", [.. deviceViews]));
        MacToolViews.Host(_remoteWindow, page, scrolls: true);
    }

    private static NSImage BuildMacQrImage(QrMatrix qr, int pixels)
    {
        var image = new NSImage(new CGSize(pixels, pixels));
        image.LockFocus();
        NSColor.White.SetFill();
        NSBezierPath.FillRect(new CGRect(0, 0, pixels, pixels));
        NSColor.Black.SetFill();
        const int quiet = 2;
        var total = qr.Size + (quiet * 2);
        var cell = (nfloat)pixels / total;
        for (var y = 0; y < qr.Size; y++)
        {
            for (var x = 0; x < qr.Size; x++)
            {
                if (qr[x, y])
                {
                    NSBezierPath.FillRect(new CGRect((x + quiet) * cell, pixels - ((y + quiet + 1) * cell), cell + 0.5f, cell + 0.5f));
                }
            }
        }

        image.UnlockFocus();
        return image;
    }
}
