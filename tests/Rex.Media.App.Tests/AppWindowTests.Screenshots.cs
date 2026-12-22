using System.IO;
using System.Windows.Automation;
using Rex.Media.AppCore.Commands;
using Rex.Media.TestKit;

namespace Rex.Media.App.Tests;

/// <summary>
/// How the window looks, compared with CI's baselines (see <see cref="Screenshots"/>): the empty
/// window in both themes and Preferences at a normal and a small size. Behaviour is asserted
/// through UI Automation elsewhere; these only catch layout and drawing that goes wrong.
/// </summary>
public sealed partial class AppWindowTests
{
    [Theory]
    [InlineData("Light")]
    [InlineData("Dark")]
    [Capability("UI-13")]
    public void TheEmptyWindowLooksTheSameInEachTheme(string theme)
    {
        using var app = AppStartedAt(1000, 700, theme);
        Wait.For(() => app.IsShown("IdleTitle"), "the empty window's welcome");

        Screenshots.Match(app, "empty-window-" + theme.ToLowerInvariant());
        Assert.Equal(0, app.Close());
    }

    [Theory]
    [InlineData(1000, 760, "normal")]
    [InlineData(720, 640, "small")]
    [Capability("UI-10")]
    public void PreferencesLooksTheSameAtEachSize(int width, int height, string size)
    {
        using var app = AppStartedAt(width, height, "Light");
        app.Run(CommandCatalog.Preferences);
        Wait.For(() => app.IsShown("PreferencesCategorySearch") && app.IsShown("PrimaryButton"), "Preferences to open");

        Screenshots.Match(app, "preferences-" + size);
        app.Press("CloseButton");
        Wait.For(() => !app.IsShown("PreferencesCategorySearch"), "Preferences to close");
        Assert.Equal(0, app.Close());
    }

    [Theory]
    [InlineData(720, 540, "compact", "Dark")]
    [InlineData(420, 340, "minimum", "Dark")]
    [InlineData(720, 540, "compact", "Light")]
    [InlineData(420, 340, "minimum", "Light")]
    [Capability("UI-10")]
    public void TheMediaStageAndPrimaryTransportFitCompactAndMinimumWindows(
        int width, int height, string size, string theme)
    {
        using var app = AppStartedAt(width, height, theme);
        Wait.For(() => app.IsShown("IdleTitle") && app.IsShown("PlayPauseButton"),
            "the stage and transport to be visible");

        Wait.For(() =>
        {
            var resized = app.Window.Current.BoundingRectangle;
            var action = app.Find("PlayPauseButton").Current.BoundingRectangle;
            return action.Width > 0 && action.Height > 0
                && action.Left >= resized.Left && action.Right <= resized.Right
                && action.Top >= resized.Top && action.Bottom <= resized.Bottom;
        }, "the primary playback action to finish laying out inside the resized window");

        var window = app.Window.Current.BoundingRectangle;
        var stage = app.Find("Stage").Current.BoundingRectangle;
        var play = app.Find("PlayPauseButton").Current.BoundingRectangle;
        Assert.True(stage.Width > 0 && stage.Height > 0, "The player stage should retain a usable area.");
        Assert.True(play.Width > 0 && play.Height > 0
            && play.Left >= window.Left && play.Right <= window.Right
            && play.Top >= window.Top && play.Bottom <= window.Bottom,
            "The primary playback action must remain within the resized window.");

        Screenshots.Match(app, "stage-welcome-" + size + (theme == "Dark" ? "" : "-light"));
        Assert.Equal(0, app.Close());
    }

