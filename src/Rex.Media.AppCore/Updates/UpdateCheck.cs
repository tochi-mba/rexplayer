using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using Rex.Media.Settings;

namespace Rex.Media.AppCore.Updates;

/// <summary>A newer version and where its installer and checksum are.</summary>
public sealed record UpdateOffer(Version Version, Uri Installer, Uri Checksum, Uri ReleasePage, string InstallerName)
{
    /// <summary>The installer's size in bytes as the release states it; 0 when it does not say.</summary>
    public long Size { get; init; }

    /// <summary>The release notes, tidied by <see cref="ReleaseNotes.Clean"/>.</summary>
    public string Notes { get; init; } = "";

    /// <summary>The notes say this release changes something the user should hear about before it installs.</summary>
    public bool NeedsAttention { get; init; }
}

/// <summary>
/// The updater's decisions (TOOL-09), apart from the downloading: whether a check is due, what the
/// latest release offers, and whether a downloaded installer is the one the release published. The
/// app does the network and process work; nothing here touches either.
/// </summary>
public static class UpdateCheck
{
    /// <summary>The release the updater asks about: this repository's latest, never a pre-release.</summary>
    public static readonly Uri LatestRelease = new("https://api.github.com/repos/tochi-mba/rexplayer/releases/latest");

    /// <summary>Whether a check is due under <paramref name="cadence"/>, given the last one.</summary>
    /// <remarks>
    /// A last check later than now means the clock was put back: waiting for it to catch up could
    /// mean no check for weeks, so a check is due.
    /// </remarks>
    public static bool IsDue(UpdateCadence cadence, DateTimeOffset? lastCheck, DateTimeOffset now) => cadence switch
    {
        UpdateCadence.Daily => lastCheck is not { } last || last > now.AddHours(1) || now - last >= TimeSpan.FromDays(1),
        UpdateCadence.Weekly => lastCheck is not { } last || last > now.AddHours(1) || now - last >= TimeSpan.FromDays(7),
        _ => false,
    };

