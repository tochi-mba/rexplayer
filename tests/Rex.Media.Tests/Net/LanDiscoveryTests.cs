using System.Net;
using Rex.Media.Net;

namespace Rex.Media.Tests.Net;

public sealed class LanDiscoveryTests
{
    [Fact]
    public void EncodesDecodesAndValidatesDiscoveryMessages()
    {
        Assert.True(LanDiscoveryProtocol.IsProbe(LanDiscoveryProtocol.ProbeBytes));
        Assert.False(LanDiscoveryProtocol.IsProbe("hi"u8));
        Assert.False(LanDiscoveryProtocol.IsProbe(new byte[200]));
        Assert.False(LanDiscoveryProtocol.IsProbe("OTHER-PROTOCOL v1"u8));

        var bytes = LanDiscoveryProtocol.EncodeAnnouncement(new LanAnnouncement(1, "Desk", 45870, "0.36.0"));
        var decoded = LanDiscoveryProtocol.TryDecodeAnnouncement(bytes);
        Assert.NotNull(decoded);
        Assert.Equal("Desk", decoded.Name);
        Assert.Equal(45870, decoded.Port);

        Assert.Null(LanDiscoveryProtocol.TryDecodeAnnouncement([]));
        Assert.Null(LanDiscoveryProtocol.TryDecodeAnnouncement(new byte[5000]));
        Assert.Null(LanDiscoveryProtocol.TryDecodeAnnouncement("{"u8));
        Assert.Null(LanDiscoveryProtocol.TryDecodeAnnouncement("{\"protocol\":1,\"name\":\"\",\"port\":0}"u8));
        Assert.Throws<ArgumentNullException>(() => LanDiscoveryProtocol.EncodeAnnouncement(null!));
    }

    [Fact]
    public async Task ResponderAnswersUdpDiscoveryProbesOnLoopback()
    {
        using var responder = new LanDiscoveryResponder(0, () => new LanAnnouncement(1, "Studio PC", 45870, "0.36.0"));
        Assert.True(responder.LocalPort > 0);

        var results = await LanDiscoveryResponder.ProbeAsync(
            new IPEndPoint(IPAddress.Loopback, responder.LocalPort),
            TimeSpan.FromMilliseconds(400),
            TestContext.Current.CancellationToken);

        Assert.Single(results);
        Assert.Equal("Studio PC", results[0].Announcement.Name);
        Assert.Equal(45870, results[0].Announcement.Port);
    }
}