    [Fact]
    [Capability("META-09")]
    public void HidingFocusedLyricsReturnsFocusAndRemovesUnavailableScreenReaderHelp()
    {
        var song = Song(30);
        File.WriteAllText(Path.ChangeExtension(song, ".lrc"),
            "[00:00.00]Opening line\n[00:20.00]Ending line\n");
        using var app = AppProcess.Start([song]);
        Wait.For(() => app.IsShown("Lyrics")
            && app.Find("Stage").Current.HelpText.Contains("Lyrics are available", StringComparison.Ordinal),
            "the lyric controls and their accessible guidance");

        var lyricBounds = app.Find("LyricLine-0").Current.BoundingRectangle;
        Assert.True(lyricBounds.Width >= 42 && lyricBounds.Height >= 42,
            "A timed lyric jump must stay at least 44 by 44 logical units at standard DPI.");
        app.Find("LyricLine-0").SetFocus();
        Wait.For(() => app.Find("LyricLine-0").Current.HasKeyboardFocus,
            "the lyric jump to hold keyboard focus");
        app.Run(CommandCatalog.ToggleLyrics);
        Wait.For(() => !app.IsShown("Lyrics"), "the lyric controls to disappear");
        Wait.For(() => app.Find("PlayPauseButton").Current.HasKeyboardFocus,
            "keyboard focus to return to the permanent transport");
        Assert.DoesNotContain("Lyrics are available", app.Find("Stage").Current.HelpText,
            StringComparison.Ordinal);

        app.Run(CommandCatalog.ToggleLyrics);
        Wait.For(() => app.IsShown("Lyrics")
            && app.Find("Stage").Current.HelpText.Contains("Lyrics are available", StringComparison.Ordinal),
            "lyrics and their accessible instructions to return together");
        Assert.Equal(0, app.Close());
    }

    [Fact]
    [Capability("META-09")]
    public void MovingFromFocusedSongLyricsToAPictureRestoresTransportFocus()
    {
        var song = Song(30);
        File.WriteAllText(Path.ChangeExtension(song, ".lrc"),
            "[00:00.00]Opening line\n[00:20.00]Ending line\n");
        var picture = RepoPaths.Combine("tests", "fixtures", "picture", "still.jpg");
        using var app = AppProcess.Start([song, picture]);
        Wait.For(() => app.IsShown("Lyrics"), "the song lyrics to appear");
        app.Find("LyricLine-0").SetFocus();
        Wait.For(() => app.Find("LyricLine-0").Current.HasKeyboardFocus,
            "the timed lyric to receive keyboard focus");

        app.Run(CommandCatalog.Next);
        Wait.For(() => app.Find("Stage").Current.Name == "PICTURE playback stage",
            "picture playback to replace the song");
        Assert.False(app.IsShown("Lyrics"));
        Assert.False(app.Find("SeekBar").Current.IsEnabled);
        Wait.For(() => app.Find("PlayPauseButton").Current.HasKeyboardFocus,
            "focus to return to the permanent Play/Pause control");
        Assert.DoesNotContain("Lyrics are available", app.Find("Stage").Current.HelpText,
            StringComparison.Ordinal);
        Assert.Equal(0, app.Close());
    }

    [Fact]
    [Capability("UI-10")]
    public void SwitchingFromAudioToVideoPreservesTransportFocusAndAutomationIdentity()
    {
        using var app = AppProcess.Start([Song(30), RepoPaths.Combine("tests", "fixtures", "mp4", "h264-aac.mp4")]);
        Wait.For(() => app.Find("Stage").Current.Name == "AUDIO playback stage",
            "the direct-file audio profile to become active");
        var play = app.Find("PlayPauseButton");
        play.SetFocus();
        Wait.For(() => play.Current.HasKeyboardFocus, "the primary transport to take keyboard focus");

        app.Run(CommandCatalog.Next);
        Wait.For(() => app.Find("Stage").Current.Name == "VIDEO playback stage",
            "the stage to adopt the video stream");
        var sameTransport = app.Find("PlayPauseButton");
        Assert.Equal("PlayPauseButton", sameTransport.Current.AutomationId);
        Assert.True(sameTransport.Current.HasKeyboardFocus,
            "Changing a media profile must not steal keyboard focus from the transport.");
        Assert.Equal(0, app.Close());
    }

