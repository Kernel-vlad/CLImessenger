using System.Net.Sockets;
using CliMessenger.Networking;
using CliMessenger.Protocol;

namespace CliMessenger.Chat;

public sealed class ChatSession : IAsyncDisposable
{
    private readonly IChatConnection _connection;
    private readonly string _localNick;
    private readonly string _peerNick;
    private readonly object _stateGate = new();
    private readonly object _closeGate = new();
    private CancellationTokenSource? _loopCts;
    private Task? _receiveLoop;
    private Task? _closeTask;
    private bool _started;

    public ChatSession(IChatConnection connection, string localNick, string peerNick)
    {
        _connection = connection ?? throw new ArgumentNullException(nameof(connection));
        ArgumentException.ThrowIfNullOrWhiteSpace(localNick);
        ArgumentException.ThrowIfNullOrWhiteSpace(peerNick);
        _localNick = localNick;
        _peerNick = peerNick;
    }

    public string LocalNick => _localNick;
    public string PeerNick => _peerNick;

    public event Action<ChatMessage>? ChatReceived;
    public event Action<bool>? PeerTypingChanged;
    public event Action<string>? PeerStatusChanged;
    public event Action<string>? WarningOccurred;
    public event Action<string>? Disconnected;

    public void Start(CancellationToken cancellationToken)
    {
        lock (_stateGate)
        {
            if (_started)
            {
                throw new InvalidOperationException("Session has already been started.");
            }

            _started = true;
            _loopCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            _receiveLoop = ReceiveLoopAsync(_loopCts.Token);
        }
    }

    public async Task<ChatMessage> SendChatAsync(string text, CancellationToken cancellationToken)
    {
        string normalized = text.Trim();
        if (normalized.Length == 0)
        {
            throw new ArgumentException("Message text must not be empty.", nameof(text));
        }

        if (normalized.Length > ProtocolConstants.MaxTextLength)
        {
            throw new ArgumentException(
                $"Message text must be at most {ProtocolConstants.MaxTextLength} characters long.",
                nameof(text));
        }

        DateTimeOffset timestamp = DateTimeOffset.UtcNow;
        var envelope = new ChatEnvelope
        {
            Type = MessageTypes.Chat,
            Id = Guid.NewGuid().ToString("N"),
            From = _localNick,
            Text = normalized,
            TimestampUtc = timestamp,
        };

        await _connection.SendAsync(envelope, cancellationToken).ConfigureAwait(false);
        return new ChatMessage(timestamp, ChatDirection.Sent, _peerNick, _localNick, normalized);
    }

    public Task SendTypingAsync(bool isTyping, CancellationToken cancellationToken)
    {
        var envelope = new ChatEnvelope
        {
            Type = MessageTypes.Typing,
            From = _localNick,
            IsTyping = isTyping,
        };

        return _connection.SendAsync(envelope, cancellationToken);
    }

    public Task SendPresenceAsync(string status, CancellationToken cancellationToken)
    {
        var envelope = new ChatEnvelope
        {
            Type = MessageTypes.Presence,
            From = _localNick,
            Status = status,
        };

        return _connection.SendAsync(envelope, cancellationToken);
    }

    public Task SendByeAsync(CancellationToken cancellationToken)
    {
        var envelope = new ChatEnvelope
        {
            Type = MessageTypes.Bye,
            From = _localNick,
            TimestampUtc = DateTimeOffset.UtcNow,
        };

        return _connection.SendAsync(envelope, cancellationToken);
    }

    public Task CloseAsync(bool sendBye)
    {
        lock (_closeGate)
        {
            _closeTask ??= CloseCoreAsync(sendBye);
            return _closeTask;
        }
    }

    public ValueTask DisposeAsync()
    {
        return new ValueTask(CloseAsync(sendBye: false));
    }

