using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Rex.Media.AppCore.Player;
using Rex.Media.Library;
using Rex.Media.Subtitles;

namespace Rex.Media.AppCore.Remote;

/// <summary>A registered media file that can be streamed safely by opaque ID.</summary>
public sealed record RegisteredMedia(
    string ItemId,
    string FilePath,
    string Title,
    string? Artist,
    string? Album,
    string Kind,
    double? DurationSeconds,
    string FolderId,
    string DeviceId,
    string DeviceName,
    long SizeBytes);

/// <summary>A phone-shared folder held in memory for cross-device browsing and playback.</summary>
internal sealed record SharedPhoneFolder(
    string FolderId,
    string Name,
    string DeviceId,
    string DeviceName,
    IReadOnlyList<PhoneFileEntry> Files);

/// <summary>
/// Maps opaque deterministic IDs to allowlisted desktop library files and phone-uploaded shared media.
/// Never accepts arbitrary OS filesystem paths from remote HTTP callers.
/// </summary>
public sealed class MediaRegistry
{
    public const string DesktopDeviceId = "desktop";
    private static readonly string[] CoverNames = ["cover.jpg", "cover.png", "folder.jpg", "folder.png", "poster.jpg", "poster.png"];

    private readonly object _gate = new();
    private readonly string _sharedRoot;
    private readonly Dictionary<string, RegisteredMedia> _byId = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _idByPath = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, SharedPhoneFolder> _phoneFolders = new(StringComparer.Ordinal);