    /// <summary>
    /// Whether <paramref name="link"/> is an HTTPS address on github.com under this repository's
    /// <paramref name="path"/>. The release description is data from the network: the installer,
    /// its checksum and the page the app opens in the browser are taken from it only when they
    /// point here, on every platform.
    /// </summary>
    public static bool IsPublished(Uri link, string path)
    {
        ArgumentNullException.ThrowIfNull(link);
        ArgumentNullException.ThrowIfNull(path);
        return link.Scheme == Uri.UriSchemeHttps
            && link.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase)
            && link.AbsolutePath.StartsWith(path, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// The stand-in release feed an environment variable names, accepted only on this computer
    /// (a loopback address): the update smoke test serves one there. Anything else is ignored, so
    /// a shipped build cannot be pointed at another server's releases.
    /// </summary>
    public static Uri? StandInFeed(string? value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var feed) && feed.IsLoopback
            && (feed.Scheme == Uri.UriSchemeHttp || feed.Scheme == Uri.UriSchemeHttps)
            ? feed : null;

    /// <summary>
    /// The offer in the GitHub API's description of the latest release, when it is newer than
    /// <paramref name="current"/> and carries an installer with its checksum; null otherwise, and
    /// for anything that is not such a description. With <paramref name="trustedOrigin"/> (the
    /// origin of a feed the operator chose over the published one, for driving the updater against
    /// a stand-in release server), assets are accepted from that origin alone.
    /// </summary>
    public static UpdateOffer? Offer(string releaseJson, string current, string? assetName = null, Uri? trustedOrigin = null)
    {
        ArgumentNullException.ThrowIfNull(releaseJson);
        if (!TryVersion(current, out var running))
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(releaseJson);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("tag_name", out var tag) || tag.ValueKind != JsonValueKind.String
                || !TryVersion(tag.GetString()!.TrimStart('v'), out var latest) || latest <= running
                || (root.TryGetProperty("prerelease", out var pre) && pre.ValueKind == JsonValueKind.True)
                || !root.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array)
            {
                return null;
            }

            var installerName = assetName ?? $"rexplayer-Setup-{latest}.exe";
            Uri? installer = null, checksum = null;
            long size = 0;
            foreach (var asset in assets.EnumerateArray())
            {
                if (asset.TryGetProperty("name", out var name) && asset.TryGetProperty("browser_download_url", out var url)
                    && Uri.TryCreate(url.GetString(), UriKind.Absolute, out var link)
                    && (trustedOrigin is not null
                        ? link.Scheme == trustedOrigin.Scheme && link.Host.Equals(trustedOrigin.Host, StringComparison.OrdinalIgnoreCase)
                            && link.Port == trustedOrigin.Port
                        : IsPublished(link, "/tochi-mba/rexplayer/releases/download/")))
                {
                    if (name.GetString() == installerName)
                    {
                        installer = link;
                        size = asset.TryGetProperty("size", out var bytes) && bytes.ValueKind == JsonValueKind.Number && bytes.TryGetInt64(out var stated) ? Math.Max(0, stated) : 0;
                    }

                    checksum = name.GetString() == installerName + ".sha256" ? link : checksum;
                }
            }

            var page = root.TryGetProperty("html_url", out var html) && html.ValueKind == JsonValueKind.String
                && Uri.TryCreate(html.GetString(), UriKind.Absolute, out var htmlUri) && IsPublished(htmlUri, "/tochi-mba/rexplayer/releases/")
                ? htmlUri
                : new Uri("https://github.com/tochi-mba/rexplayer/releases/latest");
            var notes = root.TryGetProperty("body", out var body) && body.ValueKind == JsonValueKind.String ? ReleaseNotes.Clean(body.GetString()!, latest.ToString()) : "";
            return installer is null || checksum is null ? null : new UpdateOffer(latest, installer, checksum, page, installerName)
            {
                Size = size,
                Notes = notes,
                NeedsAttention = NeedsAttention(notes),
            };
        }
        catch (JsonException)
        {
            return null;
        }
        catch (InvalidOperationException)
        {
            // A property of the wrong kind (a number where a name belongs): not a release we can trust.
            return null;
        }
    }

    /// <summary>
    /// Whether <paramref name="installer"/> matches the checksum file's hash for
    /// <paramref name="installerName"/> ("hash  name", or the hash alone), ignoring case.
    /// </summary>
    public static bool Verify(Stream installer, string checksumFile, string installerName)
    {
        ArgumentNullException.ThrowIfNull(installer);
        ArgumentNullException.ThrowIfNull(checksumFile);
        var expected = checksumFile.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(line => line.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            .Where(parts => parts.Length == 1 || parts[1].TrimStart('*') == installerName)
            .Select(parts => parts[0])
            .FirstOrDefault();
        if (expected is not { Length: 64 })
        {
            return false;
        }

        return string.Equals(Convert.ToHexString(SHA256.HashData(installer)), expected, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Whether release notes ask for the user's attention before installing: a release that says it
    /// has a breaking change or needs action is never installed without asking.
    /// </summary>
    public static bool NeedsAttention(string notes)
    {
        ArgumentNullException.ThrowIfNull(notes);
        return AttentionWords.Any(word => notes.Contains(word, StringComparison.OrdinalIgnoreCase));
    }

    private static readonly string[] AttentionWords = ["breaking change", "requires attention", "action required", "[attention]"];

    internal static bool TryVersion(string? text, out Version version)
    {
        version = new Version();
        var parts = text?.Split('.') ?? [];
        if (parts.Length != 3 || !parts.All(part => int.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out _)))
        {
            return false;
        }

        version = new Version(int.Parse(parts[0], CultureInfo.InvariantCulture), int.Parse(parts[1], CultureInfo.InvariantCulture), int.Parse(parts[2], CultureInfo.InvariantCulture));
        return true;
    }
}
