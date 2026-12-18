using System.Text.Json.Serialization;

namespace Rex.Media.AppCore.Remote;

/// <summary>Full mirrored UI and playback state published by rexplayer to Fire TVs and phones.</summary>
public sealed record CompanionState
{
    public int ProtocolVersion { get; init; } = 1;
    public required string HostName { get; init; }
    public required string AppVersion { get; init; }
    public string ActiveSurface { get; init; } = "stage";
    public string LibraryView { get; init; } = "Home";
    public string LibrarySearch { get; init; } = "";
    public string? LibraryGroup { get; init; }
    public string? LibrarySeason { get; init; }
    public bool PlaylistVisible { get; init; }
    public bool FullScreen { get; init; }
    public bool MinimalInterface { get; init; }
    public string Visualizer { get; init; } = "Spectrum";
    public bool ShowLyrics { get; init; } = true;
    public bool SubtitlesEnabled { get; init; } = true;
    public string OutputTarget { get; init; } = "desktop";
    public CompanionPlayback Playback { get; init; } = new();
    public IReadOnlyList<CompanionQueueItem> Queue { get; init; } = [];
    public IReadOnlyList<CompanionFolder> WatchedFolders { get; init; } = [];
    public IReadOnlyList<CompanionDevice> ConnectedDevices { get; init; } = [];
    public long Revision { get; init; }
    public long ServerTimeMs { get; init; }
}

/// <summary>Active media item and transport state mirrored across all connected screens.</summary>
public sealed record CompanionPlayback
{
    public string State { get; init; } = "Idle";
    public string? ItemId { get; init; }
    public string Title { get; init; } = "";
    public string? Artist { get; init; }
    public string? Album { get; init; }
    public string? Kind { get; init; }
    public bool HasVideo { get; init; }
    public double PositionSeconds { get; init; }
    public double DurationSeconds { get; init; }
    public bool CanSeek { get; init; }
    public double Speed { get; init; } = 1;
    public double Volume { get; init; } = 1;
    public bool Muted { get; init; }
    public string Repeat { get; init; } = "Off";
    public bool Shuffle { get; init; }
    public string? StreamUrl { get; init; }
    public string? ArtworkUrl { get; init; }
    public string? SubtitleUrl { get; init; }
    public string? ActiveLyricLine { get; init; }
    public string? OsdMessage { get; init; }
    public string? Failure { get; init; }
}

/// <summary>One item in the mirrored Up Next queue.</summary>
public sealed record CompanionQueueItem(
    int Index,
    string ItemId,
    string Title,
    string? Artist,
    string Kind,
    double? DurationSeconds,
    bool IsCurrent,
    string SourceDevice,
    string StreamUrl);

/// <summary>A desktop watched folder or a connected phone's shared folder.</summary>
public sealed record CompanionFolder(
    string Id,
    string Name,
    string DeviceId,
    string DeviceName,
    string DeviceKind,
    int ItemCount,
    bool Synced,
    bool ReadOnly);

/// <summary>One browsable media item from a watched folder (desktop or connected device).</summary>
public sealed record CompanionLibraryItem(
    string ItemId,
    string Title,
    string Subtitle,
    string? Artist,
    string? Album,
    string Kind,
    double? DurationSeconds,
    string FolderId,
    string DeviceId,
    string DeviceName,
    string StreamUrl,
    string? ArtworkUrl,
    string? SubtitleUrl,
    double Progress,
    bool IsPlaying,
    long SizeBytes);

/// <summary>Paired Fire TV or phone shown in desktop settings and on the Devices tab.</summary>
public sealed record CompanionDevice(
    string Id,
    string Name,
    string Kind,
    bool Online,
    DateTimeOffset PairedAt,
    DateTimeOffset LastSeen,
    int SharedFolderCount);

/// <summary>Command sent by a paired Fire TV or phone to rexplayer.</summary>
public sealed record CompanionCommand
{
    public required string Action { get; init; }
    public string? CommandId { get; init; }
    public string? ItemId { get; init; }
    public int? QueueIndex { get; init; }
    public double? PositionSeconds { get; init; }
    public double? Volume { get; init; }
    public bool? Muted { get; init; }
    public double? Speed { get; init; }
    public string? Surface { get; init; }
    public string? LibraryView { get; init; }
    public string? LibrarySearch { get; init; }
    public string? LibraryGroup { get; init; }
    public string? OutputTarget { get; init; }
    public string? FolderPath { get; init; }
    public bool Enqueue { get; init; }
    public string? TargetDeviceId { get; init; }
}

/// <summary>Manifest published by a phone's "My Folders" tab so the room can see its folders.</summary>
public sealed record PhoneFolderSyncRequest(
    string DeviceId,
    string DeviceName,
    IReadOnlyList<PhoneFolderEntry> Folders);

public sealed record PhoneFolderEntry(
    string Id,
    string Name,
    bool Shared,
    IReadOnlyList<PhoneFileEntry> Files);

public sealed record PhoneFileEntry(
    string Id,
    string Name,
    string Kind,
    long SizeBytes,
    string? MimeType,
    string? UploadedItemId);

public sealed record CompanionInfoResponse(
    int ProtocolVersion,
    string HostName,
    string AppVersion,
    bool RequiresPairing);

public sealed record PairRequest(string? Pin, string? Token, string? DeviceName, string? DeviceKind);

public sealed record PairResponse(bool Ok, string DeviceId, string DeviceName, string DeviceKind, string Token, string HostName);

public sealed record RevokeDeviceRequest(string DeviceId);

public sealed record LibraryBrowseResponse(
    int Total,
    IReadOnlyList<CompanionFolder> Folders,
    IReadOnlyList<CompanionLibraryItem> Items);

public sealed record UploadReply(
    bool Ok,
    string ItemId,
    string Title,
    string StreamUrl,
    string PlayOn);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(CompanionState))]
[JsonSerializable(typeof(CompanionPlayback))]
[JsonSerializable(typeof(CompanionCommand))]
[JsonSerializable(typeof(PhoneFolderSyncRequest))]
[JsonSerializable(typeof(CompanionInfoResponse))]
[JsonSerializable(typeof(PairRequest))]
[JsonSerializable(typeof(PairResponse))]
[JsonSerializable(typeof(RevokeDeviceRequest))]
[JsonSerializable(typeof(LibraryBrowseResponse))]
[JsonSerializable(typeof(UploadReply))]
[JsonSerializable(typeof(IReadOnlyList<CompanionDevice>))]
internal sealed partial class CompanionJson : JsonSerializerContext;
