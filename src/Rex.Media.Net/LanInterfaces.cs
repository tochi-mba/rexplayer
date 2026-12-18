// Spec: RFC 1918 (Address Allocation for Private Internets), RFC 6598 (Shared Address Space), RFC 3927 (Link-Local IPv4).

using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace Rex.Media.Net;

/// <summary>Whether a network adapter represents a real Wi-Fi/Ethernet LAN or a virtual/VPN interface.</summary>
public enum NicKind
{
    Lan = 0,
    Virtual = 1,
}

/// <summary>An IPv4 address on this host that other devices on the local network may reach.</summary>
public sealed record LanInterface(string Name, IPAddress Address, NicKind Kind)
{
    public string Label => Kind == NicKind.Lan
        ? $"{Name}: {Address}"
        : $"{Name}: {Address} (virtual or VPN)";
}

/// <summary>Selects and ranks local LAN interfaces so QR codes and pairing prefer real Wi-Fi/Ethernet over VPNs or virtual switches.</summary>
public static class LanInterfaces
{
    private static readonly string[] VirtualPrefixes =
    [
        "docker", "br-", "veth", "virbr", "vmnet", "vboxnet", "tun", "tap", "utun", "wg", "zt", "tailscale",
        "ppp", "ipsec", "awdl", "llw", "bridge",
    ];

    private static readonly string[] VirtualWords =
    [
        "vethernet", "wsl", "hyper-v", "virtual", "vmware", "virtualbox", "docker", "tailscale", "zerotier",
        "wireguard", "openvpn", "nordlynx", "proton", "wintun", "tap-", "vpn", "tunnel", "loopback",
        "bluetooth", "anyconnect",
    ];

    public static NicKind Classify(string name, IPAddress address)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(address);
        var lower = name.Trim().ToLowerInvariant();
        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
            var b = address.GetAddressBytes();
            if (b[0] == 100 && b[1] is >= 64 and < 128)
            {
                return NicKind.Virtual;
            }
        }

        if (VirtualPrefixes.Any(prefix => lower.StartsWith(prefix, StringComparison.Ordinal))
            || VirtualWords.Any(word => lower.Contains(word, StringComparison.Ordinal)))
        {
            return NicKind.Virtual;
        }

        return NicKind.Lan;
    }

    public static IReadOnlyList<LanInterface> Rank(IEnumerable<(string Name, IPAddress Address)> raw)
    {
        ArgumentNullException.ThrowIfNull(raw);
        var list = new List<LanInterface>();
        var seen = new HashSet<IPAddress>();
        foreach (var (name, address) in raw)
        {
            if (address.AddressFamily != AddressFamily.InterNetwork
                || IPAddress.IsLoopback(address)
                || address.Equals(IPAddress.Any))
            {
                continue;
            }

            var b = address.GetAddressBytes();
            if (b[0] == 169 && b[1] == 254)
            {
                continue;
            }

            if (seen.Add(address))
            {
                list.Add(new LanInterface(name, address, Classify(name, address)));
            }
        }

        return [.. list.OrderBy(nic => nic.Kind).ThenBy(nic => RangeRank(nic.Address)).ThenBy(nic => nic.Name, StringComparer.OrdinalIgnoreCase)];
    }

    public static IPAddress? PickBest(IReadOnlyList<LanInterface> interfaces, IPAddress? preferred = null)
    {
        ArgumentNullException.ThrowIfNull(interfaces);
        if (preferred is not null && interfaces.Any(nic => nic.Address.Equals(preferred)))
        {
            return preferred;
        }

        return interfaces.FirstOrDefault(nic => nic.Kind == NicKind.Lan)?.Address
            ?? interfaces.FirstOrDefault()?.Address;
    }

    public static IReadOnlyList<LanInterface> DiscoverSystemInterfaces()
    {
        var raw = new List<(string Name, IPAddress Address)>();
        foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (nic.OperationalStatus != OperationalStatus.Up
                || nic.NetworkInterfaceType == NetworkInterfaceType.Loopback)
            {
                continue;
            }

            foreach (var unicast in nic.GetIPProperties().UnicastAddresses)
            {
                if (unicast.Address.AddressFamily == AddressFamily.InterNetwork)
                {
                    raw.Add((nic.Name, unicast.Address));
                }
            }
        }

        return Rank(raw);
    }

    private static int RangeRank(IPAddress address)
    {
        var b = address.GetAddressBytes();
        return (b[0], b[1]) switch
        {
            (192, 168) => 0,
            (10, _) => 1,
            (172, >= 16 and < 32) => 2,
            _ => 3,
        };
    }
}
