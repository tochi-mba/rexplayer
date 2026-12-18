using System.Net;
using Rex.Media.Net;
using Rex.Media.Settings;
using Rex.Media.TestKit;

namespace Rex.Media.Tests.Net;

public sealed class PairingAuthTests
{
    private sealed class FakeTimeProvider : TimeProvider
    {
        public DateTimeOffset UtcNow { get; set; } = new(2026, 12, 18, 12, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => UtcNow;
    }

    [Fact]
    [Capability("SEC-04")]
    public void NetworkServicesAreOffByDefaultInPlayerSettings()
    {
        var settings = new PlayerSettings();
        Assert.False(settings.RemoteEnabled);
        Assert.Equal(45870, settings.RemotePort);
        Assert.Null(settings.RemoteInterfaceIp);

        var updated = new PlayerSettings
        {
            RemotePort = 80,
            RemoteInterfaceIp = "  192.168.1.5  ",
        };
        var normalized = updated.Normalize();
        Assert.Equal(45870, normalized.RemotePort);
        Assert.Equal("192.168.1.5", normalized.RemoteInterfaceIp);

        var blank = new PlayerSettings { RemoteInterfaceIp = "   " };
        var blankNormalized = blank.Normalize();
        Assert.Null(blankNormalized.RemoteInterfaceIp);
    }

    [Fact]
    [Capability("TOOL-04")]
    public void PairsWithPinOrQrVerifiesHeadersAndRateLimitsBruteForce()
    {
        var clock = new FakeTimeProvider();
        var auth = new PairingAuth(time: clock);
        Assert.Equal(6, auth.Pin.Length);
        Assert.Equal(32, auth.QrToken.Length);

        var ip = IPAddress.Parse("192.168.1.99");
        for (var i = 0; i < 5; i++)
        {
            var bad = auth.TryPairWithPin(ip, "000000", "TV", "tv");
            Assert.Equal(PairAttemptOutcome.InvalidPin, bad.Outcome);
        }

        var blocked = auth.TryPairWithPin(ip, auth.Pin, "TV", "tv");
        Assert.Equal(PairAttemptOutcome.RateLimited, blocked.Outcome);

        clock.UtcNow += TimeSpan.FromMinutes(16);
        var (outcome, dev, token) = auth.TryPairWithPin(ip, auth.Pin, "Living Room Fire TV", "tv");
        Assert.Equal(PairAttemptOutcome.Accepted, outcome);
        Assert.NotNull(dev);
        Assert.NotNull(token);
        Assert.Equal("tv", dev.Kind);

        var ip2 = IPAddress.Parse("192.168.1.100");
        var initialPin = auth.Pin;
        for (var i = 0; i < 10; i++)
        {
            clock.UtcNow += TimeSpan.FromMinutes(16);
            auth.TryPairWithPin(ip2, "999999", "Bad", "phone");
        }

        Assert.NotEqual(initialPin, auth.Pin);

        var qrPair = auth.TryPairWithQrToken(auth.QrToken, "My Phone", "phone");
        Assert.NotNull(qrPair);
        Assert.Null(auth.TryPairWithQrToken("wrong", "X", "phone"));

        var bearerHeaders = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["Authorization"] = $"Bearer {token}",
        };
        var emptyDict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        Assert.True(auth.IsAuthorized(bearerHeaders, emptyDict, out var verified, out var isQr));
        Assert.Equal(dev.Id, verified!.Id);
        Assert.False(isQr);

        var cookieHeaders = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["Cookie"] = $"other=1; {PairingAuth.SessionCookieName}={qrPair.Value.PlainToken}",
        };
        Assert.True(auth.IsAuthorized(cookieHeaders, emptyDict, out var verifiedPhone, out _));
        Assert.Equal(qrPair.Value.Device.Id, verifiedPhone!.Id);

        var customHeaders = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [PairingAuth.TokenHeaderName] = auth.QrToken,
        };
        Assert.True(auth.IsAuthorized(customHeaders, emptyDict, out var qrOnlyDev, out var isQrOnly));
        Assert.Null(qrOnlyDev);
        Assert.True(isQrOnly);

        var query = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["token"] = token };
        Assert.True(auth.IsAuthorized(emptyDict, query, out _, out _));

        Assert.False(auth.IsAuthorized(emptyDict, emptyDict, out _, out _));
        Assert.False(auth.TryVerifyToken("", out _, out _));

        clock.UtcNow += TimeSpan.FromSeconds(45);
        Assert.True(auth.TryVerifyToken(token, out var refreshed, out _));
        Assert.Equal(clock.UtcNow, refreshed!.LastSeen);

        Assert.True(auth.RenameDevice(dev.Id, new string('A', 64)));
        Assert.Equal(48, auth.Devices.First(d => d.Id == dev.Id).Name.Length);
        Assert.True(auth.RenameDevice(dev.Id, "   "));
        Assert.False(auth.RenameDevice("missing", "X"));

        var serialized = auth.SerializeDevices();
        var deserialized = PairingAuth.DeserializeDevices(serialized);
        Assert.Equal(2, deserialized.Count);
        Assert.Empty(PairingAuth.DeserializeDevices(""));
        Assert.Empty(PairingAuth.DeserializeDevices("{bad"));

        var restored = new PairingAuth(deserialized, clock);
        Assert.Equal(2, restored.Devices.Count);
        var prevPin = restored.RegeneratePin();
        var nextQr = restored.RegenerateQrToken();
        Assert.Equal(6, prevPin.Length);
        Assert.Equal(32, nextQr.Length);

        var another = restored.TryPairWithQrToken(nextQr, "", "other");
        Assert.NotNull(another);
        Assert.True(restored.RevokeDevice(dev.Id));
        Assert.False(restored.RevokeDevice("missing"));
        Assert.Contains("HttpOnly; SameSite=Strict", PairingAuth.FormatSessionCookie(token!), StringComparison.Ordinal);
    }
}
