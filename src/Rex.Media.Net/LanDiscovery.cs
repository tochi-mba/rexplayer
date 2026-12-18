// Spec: RFC 768 (User Datagram Protocol) and REX LAN Discovery v1.

using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Rex.Media.Net;

/// <summary>LAN service announcement returned to Fire TV discovery probes.</summary>
public sealed record LanAnnouncement(int Protocol, string Name, int Port, string Version);

/// <summary>Pure protocol helpers and UDP responder for zero-server LAN discovery of rexplayer.</summary>
public static class LanDiscoveryProtocol
{
    public const int DefaultUdpPort = 45871;
    public const string ProbeText = "REX-DISCOVER v1";
    public static readonly byte[] ProbeBytes = Encoding.UTF8.GetBytes(ProbeText);

    public static bool IsProbe(ReadOnlySpan<byte> payload)
    {
        if (payload.Length < ProbeBytes.Length || payload.Length > 128)
        {
            return false;
        }

        return Encoding.UTF8.GetString(payload).Trim().Equals(ProbeText, StringComparison.Ordinal);
    }

    public static byte[] EncodeAnnouncement(LanAnnouncement announcement)
    {
        ArgumentNullException.ThrowIfNull(announcement);
        return JsonSerializer.SerializeToUtf8Bytes(announcement, LanDiscoveryJson.Default.LanAnnouncement);
    }

    public static LanAnnouncement? TryDecodeAnnouncement(ReadOnlySpan<byte> payload)
    {
        if (payload.IsEmpty || payload.Length > 4096)
        {
            return null;
        }

        try
        {
            var decoded = JsonSerializer.Deserialize(payload, LanDiscoveryJson.Default.LanAnnouncement);
            return decoded is { Protocol: >= 1, Port: > 0 and <= 65535, Name.Length: > 0 } ? decoded : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}

/// <summary>Listens for UDP discovery probes on the local network and answers with the active HTTP port.</summary>
public sealed class LanDiscoveryResponder : IDisposable
{
    private readonly UdpClient _udp;
    private readonly CancellationTokenSource _cts = new();
    private readonly Task _loop;
    private readonly Func<LanAnnouncement> _describe;

    public LanDiscoveryResponder(int udpPort, Func<LanAnnouncement> describe)
    {
        _describe = describe ?? throw new ArgumentNullException(nameof(describe));
        _udp = new UdpClient(new IPEndPoint(IPAddress.Any, udpPort));
        _udp.EnableBroadcast = true;
        LocalPort = ((IPEndPoint)_udp.Client.LocalEndPoint!).Port;
        _loop = Task.Run(ListenAsync);
    }

    public int LocalPort { get; }

    public static async Task<IReadOnlyList<(IPEndPoint Endpoint, LanAnnouncement Announcement)>> ProbeAsync(
        IPEndPoint target,
        TimeSpan timeout,
        CancellationToken cancellationToken = default)
    {
        using var client = new UdpClient(new IPEndPoint(IPAddress.Any, 0));
        client.EnableBroadcast = true;
        await client.SendAsync(LanDiscoveryProtocol.ProbeBytes, target, cancellationToken).ConfigureAwait(false);

        var found = new List<(IPEndPoint Endpoint, LanAnnouncement Announcement)>();
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(timeout);
        while (!deadline.IsCancellationRequested)
        {
            try
            {
                var received = await client.ReceiveAsync(deadline.Token).ConfigureAwait(false);
                if (LanDiscoveryProtocol.TryDecodeAnnouncement(received.Buffer) is { } announcement)
                {
                    found.Add((received.RemoteEndPoint, announcement));
                }
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }

        return found;
    }

    private async Task ListenAsync()
    {
        while (!_cts.IsCancellationRequested)
        {
            try
            {
                var received = await _udp.ReceiveAsync(_cts.Token).ConfigureAwait(false);
                if (LanDiscoveryProtocol.IsProbe(received.Buffer))
                {
                    var reply = LanDiscoveryProtocol.EncodeAnnouncement(_describe());
                    await _udp.SendAsync(reply, received.RemoteEndPoint, _cts.Token).ConfigureAwait(false);
                }
            }
            catch (Exception ex) when (ex is OperationCanceledException or SocketException)
            {
                break;
            }
        }
    }

    public void Dispose()
    {
        _cts.Cancel();
        _udp.Dispose();
        _loop.GetAwaiter().GetResult();
        _cts.Dispose();
    }
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(LanAnnouncement))]
internal sealed partial class LanDiscoveryJson : JsonSerializerContext;
