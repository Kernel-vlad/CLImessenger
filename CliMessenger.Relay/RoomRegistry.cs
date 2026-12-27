using System.Net.WebSockets;
using System.Security.Cryptography;
using CliMessenger.Chat;
using CliMessenger.Protocol;

namespace CliMessenger.Relay;

public sealed class RoomEntry : IDisposable
{
    public RoomEntry(string roomName, byte[] tokenHash, WebSocket hostSocket, DateTimeOffset createdUtc)
    {
        RoomName = roomName;
        TokenHash = tokenHash;
        HostSocket = hostSocket;
        CreatedUtc = createdUtc;
    }

    public string RoomName { get; }
    public byte[] TokenHash { get; }
    public WebSocket HostSocket { get; }
    public DateTimeOffset CreatedUtc { get; }
    public bool IsActive { get; set; }
    public TaskCompletionSource<WebSocket> PeerJoinedTcs { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public TaskCompletionSource HostReadyTcs { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public CancellationTokenSource SessionCts { get; } = new();

    public void Dispose()
    {
        SessionCts.Dispose();
    }
}

public enum JoinOutcomeKind
{
    Waiting,
    Paired,
    Rejected,
}

public readonly record struct JoinOutcome(JoinOutcomeKind Kind, RoomEntry? Entry, string? Error)
{
    public static JoinOutcome Waiting(RoomEntry entry) => new(JoinOutcomeKind.Waiting, entry, null);
    public static JoinOutcome Paired(RoomEntry entry) => new(JoinOutcomeKind.Paired, entry, null);
    public static JoinOutcome Rejected(string error) => new(JoinOutcomeKind.Rejected, null, error);
}

public sealed class RoomRegistry
{
    public const int MaxRooms = 1000;
    public const int MaxFailedAttemptsPerMinute = 5;

    private static readonly TimeSpan FailedAttemptWindow = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan WaitTimeout = TimeSpan.FromMinutes(ProtocolConstants.RoomWaitTimeoutMinutes);

    private readonly object _gate = new();
    private readonly Dictionary<string, RoomEntry> _rooms = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Queue<DateTimeOffset>> _failedAttempts = new(StringComparer.Ordinal);
    private readonly TimeProvider _timeProvider;

    public RoomRegistry(TimeProvider? timeProvider = null)
    {
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public int ActiveRoomCount
    {
        get
        {
            lock (_gate)
            {
                CleanupExpiredLocked(_timeProvider.GetUtcNow());
                return _rooms.Count;
            }
        }
    }

    public JoinOutcome TryEnterRoom(string roomName, string authToken, WebSocket socket, string remoteIp)
    {
        DateTimeOffset now = _timeProvider.GetUtcNow();
        byte[] incomingHash = RoomCredentials.ComputeAuthTokenHash(authToken);
        string rateKey = $"{remoteIp}|{roomName}";

        lock (_gate)
        {
            CleanupExpiredLocked(now);

            if (IsRateLimitedLocked(rateKey, now))
            {
                return JoinOutcome.Rejected("Too many failed password attempts. Please wait a minute and try again.");
            }

            if (_rooms.TryGetValue(roomName, out RoomEntry? existing))
            {
                if (!CryptographicOperations.FixedTimeEquals(existing.TokenHash, incomingHash))
                {
                    RecordFailedAttemptLocked(rateKey, now);
                    return JoinOutcome.Rejected("Invalid room password.");
                }

                if (existing.IsActive)
                {
                    return JoinOutcome.Rejected("Room is already full.");
                }

                if (existing.HostSocket.State != WebSocketState.Open)
                {
                    _rooms.Remove(roomName);
                    existing.PeerJoinedTcs.TrySetCanceled();
                    existing.HostReadyTcs.TrySetCanceled();
                    // Fall through to recreate room with this peer as host.
                }
                else
                {
                    existing.IsActive = true;
                    _failedAttempts.Remove(rateKey);
                    return JoinOutcome.Paired(existing);
                }
            }

            if (_rooms.Count >= MaxRooms)
            {
                return JoinOutcome.Rejected("Relay server is currently at capacity. Try again later.");
            }

            var created = new RoomEntry(roomName, incomingHash, socket, now);
            _rooms[roomName] = created;
            return JoinOutcome.Waiting(created);
        }
    }

    public void RemoveRoom(RoomEntry entry)
    {
        lock (_gate)
        {
            if (_rooms.TryGetValue(entry.RoomName, out RoomEntry? current) && ReferenceEquals(current, entry))
            {
                _rooms.Remove(entry.RoomName);
            }
        }
    }

    private void CleanupExpiredLocked(DateTimeOffset now)
    {
        List<RoomEntry>? expiredRooms = null;
        foreach (RoomEntry entry in _rooms.Values)
        {
            if (!entry.IsActive && (now - entry.CreatedUtc >= WaitTimeout || entry.HostSocket.State != WebSocketState.Open))
            {
                expiredRooms ??= new List<RoomEntry>();
                expiredRooms.Add(entry);
            }
        }

        if (expiredRooms is not null)
        {
            foreach (RoomEntry entry in expiredRooms)
            {
                _rooms.Remove(entry.RoomName);
                entry.PeerJoinedTcs.TrySetCanceled();
                entry.HostReadyTcs.TrySetCanceled();
            }
        }

        List<string>? emptyRateKeys = null;
        foreach ((string key, Queue<DateTimeOffset> timestamps) in _failedAttempts)
        {
            while (timestamps.Count > 0 && now - timestamps.Peek() >= FailedAttemptWindow)
            {
                timestamps.Dequeue();
            }

            if (timestamps.Count == 0)
            {
                emptyRateKeys ??= new List<string>();
                emptyRateKeys.Add(key);
            }
        }

        if (emptyRateKeys is not null)
        {
            foreach (string key in emptyRateKeys)
            {
                _failedAttempts.Remove(key);
            }
        }
    }

    private bool IsRateLimitedLocked(string rateKey, DateTimeOffset now)
    {
        if (!_failedAttempts.TryGetValue(rateKey, out Queue<DateTimeOffset>? timestamps))
        {
            return false;
        }

        while (timestamps.Count > 0 && now - timestamps.Peek() >= FailedAttemptWindow)
        {
            timestamps.Dequeue();
        }

        return timestamps.Count >= MaxFailedAttemptsPerMinute;
    }

    private void RecordFailedAttemptLocked(string rateKey, DateTimeOffset now)
    {
        if (!_failedAttempts.TryGetValue(rateKey, out Queue<DateTimeOffset>? timestamps))
        {
            timestamps = new Queue<DateTimeOffset>();
            _failedAttempts[rateKey] = timestamps;
        }

        timestamps.Enqueue(now);
    }
}
