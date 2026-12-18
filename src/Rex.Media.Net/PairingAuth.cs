// Spec: RFC 6265 (HTTP State Management Mechanism), RFC 6750 (Bearer Token Usage), NIST SP 800-63B (Rate Limiting).

using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Rex.Media.Net;

/// <summary>A Fire TV or phone that paired with rexplayer and holds a revocable per-device token.</summary>
public sealed record PairedDeviceRecord(
    string Id,
    string Name,
    string Kind,
    string TokenHash,
    DateTimeOffset PairedAt,
    DateTimeOffset LastSeen);

/// <summary>Result of validating a 6-digit pairing PIN attempt.</summary>
public enum PairAttemptOutcome
{
    Accepted,
    InvalidPin,
    RateLimited,
}

/// <summary>
/// Manages the 6-digit pairing PIN, QR session token, per-device bearer/cookie tokens,
/// constant-time verification, and PIN brute-force rate limiting.
/// </summary>
public sealed class PairingAuth
{
    public const string SessionCookieName = "rex_session";
    public const string TokenHeaderName = "X-Rex-Token";
    public const int CookieMaxAgeSeconds = 180 * 24 * 60 * 60;
    private const int MaxFailuresPerIp = 5;
    private const int PinRotateFailures = 10;
    private static readonly TimeSpan BaseLockout = TimeSpan.FromSeconds(30);

    private readonly object _gate = new();
    private readonly TimeProvider _time;
    private readonly Dictionary<IPAddress, IpAttemptState> _attempts = [];
    private readonly Dictionary<string, PairedDeviceRecord> _devices = new(StringComparer.Ordinal);
    private int _globalFailures;
    private int _nextDeviceNumber = 1;
    private string _qrToken;
    private string _pin;

    private sealed class IpAttemptState
    {
        public int Failures { get; set; }
        public DateTimeOffset LastAttempt { get; set; }
        public DateTimeOffset? BlockedUntil { get; set; }
    }

    public PairingAuth(IEnumerable<PairedDeviceRecord>? initialDevices = null, TimeProvider? time = null)
    {
        _time = time ?? TimeProvider.System;
        _qrToken = GenerateToken();
        _pin = GeneratePin();
        if (initialDevices is not null)
        {
            foreach (var device in initialDevices)
            {
                _devices[device.Id] = device;
                if (device.Id.StartsWith("dev-", StringComparison.Ordinal)
                    && int.TryParse(device.Id.AsSpan(4), out var num)
                    && num >= _nextDeviceNumber)
                {
                    _nextDeviceNumber = num + 1;
                }
            }
        }
    }

    public string Pin
    {
        get
        {
            lock (_gate)
            {
                return _pin;
            }
        }
    }

    public string QrToken
    {
        get
        {
            lock (_gate)
            {
                return _qrToken;
            }
        }
    }

    public IReadOnlyList<PairedDeviceRecord> Devices
    {
        get
        {
            lock (_gate)
            {
                return [.. _devices.Values.OrderBy(d => d.PairedAt)];
            }
        }
    }

    public string RegeneratePin()
    {
        lock (_gate)
        {
            _pin = GeneratePin();
            _globalFailures = 0;
            _attempts.Clear();
            return _pin;
        }
    }

    public string RegenerateQrToken()
    {
        lock (_gate)
        {
            _qrToken = GenerateToken();
            return _qrToken;
        }
    }

    public (PairAttemptOutcome Outcome, PairedDeviceRecord? Device, string? PlainToken) TryPairWithPin(
        IPAddress remoteAddress,
        string? candidatePin,
        string deviceName,
        string deviceKind)
    {
        ArgumentNullException.ThrowIfNull(remoteAddress);
        var now = _time.GetUtcNow();
        lock (_gate)
        {
            CleanupAttempts(now);
            if (_attempts.TryGetValue(remoteAddress, out var state) && state.BlockedUntil is { } until && now < until)
            {
                return (PairAttemptOutcome.RateLimited, null, null);
            }

            var trimmed = (candidatePin ?? string.Empty).Trim();
            if (ConstantTimeEquals(trimmed, _pin))
            {
                _attempts.Remove(remoteAddress);
                var (record, token) = RegisterDeviceLocked(deviceName, deviceKind, now);
                return (PairAttemptOutcome.Accepted, record, token);
            }

            if (state is null)
            {
                state = new IpAttemptState();
                _attempts[remoteAddress] = state;
            }

            state.LastAttempt = now;
            state.Failures++;
            if (state.Failures % MaxFailuresPerIp == 0)
            {
                var strikes = Math.Min(4, (state.Failures / MaxFailuresPerIp) - 1);
                state.BlockedUntil = now + TimeSpan.FromTicks(BaseLockout.Ticks << strikes);
            }

            _globalFailures++;
            if (_globalFailures >= PinRotateFailures)
            {
                _pin = GeneratePin();
                _globalFailures = 0;
            }

            return (PairAttemptOutcome.InvalidPin, null, null);
        }
    }

    public (PairedDeviceRecord Device, string PlainToken)? TryPairWithQrToken(
        string? candidateToken,
        string deviceName,
        string deviceKind)
    {
        var trimmed = (candidateToken ?? string.Empty).Trim();
        lock (_gate)
        {
            if (!ConstantTimeEquals(trimmed, _qrToken))
            {
                return null;
            }

            return RegisterDeviceLocked(deviceName, deviceKind, _time.GetUtcNow());
        }
    }

    public bool IsAuthorized(
        IReadOnlyDictionary<string, string> headers,
        IReadOnlyDictionary<string, string> query,
        out PairedDeviceRecord? device,
        out bool isQrSession)
    {
        ArgumentNullException.ThrowIfNull(headers);
        ArgumentNullException.ThrowIfNull(query);
        var token = ExtractToken(headers, query);
        return TryVerifyToken(token, out device, out isQrSession);
    }

