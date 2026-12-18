using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Rex.Media.AppCore.Commands;
using Rex.Media.AppCore.Remote;
using Rex.Media.Net;
using Windows.ApplicationModel.DataTransfer;

namespace Rex.Media.App;

/// <summary>
/// Zero-server LAN companion hub (TOOL-04, SEC-04): exposes QR pairing for phones,
/// 6-digit code pairing for Amazon Fire TV, mirrored UI state over SSE, and cross-device playback.
/// </summary>
public sealed partial class MainWindow
{
    private RemoteHub? _remoteHub;
    private DispatcherQueueTimer? _remotePositionTimer;
    private long _lastRemotePublishMs;
    private bool _mutedForTvOutput;
    private bool _wasMutedBeforeTv;

    private void WireRemote()
    {
        var sharedRoot = System.IO.Path.Combine(App.Roots.Root, "shared-devices");
        _remoteHub = new RemoteHub(
            Environment.MachineName,
            Version,
            sharedRoot,
            _player.Memory.Store,
            () => _library,
            HandleRemoteCommandAsync,
            HandlePhoneUploaded,
            () => OnWindowThread(PublishRemoteState));

        _remotePositionTimer = Timer(TimeSpan.FromMilliseconds(500), PublishRemoteState);
        _player.Changed += (_, _) => PublishRemoteState();
        _player.Playlist.Changed += (_, _) => PublishRemoteState();
        _player.PositionChanged += (_, _) =>
        {
            if (_remoteHub is { IsRunning: true, Events.ConnectedCount: > 0 })
            {
                var now = Environment.TickCount64;
                if (now - _lastRemotePublishMs >= 500)
                {
                    _lastRemotePublishMs = now;
                    PublishRemoteState();
                }
            }
        };

        if (_library is not null)
        {
            _library.Changed += (_, _) => OnWindowThread(PublishRemoteState);
        }

        if (_settings.RemoteEnabled)
        {
            _remoteHub.Start(_settings.RemotePort, _settings.RemoteInterfaceIp);
            PublishRemoteState();
        }
    }

    private void CloseRemote()
    {
        if (_mutedForTvOutput)
        {
            _player.SetMuted(_wasMutedBeforeTv);
            _mutedForTvOutput = false;
        }

        _remotePositionTimer?.Stop();
        _remoteHub?.Dispose();
        _remoteHub = null;
    }

    private void PublishRemoteState()
    {
        if (_closed || _closing || _remoteHub is not { IsRunning: true } hub)
        {
            return;
        }

        var currentLoc = _player.Item?.Location;
        string? currentId = null;
        if (!string.IsNullOrEmpty(currentLoc))
        {
            currentId = hub.Media.FindIdForPath(currentLoc)
                ?? hub.Media.RegisterLocalFile(
                    currentLoc,
                    _player.Title,
                    _player.Artist,
                    null,
                    HasVideo ? "Video" : "Music",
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
                _library?.Entry(item.Location)?.Duration?.TotalSeconds,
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
            Kind = currentLoc is null ? null : HasVideo ? "Video" : Rex.Media.AppCore.Player.MediaFiles.IsPicture(currentLoc) ? "Picture" : "Music",
            HasVideo = HasVideo,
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
            AppVersion = Version,
            ActiveSurface = LibraryOpen ? "library" : "stage",
            LibraryView = _librarySource.ToString(),
            LibrarySearch = LibrarySearch?.Text ?? "",
            LibraryGroup = _libraryGroup?.Name,
            LibrarySeason = _librarySeason?.Name,
            PlaylistVisible = PlaylistPane.Visibility == Visibility.Visible,
            FullScreen = IsFullScreen,
            MinimalInterface = _settings.MinimalInterface,
            Visualizer = _settings.Visualizer.ToString(),
            ShowLyrics = _settings.ShowLyrics,
            SubtitlesEnabled = _player.Subtitles is not null,
            OutputTarget = hub.OutputTarget,
            Playback = playback,
            Queue = queue,
        });
    }

    private Task<(bool Ok, string? Error)> HandleRemoteCommandAsync(CompanionCommand cmd, PairedDeviceRecord? caller)
    {
        var tcs = new TaskCompletionSource<(bool, string?)>(TaskCreationOptions.RunContinuationsAsynchronously);
        var queued = DispatcherQueue.TryEnqueue(() =>
        {
            try
            {
                tcs.SetResult(ExecuteRemoteCommandOnWindow(cmd, caller));
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                tcs.SetResult((false, ex.Message));
            }
        });
        return queued ? tcs.Task : Task.FromResult((false, (string?)"Window is closing."));
    }

