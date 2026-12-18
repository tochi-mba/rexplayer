using System.Net;
using Rex.Media.Net;

namespace Rex.Media.Tests.Net;

public sealed class LanInterfacesTests
{
    [Fact]
    public void ClassifiesLanAndVirtualInterfacesCorrectly()
    {
        Assert.Equal(NicKind.Lan, LanInterfaces.Classify("Wi-Fi", IPAddress.Parse("192.168.1.25")));
        Assert.Equal(NicKind.Lan, LanInterfaces.Classify("Ethernet", IPAddress.Parse("10.0.0.8")));
        Assert.Equal(NicKind.Virtual, LanInterfaces.Classify("vEthernet (WSL)", IPAddress.Parse("172.24.0.1")));
        Assert.Equal(NicKind.Virtual, LanInterfaces.Classify("docker0", IPAddress.Parse("172.17.0.1")));
        Assert.Equal(NicKind.Virtual, LanInterfaces.Classify("eth0", IPAddress.Parse("100.64.12.3")));
        Assert.Equal(NicKind.Virtual, LanInterfaces.Classify("Tailscale", IPAddress.Parse("192.168.50.10")));
    }

    [Fact]
    public void RanksPrivateRangesDeduplicatesAndFiltersLoopbackAndLinkLocal()
    {
        var ranked = LanInterfaces.Rank(
        [
            ("Loopback", IPAddress.Loopback),
            ("Zero", IPAddress.Any),
            ("IPv6", IPAddress.IPv6Loopback),
            ("APIPA", IPAddress.Parse("169.254.12.5")),
            ("VPN", IPAddress.Parse("100.80.1.5")),
            ("Corp", IPAddress.Parse("10.0.0.12")),
            ("Docker", IPAddress.Parse("172.17.0.1")),
            ("Public", IPAddress.Parse("8.8.8.8")),
            ("HomeWiFi", IPAddress.Parse("192.168.1.50")),
            ("HomeWiFiDup", IPAddress.Parse("192.168.1.50")),
        ]);

        Assert.Equal(5, ranked.Count);
        Assert.Equal("192.168.1.50", ranked[0].Address.ToString());
        Assert.Equal("10.0.0.12", ranked[1].Address.ToString());
        Assert.Equal("8.8.8.8", ranked[2].Address.ToString());
        Assert.Contains("(virtual or VPN)", ranked[3].Label, StringComparison.Ordinal);
        Assert.DoesNotContain("(virtual or VPN)", ranked[0].Label, StringComparison.Ordinal);

        Assert.Equal(IPAddress.Parse("10.0.0.12"), LanInterfaces.PickBest(ranked, IPAddress.Parse("10.0.0.12")));
        Assert.Equal(IPAddress.Parse("192.168.1.50"), LanInterfaces.PickBest(ranked, IPAddress.Parse("192.168.99.99")));

        var virtualOnly = ranked.Where(r => r.Kind == NicKind.Virtual).ToList();
        Assert.Equal(virtualOnly[0].Address, LanInterfaces.PickBest(virtualOnly));
        Assert.Null(LanInterfaces.PickBest([]));
    }

    [Fact]
    public void DiscoversSystemInterfacesAndValidatesArguments()
    {
        var interfaces = LanInterfaces.DiscoverSystemInterfaces();
        Assert.NotNull(interfaces);
        Assert.Throws<ArgumentNullException>(() => LanInterfaces.Classify(null!, IPAddress.Loopback));
        Assert.Throws<ArgumentNullException>(() => LanInterfaces.Classify("eth0", null!));
        Assert.Throws<ArgumentNullException>(() => LanInterfaces.Rank(null!));
        Assert.Throws<ArgumentNullException>(() => LanInterfaces.PickBest(null!));
    }
}