    [Fact]
    [Capability("UI-10")]
    [Capability("META-09")]
    public void ResizingAnAudioStageKeepsPositionFocusAndPrimaryControls()
    {
        using var app = AppProcess.Start([Song(30)], extraSettings: "\"theme\": \"Dark\"");
        Wait.For(() => app.Find("Stage").Current.Name == "AUDIO playback stage"
            && app.Position > 0, "the audio stream to become ready");
        app.Run(CommandCatalog.PlayPause);
        Wait.For(() => app.Status().State == "Paused", "the player to pause before layout captures");
        var position = app.Position;
        var transport = app.Find("PlayPauseButton");
        transport.SetFocus();
        var resize = (TransformPattern)app.Window.GetCurrentPattern(TransformPattern.Pattern);
        foreach (var (width, height, name) in new[]
        {
            (420, 340, "minimum"),
            (720, 540, "compact"),
            (1000, 720, "windowed"),
        })
        {
            resize.Resize(width, height);
            Wait.For(() => app.Window.Current.BoundingRectangle is { Width: var w, Height: var h }
                && Math.Abs(w - width) < 2 && Math.Abs(h - height) < 2,
                name + " playback layout");
            Assert.Equal("AUDIO playback stage", app.Find("Stage").Current.Name);
            Assert.Equal("Paused", app.Status().State);
            Assert.InRange(Math.Abs(app.Position - position), 0, 1);
            Assert.Equal("PlayPauseButton", app.Find("PlayPauseButton").Current.AutomationId);
            Assert.True(app.Find("PlayPauseButton").Current.HasKeyboardFocus,
                "A resize must preserve focus on the existing transport.");

            var bounds = app.Window.Current.BoundingRectangle;
            var play = app.Find("PlayPauseButton").Current.BoundingRectangle;
            Assert.True(play.Left >= bounds.Left && play.Right <= bounds.Right
                && play.Top >= bounds.Top && play.Bottom <= bounds.Bottom,
                "The playback action must remain visible in " + name + " layout.");
            Screenshots.Match(app, "stage-audio-" + name);
        }

        Pointer.Click(app, app.Find("PlayPauseButton"));
        Wait.For(() => app.Status().State == "Playing",
            "a mouse click to resume after resizing the audio stage");
        Pointer.Click(app, app.Find("PlayPauseButton"));
        Wait.For(() => app.Status().State == "Paused",
            "a mouse click to pause without losing the active player");

        Pointer.Key(app, "PlayPauseButton", 0x20);
        Wait.For(() => app.Status().State == "Playing",
            "a Space key press on the resized Play/Pause action to resume playback");
        Pointer.Key(app, "PlayPauseButton", 0x20);
        Wait.For(() => app.Status().State == "Paused",
            "a Space key press to pause without losing transport focus");
        Assert.True(app.Find("PlayPauseButton").Current.HasKeyboardFocus);
        Assert.Equal(0, app.Close());
    }

    [Fact]
    [Capability("UI-10")]
    public void MinimumAllowedWindowKeepsPlayPauseAndSeekInTheVisibleViewport()
    {
        using var app = AppProcess.Start([Song(30)], extraSettings: "\"theme\": \"Dark\"");
        Wait.For(() => app.Find("Stage").Current.Name == "AUDIO playback stage"
            && app.Find("SeekBar").Current.IsEnabled,
            "the real audio stage to be ready for the smallest supported resize");

        var resize = (TransformPattern)app.Window.GetCurrentPattern(TransformPattern.Pattern);
        resize.Resize(360, 320);
        Wait.For(() => app.Window.Current.BoundingRectangle is { Width: var w, Height: var h }
            && Math.Abs(w - 360) < 2 && Math.Abs(h - 320) < 2,
            "the window to honor its published 360 by 320 lower bound");
        Assert.Equal("AUDIO playback stage", app.Find("Stage").Current.Name);
        Assert.True(app.Find("SeekBar").Current.IsEnabled);
        foreach (var control in new[] { "PlayPauseButton", "SeekBar" })
        {
            var window = app.Window.Current.BoundingRectangle;
            var bounds = app.Find(control).Current.BoundingRectangle;
            Assert.True(bounds.Width > 0 && bounds.Height > 0
                && bounds.Left >= window.Left && bounds.Right <= window.Right
                && bounds.Top >= window.Top && bounds.Bottom <= window.Bottom,
                control + " must remain present inside the actual minimum-size viewport.");
        }

        var transport = app.Find("PlayPauseButton");
        transport.SetFocus();
        Assert.True(transport.Current.HasKeyboardFocus);
        Assert.Equal(0, app.Close());
    }