    private (bool Ok, string? Error) ExecuteRemoteCommandOnWindow(CompanionCommand cmd, PairedDeviceRecord? caller)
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
                ApplyOutputTarget(cmd.OutputTarget ?? "desktop");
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
                    ApplyOutputTarget(target);
                }

                _player.Open([media.FilePath], enqueue: cmd.Action.Equals("enqueue-item", StringComparison.OrdinalIgnoreCase));
                if (cmd.Action.Equals("play-item", StringComparison.OrdinalIgnoreCase) && _remoteHub.OutputTarget != "desktop")
                {
                    PublishRemoteState();
                    _remoteHub.NotifyPlayOnTv(_remoteHub.Events.Latest.Playback);
                }

                break;
            case "navigate-library":
                if (!string.IsNullOrWhiteSpace(cmd.Surface))
                {
                    SetLibraryOpen(cmd.Surface.Equals("library", StringComparison.OrdinalIgnoreCase));
                }

                if (!string.IsNullOrWhiteSpace(cmd.LibraryView) && Enum.TryParse<LibrarySource>(cmd.LibraryView, ignoreCase: true, out var src))
                {
                    var idxView = Array.FindIndex(LibrarySourceItems, pair => pair.Source == src);
                    if (idxView >= 0)
                    {
                        LibrarySources.SelectedIndex = idxView;
                    }
                }

                if (cmd.LibrarySearch is not null)
                {
                    LibrarySearch.Text = cmd.LibrarySearch;
                }

                break;
            default:
                return (false, $"Unsupported remote action '{cmd.Action}'.");
        }

        PublishRemoteState();
        return (true, null);
    }

    private void ApplyOutputTarget(string target)
    {
        if (_remoteHub is null)
        {
            return;
        }

        var tvOnly = target.StartsWith("tv:", StringComparison.Ordinal);
        if (tvOnly && !_mutedForTvOutput)
        {
            _wasMutedBeforeTv = _player.Muted;
            _mutedForTvOutput = true;
            _player.SetMuted(true);
        }
        else if (!tvOnly && _mutedForTvOutput)
        {
            _mutedForTvOutput = false;
            _player.SetMuted(_wasMutedBeforeTv);
        }

        _remoteHub.OutputTarget = target;
        if (target != "desktop" && _player.Item is not null)
        {
            PublishRemoteState();
            _remoteHub.NotifyPlayOnTv(_remoteHub.Events.Latest.Playback);
        }
    }

    private void HandlePhoneUploaded(RegisteredMedia media, string playOn)
    {
        OnWindowThread(() =>
        {
            if (playOn is "desktop" or "tv" or "both")
            {
                if (playOn == "tv")
                {
                    var tv = _remoteHub?.PairedDevices.FirstOrDefault(d => d.Kind == "tv");
                    ApplyOutputTarget(tv is not null ? "tv:" + tv.Id : "both");
                }
                else
                {
                    ApplyOutputTarget(playOn);
                }

                _player.Open([media.FilePath], enqueue: false);
            }

            PublishRemoteState();
        });
    }

    private async Task ShowTvAndPhoneAsync()
    {
        if (_remoteHub is null)
        {
            return;
        }

        _remoteHub.RefreshInterfaces(_settings.RemoteInterfaceIp);
        var panel = new StackPanel { Spacing = 12, MinWidth = 440 };

        var toggle = new ToggleSwitch
        {
            Header = "TV and phone access on this Wi-Fi",
            IsOn = _remoteHub.IsRunning,
            OnContent = "On - Fire TV and phones can pair",
            OffContent = "Off - no network port open",
        };
        AutomationProperties.SetAutomationId(toggle, "RemoteEnableToggle");
        panel.Children.Add(toggle);

        var privacyNote = new TextBlock
        {
            Text = "No external servers are used. Devices on your Wi-Fi connect directly to this PC. Windows Firewall may ask you to allow private-network access.",
            TextWrapping = TextWrapping.Wrap,
            Foreground = (Brush)Application.Current.Resources["TextFillColorSecondaryBrush"],
            FontSize = 12,
        };
        panel.Children.Add(privacyNote);

        var nicBox = new ComboBox { Header = "Wi-Fi / LAN address", HorizontalAlignment = HorizontalAlignment.Stretch };
        var rescanBtn = new Button { Content = "Rescan" };
        var nicRow = new Grid { ColumnSpacing = 8 };
        nicRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        nicRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(nicBox, 0);
        Grid.SetColumn(rescanBtn, 1);
        rescanBtn.VerticalAlignment = VerticalAlignment.Bottom;
        nicRow.Children.Add(nicBox);
        nicRow.Children.Add(rescanBtn);
        panel.Children.Add(nicRow);

        var pinText = new TextBlock { FontSize = 26, FontWeight = Microsoft.UI.Text.FontWeights.Bold, IsTextSelectionEnabled = true };
        var newPinBtn = new Button { Content = "New code" };
        var pinRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
        pinRow.Children.Add(new TextBlock { Text = "Pairing code:", VerticalAlignment = VerticalAlignment.Center });
        pinRow.Children.Add(pinText);
        pinRow.Children.Add(newPinBtn);
        panel.Children.Add(pinRow);

        var qrHost = new Border
        {
            Width = 176,
            Height = 176,
            Background = new SolidColorBrush(Microsoft.UI.Colors.White),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(8),
            HorizontalAlignment = HorizontalAlignment.Left,
        };
        panel.Children.Add(qrHost);

        var urlText = new TextBlock { IsTextSelectionEnabled = true, TextWrapping = TextWrapping.Wrap, FontSize = 12 };
        var copyBtn = new Button { Content = "Copy phone link" };
        var urlRow = new StackPanel { Spacing = 6 };
        urlRow.Children.Add(urlText);
        urlRow.Children.Add(copyBtn);
        panel.Children.Add(urlRow);

        var outputBox = new ComboBox { Header = "Play on", HorizontalAlignment = HorizontalAlignment.Stretch };
        panel.Children.Add(outputBox);

        var devicesHeading = new TextBlock { Text = "Paired devices", FontWeight = Microsoft.UI.Text.FontWeights.SemiBold };
        var devicesPanel = new StackPanel { Spacing = 6 };
        panel.Children.Add(devicesHeading);
        panel.Children.Add(devicesPanel);

        void PopulateNics()
        {
            nicBox.Items.Clear();
            foreach (var nic in _remoteHub.Interfaces)
            {
                nicBox.Items.Add(new ComboBoxItem { Content = nic.Label, Tag = nic.Address.ToString() });
            }

            if (nicBox.Items.Count > 0)
            {
                var matchIdx = _remoteHub.Interfaces.ToList().FindIndex(n => n.Address.ToString() == _settings.RemoteInterfaceIp);
                nicBox.SelectedIndex = matchIdx >= 0 ? matchIdx : 0;
            }
        }

        void RefreshDialogUi()
        {
            var running = _remoteHub.IsRunning;
            pinText.Text = running ? _remoteHub.Auth.Pin : "------";
            urlText.Text = running ? _remoteHub.LanUrl : "Turn on access above to generate a QR code and pairing code.";
            copyBtn.IsEnabled = running;
            newPinBtn.IsEnabled = running;
            qrHost.Visibility = running ? Visibility.Visible : Visibility.Collapsed;
            if (running && _remoteHub.QrMatrix is { } qr)
            {
                qrHost.Child = BuildQrCanvas(qr, 160);
            }

            outputBox.Items.Clear();
            outputBox.Items.Add(new ComboBoxItem { Content = "This PC", Tag = "desktop" });
            foreach (var tv in _remoteHub.PairedDevices.Where(d => d.Kind == "tv"))
            {
                outputBox.Items.Add(new ComboBoxItem { Content = tv.Name, Tag = "tv:" + tv.Id });
            }

            if (_remoteHub.PairedDevices.Any(d => d.Kind == "tv"))
            {
                outputBox.Items.Add(new ComboBoxItem { Content = "This PC + Fire TV", Tag = "both" });
            }

            var outIdx = outputBox.Items.Cast<ComboBoxItem>().ToList().FindIndex(i => (string)i.Tag == _remoteHub.OutputTarget);
            outputBox.SelectedIndex = outIdx >= 0 ? outIdx : 0;

            devicesPanel.Children.Clear();
            var list = _remoteHub.PairedDevices;
            if (list.Count == 0)
            {
                devicesPanel.Children.Add(new TextBlock
                {
                    Text = "No Fire TVs or phones paired yet.",
                    Foreground = (Brush)Application.Current.Resources["TextFillColorSecondaryBrush"],
                    FontSize = 12,
                });
            }
            else
            {
                foreach (var dev in list)
                {
                    var row = new Grid { ColumnSpacing = 8 };
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                    var label = new TextBlock
                    {
                        Text = $"{dev.Name} ({dev.Kind.ToUpperInvariant()}) - {(dev.Online ? "Online" : "Paired")} · {dev.SharedFolderCount} shared folder(s)",
                        VerticalAlignment = VerticalAlignment.Center,
                        TextWrapping = TextWrapping.Wrap,
                    };
                    var remove = new Button { Content = "Remove" };
                    remove.Click += (_, _) =>
                    {
                        _remoteHub.RevokeDevice(dev.Id);
                        RefreshDialogUi();
                    };
                    Grid.SetColumn(label, 0);
                    Grid.SetColumn(remove, 1);
                    row.Children.Add(label);
                    row.Children.Add(remove);
                    devicesPanel.Children.Add(row);
                }
            }
        }

        toggle.Toggled += (_, _) =>
        {
            if (toggle.IsOn)
            {
                var chosenIp = (nicBox.SelectedItem as ComboBoxItem)?.Tag as string;
                _remoteHub.Start(_settings.RemotePort, chosenIp);
                _settings = _settings with { RemoteEnabled = true, RemoteInterfaceIp = chosenIp };
                PublishRemoteState();
            }
            else
            {
                _remoteHub.Stop();
                _settings = _settings with { RemoteEnabled = false };
            }

            RememberLater();
            RefreshDialogUi();
        };

        rescanBtn.Click += (_, _) =>
        {
            _remoteHub.RefreshInterfaces(_settings.RemoteInterfaceIp);
            PopulateNics();
            RefreshDialogUi();
        };

        nicBox.SelectionChanged += (_, _) =>
        {
            if (nicBox.SelectedItem is ComboBoxItem { Tag: string ip })
            {
                _remoteHub.SelectInterface(ip);
                _settings = _settings with { RemoteInterfaceIp = ip };
                RememberLater();
                RefreshDialogUi();
            }
        };

        newPinBtn.Click += (_, _) =>
        {
            _remoteHub.RegeneratePin();
            RefreshDialogUi();
        };

        copyBtn.Click += (_, _) =>
        {
            if (_remoteHub.QrUrl.Length > 0)
            {
                var pkg = new DataPackage();
                pkg.SetText(_remoteHub.QrUrl);
                Clipboard.SetContent(pkg);
                Say("Phone link copied.");
            }
        };

        outputBox.SelectionChanged += (_, _) =>
        {
            if (outputBox.SelectedItem is ComboBoxItem { Tag: string target } && target != _remoteHub.OutputTarget)
            {
                ApplyOutputTarget(target);
            }
        };

        PopulateNics();
        RefreshDialogUi();

        var dialog = new ContentDialog
        {
            Title = "TV and phone",
            Content = new ScrollViewer { Content = panel, MaxHeight = 560 },
            CloseButtonText = "Done",
            XamlRoot = Content.XamlRoot,
        };
        await ShowDialogAsync(dialog);
    }

    private static Canvas BuildQrCanvas(QrMatrix qr, double pixels)
    {
        const int quiet = 2;
        var total = qr.Size + (quiet * 2);
        var cell = pixels / total;
        var canvas = new Canvas { Width = pixels, Height = pixels };
        var black = new SolidColorBrush(Microsoft.UI.Colors.Black);
        for (var y = 0; y < qr.Size; y++)
        {
            for (var x = 0; x < qr.Size; x++)
            {
                if (!qr[x, y])
                {
                    continue;
                }

                var rect = new Rectangle { Width = Math.Ceiling(cell), Height = Math.Ceiling(cell), Fill = black };
                Canvas.SetLeft(rect, (x + quiet) * cell);
                Canvas.SetTop(rect, (y + quiet) * cell);
                canvas.Children.Add(rect);
            }
        }

        return canvas;
    }
}