    public bool TryVerifyToken(string? candidateToken, out PairedDeviceRecord? device, out bool isQrSession)
    {
        var trimmed = (candidateToken ?? string.Empty).Trim();
        if (trimmed.Length == 0)
        {
            device = null;
            isQrSession = false;
            return false;
        }

        var candidateHash = HashToken(trimmed);
        lock (_gate)
        {
            isQrSession = ConstantTimeEquals(trimmed, _qrToken);
            PairedDeviceRecord? matched = null;
            foreach (var entry in _devices.Values)
            {
                if (ConstantTimeEquals(candidateHash, entry.TokenHash))
                {
                    matched = entry;
                }
            }

            if (matched is not null)
            {
                var now = _time.GetUtcNow();
                if (now - matched.LastSeen >= TimeSpan.FromSeconds(30))
                {
                    matched = matched with { LastSeen = now };
                    _devices[matched.Id] = matched;
                }

                device = matched;
                return true;
            }

            device = null;
            return isQrSession;
        }
    }

    public bool RevokeDevice(string deviceId)
    {
        ArgumentNullException.ThrowIfNull(deviceId);
        lock (_gate)
        {
            return _devices.Remove(deviceId);
        }
    }

    public bool RenameDevice(string deviceId, string newName)
    {
        ArgumentNullException.ThrowIfNull(deviceId);
        ArgumentNullException.ThrowIfNull(newName);
        var clean = CleanName(newName, "Device");
        lock (_gate)
        {
            if (!_devices.TryGetValue(deviceId, out var existing))
            {
                return false;
            }

            _devices[deviceId] = existing with { Name = clean };
            return true;
        }
    }

    public string SerializeDevices() => JsonSerializer.Serialize(Devices, PairingJson.Default.IReadOnlyListPairedDeviceRecord);

    public static IReadOnlyList<PairedDeviceRecord> DeserializeDevices(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        try
        {
            return JsonSerializer.Deserialize(json, PairingJson.Default.IReadOnlyListPairedDeviceRecord) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    public static string FormatSessionCookie(string token) =>
        $"{SessionCookieName}={token}; Path=/; HttpOnly; SameSite=Strict; Max-Age={CookieMaxAgeSeconds}";

    public static string? ExtractToken(IReadOnlyDictionary<string, string> headers, IReadOnlyDictionary<string, string> query)
    {
        ArgumentNullException.ThrowIfNull(headers);
        ArgumentNullException.ThrowIfNull(query);
        if (query.TryGetValue("token", out var qToken) && !string.IsNullOrWhiteSpace(qToken))
        {
            return qToken.Trim();
        }

        if (headers.TryGetValue("Authorization", out var auth)
            && auth.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
        {
            var bearer = auth[7..].Trim();
            if (bearer.Length > 0)
            {
                return bearer;
            }
        }

        if (headers.TryGetValue(TokenHeaderName, out var headerToken) && !string.IsNullOrWhiteSpace(headerToken))
        {
            return headerToken.Trim();
        }

        if (headers.TryGetValue("Cookie", out var cookieHeader))
        {
            foreach (var part in cookieHeader.Split(';'))
            {
                var eq = part.IndexOf('=', StringComparison.Ordinal);
                if (eq > 0 && part[..eq].Trim().Equals(SessionCookieName, StringComparison.Ordinal))
                {
                    var val = part[(eq + 1)..].Trim();
                    if (val.Length > 0)
                    {
                        return val;
                    }
                }
            }
        }

        return null;
    }

    public static bool ConstantTimeEquals(string a, string b)
    {
        var bytesA = Encoding.UTF8.GetBytes(a);
        var bytesB = Encoding.UTF8.GetBytes(b);
        return bytesA.Length == bytesB.Length && CryptographicOperations.FixedTimeEquals(bytesA, bytesB);
    }

    private (PairedDeviceRecord Record, string PlainToken) RegisterDeviceLocked(string name, string kind, DateTimeOffset now)
    {
        var num = _nextDeviceNumber++;
        var cleanKind = kind.Trim().ToLowerInvariant() is "tv" or "phone" ? kind.Trim().ToLowerInvariant() : "device";
        var fallback = cleanKind == "tv" ? $"Fire TV {num}" : $"Phone {num}";
        var cleanName = CleanName(name, fallback);
        var id = $"dev-{num}";
        var plainToken = GenerateToken();
        var record = new PairedDeviceRecord(id, cleanName, cleanKind, HashToken(plainToken), now, now);
        _devices[id] = record;
        return (record, plainToken);
    }

    private void CleanupAttempts(DateTimeOffset now)
    {
        foreach (var kv in _attempts.ToArray())
        {
            var expiredWindow = now - kv.Value.LastAttempt > TimeSpan.FromMinutes(15);
            var unlocked = kv.Value.BlockedUntil is null || now >= kv.Value.BlockedUntil.Value;
            if (expiredWindow && unlocked)
            {
                _attempts.Remove(kv.Key);
            }
        }
    }

    private static string CleanName(string? name, string fallback)
    {
        var trimmed = (name ?? string.Empty).Trim();
        if (trimmed.Length == 0)
        {
            return fallback;
        }

        return trimmed.Length > 48 ? trimmed[..48] : trimmed;
    }

    private static string GeneratePin() =>
        RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6", System.Globalization.CultureInfo.InvariantCulture);

    private static string GenerateToken() =>
        Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();

    private static string HashToken(string token) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token))).ToLowerInvariant();
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(IReadOnlyList<PairedDeviceRecord>))]
internal sealed partial class PairingJson : JsonSerializerContext;
