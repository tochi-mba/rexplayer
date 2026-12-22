using System.Security.Cryptography;
using Rex.Media.AppCore.Player;
using Rex.Media.AppCore.Updates;
using Rex.Media.Engine;
using Rex.Media.IO;
using Rex.Media.Settings;
using Rex.Media.TestKit;
using static Rex.Media.Tests.AppCore.ControllerHarness;

namespace Rex.Media.Tests.AppCore;

public sealed class UpdateAndResumeTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 10, 8, 12, 0, 0, TimeSpan.Zero);

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "rexplayer-resume-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    private static string Release(string tag, bool prerelease = false, string? installer = null) => $$"""
        {
          "tag_name": "{{tag}}",
          "prerelease": {{(prerelease ? "true" : "false")}},
          "html_url": "https://github.com/tochi-mba/rexplayer/releases/tag/{{tag}}",
          "assets": [
            { "name": "{{installer ?? $"rexplayer-Setup-{tag.TrimStart('v')}.exe"}}", "browser_download_url": "https://github.com/tochi-mba/rexplayer/releases/download/v0.4.0/setup.exe" },
            { "name": "rexplayer-Setup-{{tag.TrimStart('v')}}.exe.sha256", "browser_download_url": "https://github.com/tochi-mba/rexplayer/releases/download/v0.4.0/setup.exe.sha256" },
            { "name": "notes.txt", "browser_download_url": "not a link" }
          ]
        }
        """;

    [Theory]
    [InlineData(UpdateCadence.Off, null, false)]
    [InlineData(UpdateCadence.Daily, null, true)]
    [InlineData(UpdateCadence.Daily, 23.0, false)]
    [InlineData(UpdateCadence.Daily, 24.0, true)]
    [InlineData(UpdateCadence.Weekly, 24.0 * 6, false)]
    [InlineData(UpdateCadence.Weekly, 24.0 * 7, true)]
    [InlineData(UpdateCadence.Weekly, null, true)]
    [InlineData(UpdateCadence.Daily, -0.5, false)]
    [InlineData(UpdateCadence.Daily, -2.0, true)]
    [InlineData(UpdateCadence.Weekly, -24.0 * 30, true)]
    public void AChecksIsDueOnlyWhenTheCadenceSays(UpdateCadence cadence, double? hoursAgo, bool due)
    {
        Assert.Equal(due, UpdateCheck.IsDue(cadence, hoursAgo is { } h ? Now.AddHours(-h) : null, Now));
    }

    [Fact]
    [Capability("TOOL-09")]
    public void ANewerReleaseWithItsInstallerAndChecksumIsOffered()
    {
        var offer = UpdateCheck.Offer(Release("v0.4.0"), "0.3.1");

        Assert.Equal(new Version(0, 4, 0), offer!.Version);
        Assert.Equal("rexplayer-Setup-0.4.0.exe", offer.InstallerName);
        Assert.Equal("https://github.com/tochi-mba/rexplayer/releases/download/v0.4.0/setup.exe", offer.Installer.ToString());
        Assert.Equal("https://github.com/tochi-mba/rexplayer/releases/download/v0.4.0/setup.exe.sha256", offer.Checksum.ToString());
        Assert.Equal("https://github.com/tochi-mba/rexplayer/releases/tag/v0.4.0", offer.ReleasePage.ToString());
        Assert.Equal("https://api.github.com/repos/tochi-mba/rexplayer/releases/latest", UpdateCheck.LatestRelease.ToString());
    }

    [Fact]
    [Capability("TOOL-09")]
    public void AnOfferTakesItsLinksOnlyFromThisRepositorysReleases()
    {
        // The release description is data from the network. An installer, a checksum or a release
        // page anywhere but this repository's releases on github.com is not an offer on any platform.
        const string Published = "https://github.com/tochi-mba/rexplayer/releases/download/v0.4.0/setup.exe";
        Assert.NotNull(UpdateCheck.Offer(Release("v0.4.0"), "0.3.1"));
        foreach (var elsewhere in new[]
        {
            "https://example.com/setup.exe",
            "http://github.com/tochi-mba/rexplayer/releases/download/v0.4.0/setup.exe",
            "https://github.com.example/tochi-mba/rexplayer/releases/download/v0.4.0/setup.exe",
            "https://github.com/someone-else/rexplayer/releases/download/v0.4.0/setup.exe",
            "file:///C:/setup.exe",
        })
        {
            Assert.Null(UpdateCheck.Offer(Release("v0.4.0").Replace(Published + "\"", elsewhere + "\"", StringComparison.Ordinal), "0.3.1"));
            Assert.Null(UpdateCheck.Offer(Release("v0.4.0").Replace(Published + ".sha256", elsewhere + ".sha256", StringComparison.Ordinal), "0.3.1"));
        }

        // A release page elsewhere, or one that is not a link, falls back to the repository's own.
        foreach (var page in new[] { "\"https://example.com/releases/tag/v0.4.0\"", "\"calculator:\"", "\"http://github.com/tochi-mba/rexplayer/releases/tag/v0.4.0\"", "7" })
        {
            var offer = UpdateCheck.Offer(Release("v0.4.0").Replace("\"https://github.com/tochi-mba/rexplayer/releases/tag/v0.4.0\"", page, StringComparison.Ordinal), "0.3.1")!;
            Assert.Equal("https://github.com/tochi-mba/rexplayer/releases/latest", offer.ReleasePage.ToString());
        }

        Assert.Throws<ArgumentNullException>(() => UpdateCheck.IsPublished(null!, "/"));
        Assert.Throws<ArgumentNullException>(() => UpdateCheck.IsPublished(new Uri("https://github.com/"), null!));
    }

    [Theory]
    [Capability("TOOL-09")]
    [InlineData("http://127.0.0.1:8123/release.json", true)]
    [InlineData("http://localhost:8123/release.json", true)]
    [InlineData("https://[::1]/release.json", true)]
    [InlineData("https://updates.example/release.json", false)]
    [InlineData("http://192.168.1.20/release.json", false)]
    [InlineData("file:///tmp/release.json", false)]
    [InlineData("ftp://127.0.0.1/release.json", false)]
    [InlineData("release.json", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void AStandInFeedIsAcceptedOnlyOnThisComputer(string? value, bool accepted)
    {
        Assert.Equal(accepted, UpdateCheck.StandInFeed(value) is not null);
    }

    [Fact]
    [Capability("SEC-05")]
    public void AUniversalMacReleaseMustHaveBothPinnedAssets()
    {
        const string json = """
            {
              "tag_name": "v0.40.0",
              "assets": [
                { "name": "rexplayer-mac-universal.zip",
                  "browser_download_url": "https://github.com/tochi-mba/rexplayer/releases/download/v0.40.0/rexplayer-mac-universal.zip",
                  "size": 98765 },
                { "name": "rexplayer-mac-universal.zip.sha256",
                  "browser_download_url": "https://github.com/tochi-mba/rexplayer/releases/download/v0.40.0/rexplayer-mac-universal.zip.sha256" }
              ]
            }
            """;
        var offer = UpdateCheck.Offer(json, "0.39.0", "rexplayer-mac-universal.zip");
        Assert.NotNull(offer);
        Assert.Equal(98765, offer.Size);
        Assert.Equal("rexplayer-mac-universal.zip", offer.InstallerName);
        Assert.Equal(new Version(0, 40, 0), offer.Version);
        Assert.Null(UpdateCheck.Offer(json.Replace(
            "github.com/tochi-mba/rexplayer/releases/download",
            "untrusted.example/tochi-mba/rexplayer/releases/download", StringComparison.Ordinal),
            "0.39.0", "rexplayer-mac-universal.zip"));
        Assert.Null(UpdateCheck.Offer(json.Replace(
            "rexplayer-mac-universal.zip.sha256", "unrelated.sha256", StringComparison.Ordinal),
            "0.39.0", "rexplayer-mac-universal.zip"));
        Assert.Null(UpdateCheck.Offer(json, "0.40.0", "rexplayer-mac-universal.zip"));
    }

    [Fact]
    [Capability("SEC-05")]
    public void ATrustedFeedOriginAcceptsItsOwnAssetsAlone()
    {
        const string json = """
            {
              "tag_name": "v0.40.0",
              "assets": [
                { "name": "rexplayer-mac-universal.zip",
                  "browser_download_url": "http://127.0.0.1:8123/rexplayer-mac-universal.zip",
                  "size": 98765 },
                { "name": "rexplayer-mac-universal.zip.sha256",
                  "browser_download_url": "http://127.0.0.1:8123/rexplayer-mac-universal.zip.sha256" }
              ]
            }
            """;
        var origin = new Uri("http://127.0.0.1:8123/");
        var offer = UpdateCheck.Offer(json, "0.39.0", "rexplayer-mac-universal.zip", origin);
        Assert.NotNull(offer);
        Assert.Equal("http://127.0.0.1:8123/rexplayer-mac-universal.zip", offer.Installer.ToString());

        // The stand-in origin narrows trust: another host, another port, another scheme, and even
        // the published release host are all refused while it is set.
        Assert.Null(UpdateCheck.Offer(json.Replace("127.0.0.1:8123/rexplayer-mac-universal.zip\"",
            "other.example:8123/rexplayer-mac-universal.zip\"", StringComparison.Ordinal),
            "0.39.0", "rexplayer-mac-universal.zip", origin));
        Assert.Null(UpdateCheck.Offer(json, "0.39.0", "rexplayer-mac-universal.zip", new Uri("http://127.0.0.1:9999/")));
        Assert.Null(UpdateCheck.Offer(json, "0.39.0", "rexplayer-mac-universal.zip", new Uri("https://127.0.0.1:8123/")));
        Assert.Null(UpdateCheck.Offer(json.Replace("http://127.0.0.1:8123/rexplayer-mac-universal.zip\"",
            "https://github.com/tochi-mba/rexplayer/releases/download/v0.40.0/rexplayer-mac-universal.zip\"", StringComparison.Ordinal),
            "0.39.0", "rexplayer-mac-universal.zip", origin));
    }

    [Fact]
    public void AnOfferCarriesTheInstallersSizeAndTheReleaseNotes()
    {
        var release = Release("v0.4.0")
            .Replace("\"browser_download_url\": \"https://github.com/tochi-mba/rexplayer/releases/download/v0.4.0/setup.exe\" }", "\"browser_download_url\": \"https://github.com/tochi-mba/rexplayer/releases/download/v0.4.0/setup.exe\", \"size\": 1234 }", StringComparison.Ordinal)
            .Replace("\"prerelease\"", "\"body\": \"## What's Changed\\n* **Faster** start by @someone in https://github.com/x/pull/1\\n\\nBreaking change: settings move.\",\n  \"prerelease\"", StringComparison.Ordinal);
        var offer = UpdateCheck.Offer(release, "0.3.1")!;

        // The generated "What's Changed" heading and the credit go; the bold label stays a label.
        Assert.Equal(1234, offer.Size);
        Assert.Equal("- **Faster** start\nBreaking change: settings move.", offer.Notes);
        Assert.True(offer.NeedsAttention);

        var plain = UpdateCheck.Offer(Release("v0.4.0"), "0.3.1")!;
        Assert.Equal((0L, "", false), (plain.Size, plain.Notes, plain.NeedsAttention));
        Assert.Equal(0, UpdateCheck.Offer(Release("v0.4.0").Replace("\"browser_download_url\": \"https://github.com/tochi-mba/rexplayer/releases/download/v0.4.0/setup.exe\" }", "\"browser_download_url\": \"https://github.com/tochi-mba/rexplayer/releases/download/v0.4.0/setup.exe\", \"size\": \"big\" }", StringComparison.Ordinal), "0.3.1")!.Size);
    }

    [Fact]
    public void SomeReleaseNotesAskForAttention()
    {
        Assert.True(UpdateCheck.NeedsAttention("ACTION REQUIRED: back up"));
        Assert.True(UpdateCheck.NeedsAttention("[attention] read me"));
        Assert.False(UpdateCheck.NeedsAttention("Faster"));
        Assert.Throws<ArgumentNullException>(() => UpdateCheck.NeedsAttention(null!));
    }

    [Theory]
    [InlineData("v0.3.1", "0.3.1")]
    [InlineData("v0.3.0", "0.3.1")]
    [InlineData("v0.4.0", "not a version")]
    [InlineData("v0.4", "0.3.1")]
    public void NothingIsOfferedThatIsNotNewer(string tag, string current)
    {
        Assert.Null(UpdateCheck.Offer(Release(tag), current));
    }

    [Fact]
    public void ReleasesThatCannotBeTrustedAreNotOffered()
    {
        Assert.Null(UpdateCheck.Offer(Release("v0.4.0", prerelease: true), "0.3.1"));
        Assert.Null(UpdateCheck.Offer(Release("v0.4.0", installer: "something-else.exe"), "0.3.1"));
        Assert.Null(UpdateCheck.Offer("{ not json", "0.3.1"));
        Assert.Null(UpdateCheck.Offer("[]", "0.3.1"));
        Assert.Null(UpdateCheck.Offer("""{ "tag_name": 4 }""", "0.3.1"));
        Assert.Null(UpdateCheck.Offer("""{ "tag_name": "v0.4.0" }""", "0.3.1"));
        Assert.Null(UpdateCheck.Offer("""{ "tag_name": "v0.4.0", "assets": [ { "name": 5, "browser_download_url": "https://github.com/tochi-mba/rexplayer/releases/download/v0.4.0/setup.exe" } ] }""", "0.3.1"));
        Assert.Equal(
            "https://github.com/tochi-mba/rexplayer/releases/latest",
            UpdateCheck.Offer(Release("v0.4.0").Replace("\"html_url\": \"https://github.com/tochi-mba/rexplayer/releases/tag/v0.4.0\",", "", StringComparison.Ordinal), "0.3.1")!.ReleasePage.ToString());
        Assert.Throws<ArgumentNullException>(() => UpdateCheck.Offer(null!, "0.3.1"));
    }

    [Fact]
    [Capability("SEC-05")]
    public void OnlyAnInstallerMatchingItsPublishedChecksumIsRun()
    {
        var bytes = new byte[] { 1, 2, 3, 4 };
        var hash = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

        Assert.True(UpdateCheck.Verify(new MemoryStream(bytes), $"{hash}  rexplayer-Setup-0.4.0.exe\n", "rexplayer-Setup-0.4.0.exe"));
        Assert.True(UpdateCheck.Verify(new MemoryStream(bytes), $"{hash} *rexplayer-Setup-0.4.0.exe", "rexplayer-Setup-0.4.0.exe"));
        Assert.True(UpdateCheck.Verify(new MemoryStream(bytes), hash.ToUpperInvariant(), "rexplayer-Setup-0.4.0.exe"));
        Assert.False(UpdateCheck.Verify(new MemoryStream([9]), hash, "rexplayer-Setup-0.4.0.exe"));
        Assert.False(UpdateCheck.Verify(new MemoryStream(bytes), $"{hash}  other.exe", "rexplayer-Setup-0.4.0.exe"));
        Assert.False(UpdateCheck.Verify(new MemoryStream(bytes), "short", "rexplayer-Setup-0.4.0.exe"));
        Assert.Throws<ArgumentNullException>(() => UpdateCheck.Verify(null!, hash, "x"));
        Assert.Throws<ArgumentNullException>(() => UpdateCheck.Verify(new MemoryStream(), null!, "x"));
    }

    [Fact]
    [Capability("WIN-14")]
    public void TheResumeMarkerHoldsWhatWasPlayingUntilItIsCleared()
    {
        var path = Path.Combine(_folder, "resume.json");
        Assert.Null(ResumeMarker.Read(path));

        ResumeMarker.Write(path, new ResumePoint(@"C:\Music\Sungba.mp3", "Sungba", 83.5));
        ResumeMarker.Write(path, new ResumePoint(@"C:\Music\Sungba.mp3", "Sungba", 90));
        Assert.Equal(new ResumePoint(@"C:\Music\Sungba.mp3", "Sungba", 90), ResumeMarker.Read(path));

        ResumeMarker.Clear(path);
        Assert.Null(ResumeMarker.Read(path));
        Assert.False(File.Exists(path + AtomicFile.BackupSuffix));

        File.WriteAllText(path, "{ broken");
        Assert.Null(ResumeMarker.Read(path));
        File.WriteAllText(path, """{ "location": "", "title": "x", "positionSeconds": 1 }""");
        Assert.Null(ResumeMarker.Read(path));
        Assert.Throws<ArgumentNullException>(() => ResumeMarker.Write(path, null!));
    }

    [Fact]
    [Capability("WIN-14")]
    public void ResumingPlaysTheItemFromWhereItWas()
    {
        using var harness = new ControllerHarness(autoPlay: false);
        harness.Files["a.wav"] = Count(0, 8000 * 10);
        harness.Files["b.wav"] = Count(0, 400);
        harness.Controller.Open(["b.wav"]);

        harness.Controller.Resume("a.wav", TimeSpan.FromSeconds(4));
        harness.PumpUntil(c => c.State == SessionState.Ready && c.Item?.Title == "a");

        Assert.Equal(TimeSpan.FromSeconds(4), harness.Controller.Position);
        Assert.Equal(["a"], harness.Controller.Playlist.Items.Select(item => item.Title));
    }
}