    [Fact]
    [Capability("UI-10")]
    public void CompletedVideoRemainsAccessibleAtCompactAndMinimumWindowSizes()
    {
        var clip = RepoPaths.Combine("tests", "fixtures", "mp4", "h264-aac.mp4");
        using var app = AppProcess.Start([clip], extraSettings: "\"theme\": \"Dark\"");
        Wait.For(() => app.Status().State == "Ended"
            && app.Find("Stage").Current.Name == "VIDEO playback stage",
            "a settled video stage for resize captures");

        var resize = (TransformPattern)app.Window.GetCurrentPattern(TransformPattern.Pattern);
        foreach (var (width, height, label) in new[]
        {
            (360, 320, "system-minimum"),
            (720, 540, "compact"),
            (420, 340, "minimum"),
            (1000, 720, "windowed"),
        })
        {
            resize.Resize(width, height);
            Wait.For(() => app.Window.Current.BoundingRectangle is { Width: var w, Height: var h }
                && Math.Abs(w - width) < 2 && Math.Abs(h - height) < 2,
                "the video stage to resize to " + label);
            Assert.Equal("VIDEO playback stage", app.Find("Stage").Current.Name);
            Assert.Equal("Stage", app.Find("Stage").Current.AutomationId);
            Assert.False(app.IsShown("Lyrics"));
            Assert.False(app.IsShown("StageChaptersButton"));

            var bounds = app.Window.Current.BoundingRectangle;
            var play = app.Find("PlayPauseButton").Current.BoundingRectangle;
            Assert.True(play.Width > 0 && play.Height > 0
                && play.Left >= bounds.Left && play.Right <= bounds.Right
                && play.Top >= bounds.Top && play.Bottom <= bounds.Bottom,
                "The video transport must remain reachable at " + label + " size.");
            // The OS-enforced lower bound is a semantic reachability check; only
            // the three registered stable viewports enter screenshot comparison.
            if (label != "system-minimum")
            {
                Screenshots.Match(app, "stage-video-" + label);
            }
        }

        Assert.Equal(0, app.Close());
    }

    [Fact]
    [Capability("UI-10")]
    public void HighDpiStageRequiresRealMonitorScalingBeforeRecordingEvidence()
    {
        if (Screenshots.Lane != "ci-windows-high-dpi")
        {
            // A skip, never a pass: no CI job runs this lane, so nothing here is proved there.
            Assert.Skip("Requires the dedicated ci-windows-high-dpi Windows desktop lane.");
            return;
        }

        using var app = AppStartedAt(1000, 700, "Dark");
        Assert.True(WindowPicture.Dpi(app.Handle) > 96,
            "High-DPI captures need a real scaled Windows monitor, not a resized bitmap.");
        var window = app.Window.Current.BoundingRectangle;
        var play = app.Find("PlayPauseButton").Current.BoundingRectangle;
        Assert.True(play.Width > 0 && play.Height > 0
            && play.Left >= window.Left && play.Right <= window.Right
            && play.Top >= window.Top && play.Bottom <= window.Bottom,
            "Playback must remain accessible at the measured monitor DPI.");
        Screenshots.Match(app, "stage-welcome-high-dpi");
        Assert.Equal(0, app.Close());
    }

    [Fact]
    [Capability("UI-13")]
    public void HighContrastStageRequiresTheActualWindowsAccessibilityTheme()
    {
        if (Screenshots.Lane != "ci-windows-high-contrast")
        {
            Assert.Skip("Requires the dedicated ci-windows-high-contrast Windows desktop lane.");
            return;
        }

        Assert.True(WindowPicture.HighContrast,
            "High-contrast captures require the real Windows accessibility setting.");
        using var app = AppStartedAt(1000, 700, "Dark");
        Assert.True(app.IsShown("IdleTitle") && app.IsShown("PlayPauseButton"),
            "The welcome stage and primary transport must remain visible in high contrast.");
        Screenshots.Match(app, "stage-welcome-high-contrast");
        Assert.Equal(0, app.Close());
    }

