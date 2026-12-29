using System.Net.WebSockets;
using CliMessenger.V2;

namespace CliMessenger.Relay.Services;

public sealed class ActiveClientSocket
{
    public ActiveClientSocket(Guid userId, WebSocket socket)
    {
        UserId = userId;
        Socket = socket;
    }

    public Guid UserId { get; }
    public WebSocket Socket { get; }
    public SemaphoreSlim WriteLock { get; } = new(1, 1);

    public async Task TrySendAsync(byte[] payload, CancellationToken ct)
    {
        if (Socket.State != WebSocketState.Open)
        {
            return;
        }

        await WriteLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (Socket.State == WebSocketState.Open)
            {
                await Socket.SendAsync(payload.AsMemory(), WebSocketMessageType.Text, endOfMessage: true, ct)
                    .ConfigureAwait(false);
            }
        }
        catch
        {
        }
        finally
        {
            WriteLock.Release();
        }
    }
}

public sealed class ConnectionHub
{
    private readonly object _gate = new();
    private readonly Dictionary<Guid, HashSet<ActiveClientSocket>> _byUser = new();

    public bool Add(ActiveClientSocket client)
    {
        lock (_gate)
        {
            bool becameOnline = false;
            if (!_byUser.TryGetValue(client.UserId, out HashSet<ActiveClientSocket>? set))
            {
                set = new HashSet<ActiveClientSocket>();
                _byUser[client.UserId] = set;
                becameOnline = true;
            }

            set.Add(client);
            return becameOnline;
        }
    }

    public bool Remove(ActiveClientSocket client)
    {
        lock (_gate)
        {
            if (!_byUser.TryGetValue(client.UserId, out HashSet<ActiveClientSocket>? set))
            {
                return false;
            }

            set.Remove(client);
            if (set.Count == 0)
            {
                _byUser.Remove(client.UserId);
                return true;
            }

            return false;
        }
    }

    public bool IsOnline(Guid userId)
    {
        lock (_gate)
        {
            return _byUser.TryGetValue(userId, out HashSet<ActiveClientSocket>? set) && set.Count > 0;
        }
    }

    public Task BroadcastToUsersAsync(
        IEnumerable<Guid> userIds,
        WsEnvelope envelope,
        Guid? excludeUserId = null,
        CancellationToken ct = default)
    {
        byte[] payload = V2Json.SerializeWsBytes(envelope);
        List<ActiveClientSocket> targets = new();

        lock (_gate)
        {
            foreach (Guid userId in userIds)
            {
                if (excludeUserId.HasValue && userId == excludeUserId.Value)
                {
                    continue;
                }

                if (_byUser.TryGetValue(userId, out HashSet<ActiveClientSocket>? set))
                {
                    targets.AddRange(set);
                }
            }
        }

        if (targets.Count == 0)
        {
            return Task.CompletedTask;
        }

        return Task.WhenAll(targets.Select(t => t.TrySendAsync(payload, ct)));
    }
}
