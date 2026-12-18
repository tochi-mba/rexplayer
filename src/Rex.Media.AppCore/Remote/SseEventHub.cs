using System.Text.Json;
using System.Threading.Channels;
using Rex.Media.Net;

namespace Rex.Media.AppCore.Remote;

/// <summary>Fan-out hub publishing mirrored <see cref="CompanionState"/> snapshots and TV playback triggers over SSE.</summary>
public sealed class SseEventHub
{
    public const int MaxClients = 32;

    private readonly object _gate = new();
    private readonly List<ClientSubscription> _clients = [];
    private CompanionState _latest;
    private long _revision;
    private bool _closed;

    private sealed class ClientSubscription
    {
        public string? DeviceId { get; init; }
        public Channel<(string EventName, string Json)> Channel { get; } =
            System.Threading.Channels.Channel.CreateBounded<(string, string)>(new BoundedChannelOptions(64)
            {
                FullMode = BoundedChannelFullMode.DropOldest,
            });
    }

    public SseEventHub(CompanionState initialState)
    {
        _latest = initialState ?? throw new ArgumentNullException(nameof(initialState));
    }

    public CompanionState Latest
    {
        get
        {
            lock (_gate)
            {
                return _latest;
            }
        }
    }

    public int ConnectedCount
    {
        get
        {
            lock (_gate)
            {
                return _clients.Count;
            }
        }
    }

    public bool IsDeviceConnected(string deviceId)
    {
        lock (_gate)
        {
            return _clients.Any(c => string.Equals(c.DeviceId, deviceId, StringComparison.Ordinal));
        }
    }

    public CompanionState PublishState(CompanionState next)
    {
        ArgumentNullException.ThrowIfNull(next);
        List<ClientSubscription> targets;
        CompanionState stamped;
        string json;
        lock (_gate)
        {
            _revision++;
            stamped = next with
            {
                Revision = _revision,
                ServerTimeMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            };
            _latest = stamped;
            json = JsonSerializer.Serialize(stamped, CompanionJson.Default.CompanionState);
            targets = [.. _clients];
        }

        foreach (var client in targets)
        {
            client.Channel.Writer.TryWrite(("state", json));
        }

        return stamped;
    }

    public void BroadcastEvent(string eventName, string json)
    {
        List<ClientSubscription> targets;
        lock (_gate)
        {
            targets = [.. _clients];
        }

        foreach (var client in targets)
        {
            client.Channel.Writer.TryWrite((eventName, json));
        }
    }

    public void NotifyDeviceRevoked(string deviceId)
    {
        List<ClientSubscription> matching;
        lock (_gate)
        {
            matching = [.. _clients.Where(c => string.Equals(c.DeviceId, deviceId, StringComparison.Ordinal))];
        }

        foreach (var client in matching)
        {
            client.Channel.Writer.TryWrite(("bye", "{\"reason\":\"revoked\"}"));
            client.Channel.Writer.TryComplete();
        }
    }

    public void CloseAll()
    {
        List<ClientSubscription> targets;
        lock (_gate)
        {
            _closed = true;
            targets = [.. _clients];
            _clients.Clear();
        }

        foreach (var client in targets)
        {
            client.Channel.Writer.TryWrite(("bye", "{\"reason\":\"stopped\"}"));
            client.Channel.Writer.TryComplete();
        }
    }

    public async Task StreamClientAsync(SseWriter writer, string? deviceId, TimeSpan heartbeat, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(writer);
        ClientSubscription? sub;
        string initialJson;
        lock (_gate)
        {
            if (_closed || _clients.Count >= MaxClients)
            {
                return;
            }

            sub = new ClientSubscription { DeviceId = deviceId };
            _clients.Add(sub);
            initialJson = JsonSerializer.Serialize(_latest, CompanionJson.Default.CompanionState);
        }

        try
        {
            await writer.WriteEventAsync("state", initialJson, cancellationToken).ConfigureAwait(false);
            while (!cancellationToken.IsCancellationRequested)
            {
                using var tick = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                tick.CancelAfter(heartbeat);
                try
                {
                    if (await sub.Channel.Reader.WaitToReadAsync(tick.Token).ConfigureAwait(false))
                    {
                        while (sub.Channel.Reader.TryRead(out var item))
                        {
                            await writer.WriteEventAsync(item.EventName, item.Json, cancellationToken).ConfigureAwait(false);
                        }
                    }
                    else
                    {
                        break;
                    }
                }
                catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                {
                    await writer.WriteEventAsync("ping", "{}", cancellationToken).ConfigureAwait(false);
                }
            }
        }
        finally
        {
            lock (_gate)
            {
                _clients.Remove(sub);
            }
        }
    }
}