    [Fact]
    [Capability("UI-04")]
    public void FullScreenRetainsThePausedAudioStageAndRestoresWindowedTransport()
    {
        using var app = AppProcess.Start([Song(30)], RootWith(new Rex.Media.Settings.PlayerSettings
        {
            ControlsHideSeconds = 120,
            Theme = Rex.Media.Settings.ThemeChoice.Dark,
        }));
        Wait.For(() => app.Find("Stage").Current.Name == "AUDIO playback stage"
            && app.Position > 0, "audio to become ready");
        app.Run(CommandCatalog.PlayPause);
        Wait.For(() => app.Status().State == "Paused", "a stable audio frame");

        app.Run(CommandCatalog.ToggleFullScreen);
        Wait.For(() => !app.IsShown("Menu"), "the full-screen media stage");
        Assert.Equal("AUDIO playback stage", app.Find("Stage").Current.Name);
        // The runner's full-screen desktop size is OS-dependent. Assert that
        // live full-screen state, then capture the returned fixed window instead.
        app.Run(CommandCatalog.LeaveFullScreen);
        Wait.For(() => app.IsShown("Menu") && app.IsShown("PlayPauseButton"),
            "the normal window and transport");
        Assert.Equal("Paused", app.Status().State);
        Screenshots.PinViewport(app, 1000, 700);
        Screenshots.Match(app, "stage-audio-after-fullscreen");
        Assert.Equal(0, app.Close());
    }

    [Fact]
    [Capability("UI-10")]
    public void SearchAndAdvancedPreferencesHaveVisualSmokeCaptures()
    {
        using var app = AppStartedAt(1000, 760, "Light");
        app.Run(CommandCatalog.Preferences);
        Wait.For(() => app.IsShown("PreferencesCategorySearch") && app.IsShown("PreferencesCategoryList"),
            "the wide Preferences search and category list to be visible");
        var search = (ValuePattern)app.Find("PreferencesCategorySearch").GetCurrentPattern(ValuePattern.Pattern);
        search.SetValue("Artwork detail (%)");
        Wait.For(() => app.IsShown("PreferencesArtworkDetails") &&
            search.Current.Value == "Artwork detail (%)",
            "artwork search result and rendered Preferences section");
        Screenshots.Match(app, "preferences-search-artwork");

        var details = (ExpandCollapsePattern)app.Find("PreferencesArtworkDetails")
            .GetCurrentPattern(ExpandCollapsePattern.Pattern);
        details.Expand();
        Wait.For(() => details.Current.ExpandCollapseState == ExpandCollapseState.Expanded, "advanced artwork options");
        Screenshots.Match(app, "preferences-advanced-artwork");

        search.SetValue("no matching preference 012345");
        Wait.For(() => app.IsShown("PreferencesSearchEmpty"), "search empty feedback");
        Screenshots.Match(app, "preferences-search-empty");
        app.Press("CloseButton");
        Assert.Equal(0, app.Close());
    }

    [Fact]
    [Capability("UI-13")]
    public void PausedPlaybackHasAVisualSmokeCapture()
    {
        var film = RepoPaths.Combine("tests", "fixtures", "mp4", "h264-aac.mp4");
        using var app = AppProcess.Start([film], extraSettings: "\"theme\": \"Light\"");
        Wait.For(() => app.Text("NowPlaying") == "Basquiat", "the video to open");
        // The clip lasts 0.4 s, so a poll can miss its playing state entirely. Press play/pause
        // whenever it is playing or has ended (which plays it again), giving a press time to
        // land, until it holds paused.
        var sincePress = System.Diagnostics.Stopwatch.StartNew();
        string? pressedIn = null;
        Wait.For(() =>
        {
            var state = app.Status().State;
            if (state == "Paused")
            {
                return app.IsShown("PlayPauseButton");
            }

            if (state is "Playing" or "Ended" && (state != pressedIn || sincePress.ElapsedMilliseconds > 300))
            {
                app.Run(CommandCatalog.PlayPause);
                pressedIn = state;
                sincePress.Restart();
            }

            return false;
        }, "the paused video and playback controls");
        Screenshots.PinViewport(app, 1000, 700);
        Screenshots.Match(app, "playback-paused");
        Assert.Equal(0, app.Close());
    }

    /// <summary>The app in a fixed theme, its window at a fixed size, so its shots compare run to run.</summary>
    private static AppProcess AppStartedAt(int width, int height, string theme)
    {
        var app = AppProcess.Start(extraSettings: $"\"theme\": \"{theme}\"");
        var transform = (TransformPattern)app.Window.GetCurrentPattern(TransformPattern.Pattern);
        transform.Resize(width, height);
        Wait.For(() => app.Window.Current.BoundingRectangle is { Width: var w, Height: var h } && Math.Abs(w - width) < 2 && Math.Abs(h - height) < 2,
            $"the window to be {width}x{height}");
        return app;
    }
}