    private async Task ReceiveLoopAsync(CancellationToken cancellationToken)
    {
        string? disconnectReason = null;
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                ChatEnvelope? envelope;
                try
                {
                    envelope = await _connection.ReceiveAsync(cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    return;
                }
                catch (ProtocolException ex)
                {
                    disconnectReason = $"Protocol error: {ex.Message}";
                    break;
                }
                catch (IOException ex)
                {
                    disconnectReason = $"Connection lost: {ex.Message}";
                    break;
                }
                catch (SocketException ex)
                {
                    disconnectReason = $"Connection lost: {ex.Message}";
                    break;
                }
                catch (ObjectDisposedException)
                {
                    disconnectReason = "Connection closed.";
                    break;
                }

                if (envelope is null)
                {
                    disconnectReason = $"{_peerNick} disconnected.";
                    break;
                }

                if (ProcessEnvelope(envelope))
                {
                    disconnectReason = $"{_peerNick} left the chat.";
                    break;
                }
            }
        }
        catch (Exception ex)
        {
            disconnectReason ??= $"Connection failed: {ex.Message}";
        }
        finally
        {
            if (disconnectReason is not null && !cancellationToken.IsCancellationRequested)
            {
                Disconnected?.Invoke(disconnectReason);
            }
        }
    }

    private bool ProcessEnvelope(ChatEnvelope envelope)
    {
        switch (envelope.Type)
        {
            case MessageTypes.Chat:
                if (!IsFromPeer(envelope.From)
                    || string.IsNullOrEmpty(envelope.Text)
                    || envelope.Text.Length > ProtocolConstants.MaxTextLength)
                {
                    RaiseWarning("Ignored a chat message with an invalid sender or text.");
                    return false;
                }

                DateTimeOffset timestamp = envelope.TimestampUtc ?? DateTimeOffset.UtcNow;
                ChatReceived?.Invoke(new ChatMessage(
                    timestamp,
                    ChatDirection.Received,
                    _peerNick,
                    envelope.From!,
                    envelope.Text));
                return false;

            case MessageTypes.Typing:
                if (!IsFromPeer(envelope.From))
                {
                    RaiseWarning("Ignored a typing notification from an unexpected sender.");
                    return false;
                }

                PeerTypingChanged?.Invoke(envelope.IsTyping == true);
                return false;

            case MessageTypes.Presence:
                if (!IsFromPeer(envelope.From))
                {
                    RaiseWarning("Ignored a presence notification from an unexpected sender.");
                    return false;
                }

                string status = string.IsNullOrWhiteSpace(envelope.Status) ? "online" : envelope.Status.Trim();
                PeerStatusChanged?.Invoke(status);
                return false;

            case MessageTypes.Bye:
                return true;

            case MessageTypes.Error:
                RaiseWarning($"Peer reported an error: {envelope.Error ?? "unknown error"}");
                return false;

            case MessageTypes.Hello:
            case MessageTypes.HelloAck:
                RaiseWarning($"Ignored unexpected '{envelope.Type}' message.");
                return false;

            default:
                RaiseWarning("Ignored a message with an unknown type.");
                return false;
        }
    }

    private async Task CloseCoreAsync(bool sendBye)
    {
        if (sendBye)
        {
            try
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                await SendByeAsync(cts.Token).ConfigureAwait(false);
            }
            catch
            {
            }
        }

        CancellationTokenSource? loopCts;
        Task? receiveLoop;
        lock (_stateGate)
        {
            loopCts = _loopCts;
            receiveLoop = _receiveLoop;
        }

        if (loopCts is not null)
        {
            try
            {
                loopCts.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }
        }

        if (receiveLoop is not null)
        {
            try
            {
                await receiveLoop.ConfigureAwait(false);
            }
            catch
            {
            }
        }

        loopCts?.Dispose();
        await _connection.DisposeAsync().ConfigureAwait(false);
    }

    private bool IsFromPeer(string? from)
    {
        return string.Equals(from, _peerNick, StringComparison.Ordinal);
    }

    private void RaiseWarning(string message)
    {
        WarningOccurred?.Invoke(message);
    }
}