    public MediaRegistry(string sharedRoot)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sharedRoot);
        _sharedRoot = Path.GetFullPath(sharedRoot);
    }

    public string SharedRoot => _sharedRoot;

    public static string ItemIdFor(string pathOrKey)
    {
        ArgumentNullException.ThrowIfNull(pathOrKey);
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(pathOrKey.Trim()));
        return "m_" + Convert.ToHexString(hash)[..16].ToLowerInvariant();
    }

    public static string FolderIdFor(string deviceId, string folderKey)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes($"{deviceId}:{folderKey}"));
        return "f_" + Convert.ToHexString(hash)[..12].ToLowerInvariant();
    }

    public string RegisterLocalFile(
        string filePath,
        string? title = null,
        string? artist = null,
        string? album = null,
        string kind = "Video",
        double? durationSeconds = null,
        string? folderId = null,
        string hostName = "Desktop",
        long sizeBytes = 0)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        var full = Path.GetFullPath(filePath);
        var id = ItemIdFor(full);
        var resolvedTitle = string.IsNullOrWhiteSpace(title) ? Path.GetFileNameWithoutExtension(full) : title;
        var resolvedFolder = folderId ?? FolderIdFor(DesktopDeviceId, Path.GetDirectoryName(full) ?? full);
        var entry = new RegisteredMedia(id, full, resolvedTitle, artist, album, kind, durationSeconds, resolvedFolder, DesktopDeviceId, hostName, sizeBytes);
        lock (_gate)
        {
            _byId[id] = entry;
            _idByPath[full] = id;
        }

        return id;
    }

    public void SyncFromLibrary(MediaLibrary library, string hostName)
    {
        ArgumentNullException.ThrowIfNull(library);
        var folders = library.Folders;
        foreach (var entry in library.Entries)
        {
            var matchedFolder = folders.FirstOrDefault(f => MediaLibrary.Holds(f, entry.Path)) ?? Path.GetDirectoryName(entry.Path) ?? entry.Path;
            var folderId = FolderIdFor(DesktopDeviceId, matchedFolder);
            RegisterLocalFile(
                entry.Path,
                entry.Title,
                entry.Artist,
                entry.Album,
                entry.Kind.ToString(),
                entry.Duration?.TotalSeconds,
                folderId,
                hostName,
                entry.Size);
        }
    }

    public void SyncPhoneFolders(PhoneFolderSyncRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var safeDevice = SanitizeSegment(request.DeviceId, "phone");
        var cleanDeviceName = string.IsNullOrWhiteSpace(request.DeviceName) ? "Phone" : request.DeviceName.Trim();
        lock (_gate)
        {
            foreach (var key in _phoneFolders.Keys.Where(k => _phoneFolders[k].DeviceId == safeDevice).ToList())
            {
                _phoneFolders.Remove(key);
            }

            foreach (var folder in request.Folders ?? [])
            {
                if (!folder.Shared)
                {
                    continue;
                }

                var fid = FolderIdFor(safeDevice, folder.Id);
                _phoneFolders[fid] = new SharedPhoneFolder(fid, folder.Name, safeDevice, cleanDeviceName, folder.Files ?? []);
            }
        }
    }

    public int SharedFolderCountFor(string deviceId)
    {
        var safeDevice = SanitizeSegment(deviceId, "phone");
        lock (_gate)
        {
            return _phoneFolders.Values.Count(f => f.DeviceId == safeDevice);
        }
    }

    public IReadOnlyList<CompanionFolder> GetPhoneFolders()
    {
        lock (_gate)
        {
            return [.. _phoneFolders.Values.Select(f => new CompanionFolder(
                f.FolderId,
                f.Name,
                f.DeviceId,
                f.DeviceName,
                "phone",
                f.Files.Count,
                Synced: true,
                ReadOnly: false))];
        }
    }

    public async Task<RegisteredMedia> SaveUploadedFileAsync(
        string deviceId,
        string deviceName,
        string folderId,
        string folderName,
        string fileName,
        Func<Stream, CancellationToken, Task> copyBodyToAsync,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(copyBodyToAsync);
        var safeDevice = SanitizeSegment(deviceId, "phone");
        var safeFolder = SanitizeSegment(folderId, "shared");
        var safeName = SanitizeFileName(fileName);
        var ext = Path.GetExtension(safeName);
        if (!IsAllowedMediaExtension(ext))
        {
            throw new InvalidDataException($"Unsupported media extension '{ext}'.");
        }

        var targetDir = Path.Combine(_sharedRoot, safeDevice, safeFolder);
        Directory.CreateDirectory(targetDir);
        var targetPath = Path.GetFullPath(Path.Combine(targetDir, safeName));

        await using (var fs = new FileStream(targetPath, FileMode.Create, FileAccess.Write, FileShare.None, 64 * 1024, useAsync: true))
        {
            await copyBodyToAsync(fs, cancellationToken).ConfigureAwait(false);
        }

        var info = new FileInfo(targetPath);
        var kind = (MediaFiles.LibraryKindOf(targetPath) ?? LibraryKind.Video).ToString();
        var fid = FolderIdFor(safeDevice, folderId);
        var id = ItemIdFor(targetPath);
        var media = new RegisteredMedia(
            id,
            targetPath,
            Path.GetFileNameWithoutExtension(safeName),
            null,
            folderName,
            kind,
            null,
            fid,
            safeDevice,
            string.IsNullOrWhiteSpace(deviceName) ? "Phone" : deviceName.Trim(),
            info.Length);

        lock (_gate)
        {
            _byId[id] = media;
            _idByPath[targetPath] = id;
        }

        return media;
    }

    public RegisteredMedia? Resolve(string? itemId)
    {
        if (string.IsNullOrWhiteSpace(itemId))
        {
            return null;
        }

        lock (_gate)
        {
            return _byId.GetValueOrDefault(itemId.Trim());
        }
    }

    public string? FindIdForPath(string? filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            return null;
        }

        var full = Path.GetFullPath(filePath);
        lock (_gate)
        {
            return _idByPath.GetValueOrDefault(full);
        }
    }

    public IReadOnlyList<RegisteredMedia> GetUploadedItems(string? folderId = null, string? deviceId = null)
    {
        lock (_gate)
        {
            return [.. _byId.Values
                .Where(m => m.DeviceId != DesktopDeviceId)
                .Where(m => folderId is null || m.FolderId == folderId)
                .Where(m => deviceId is null || m.DeviceId == deviceId)];
        }
    }

    public static string? FindArtworkPath(string mediaPath)
    {
        var dir = Path.GetDirectoryName(mediaPath);
        if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir))
        {
            return null;
        }

        foreach (var cover in CoverNames)
        {
            var candidate = Path.Combine(dir, cover);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    public static string? ReadWebVttSubtitles(string mediaPath)
    {
        var sidecars = SubtitleSidecars.Find(mediaPath);
        if (sidecars.Count == 0)
        {
            return null;
        }

        var chosen = sidecars[0].Path;
        var text = File.ReadAllText(chosen);
        var doc = SubtitleFile.Parse(text);
        if (doc.Format == SubtitleFormat.WebVtt)
        {
            return text;
        }

        var sb = new StringBuilder("WEBVTT\n\n");
        foreach (var cue in doc.Cues)
        {
            sb.Append(FormatVttTime(cue.Start))
                .Append(" --> ")
                .Append(FormatVttTime(cue.End))
                .Append('\n')
                .Append(cue.Text)
                .Append("\n\n");
        }

        return sb.ToString();
    }

    private static string FormatVttTime(TimeSpan t)
    {
        var totalHours = (int)t.TotalHours;
        return string.Create(CultureInfo.InvariantCulture, $"{totalHours:D2}:{t.Minutes:D2}:{t.Seconds:D2}.{t.Milliseconds:D3}");
    }

    private static bool IsAllowedMediaExtension(string ext) =>
        MediaFiles.LibraryKindOf("a" + ext) is not null;

    internal static string SanitizeSegment(string? raw, string fallback)
    {
        var clean = new string((raw ?? string.Empty).Trim().Where(ch => char.IsAsciiLetterOrDigit(ch) || ch is '-' or '_').ToArray());
        if (clean.Length == 0)
        {
            return fallback;
        }

        return clean.Length > 48 ? clean[..48] : clean;
    }

    internal static string SanitizeFileName(string? raw)
    {
        var name = Path.GetFileName((raw ?? string.Empty).Trim());
        var clean = new string(name.Where(ch => ch >= ' ' && ch is not '/' and not '\\' and not ':' and not '*' and not '?' and not '"' and not '<' and not '>' and not '|').ToArray());
        return string.IsNullOrWhiteSpace(clean) ? "media.bin" : clean;
    }
}
