using System.Net.WebSockets;
using System.Text;

namespace CliMessenger.V2;

public sealed class MessengerSocketClient : IAsyncDisposable
{
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private readonly Uri _wsUri;
    private readonly string _accessToken;
    private readonly SemaphoreSlim _writeLock = new(1, 1);
    private ClientWebSocket? _socket;
    private CancellationTokenSource? _loopCts;
    private Task? _receiveLoop;
    private int _disposed;

    public MessengerSocketClient(Uri serverBaseUri, string accessToken)
    {
        ArgumentNullException.ThrowIfNull(serverBaseUri);
        ArgumentException.ThrowIfNullOrWhiteSpace(accessToken);
        _wsUri = MessengerApiClient.BuildWebSocketUri(serverBaseUri);
        _accessToken = accessToken;
    }

    public event Action? Connected;
    public event Action<string>? Disconnected;
    public event Action<MessageDto>? MessageReceived;
    public event Action<WsEnvelope>? MessageAcked;
    public event Action<Guid, Guid, bool>? TypingChanged;
    public event Action<Guid, bool>? PresenceChanged;
    public event Action<Guid, Guid, long>? ReadUpdated;
    public event Action<WsEnvelope>? ConversationEvent;

    public bool IsConnected => _socket?.State == WebSocketState.Open;

    public async Task ConnectAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);

        var socket = new ClientWebSocket();
        socket.Options.KeepAliveInterval = TimeSpan.FromSeconds(V2Constants.KeepAliveSeconds);

        try
        {
            using (var connectCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
            {
                connectCts.CancelAfter(TimeSpan.FromSeconds(45));
                await socket.ConnectAsync(_wsUri, connectCts.Token).ConfigureAwait(false);
            }

            await SendRawAsync(socket, new WsEnvelope
            {
                Type = WsEventTypes.Auth,
                Token = _accessToken,
            }, cancellationToken).ConfigureAwait(false);

            WsEnvelope? authResp = await ReceiveEnvelopeAsync(socket, new byte[4096], cancellationToken).ConfigureAwait(false);
            if (authResp is null || authResp.Type != WsEventTypes.AuthOk)
            {
                string error = authResp?.Error ?? "WebSocket authentication failed.";
                throw new InvalidOperationException(error);
            }

            _socket = socket;
            _loopCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            Connected?.Invoke();
            _receiveLoop = Task.Run(() => ReceiveLoopAsync(socket, _loopCts.Token));
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    public Task SendMessageAsync(Guid conversationId, string clientMessageId, string text, CancellationToken ct = default)
    {
        return SendAsync(new WsEnvelope
        {
            Type = WsEventTypes.MessageSend,
            ConversationId = conversationId,
            ClientMessageId = clientMessageId,
            Text = text,
        }, ct);
    }

    public Task SendTypingAsync(Guid conversationId, bool isTyping, CancellationToken ct = default)
    {
        return SendAsync(new WsEnvelope
        {
            Type = WsEventTypes.Typing,
            ConversationId = conversationId,
            IsTyping = isTyping,
        }, ct);
    }

    public Task SendAsync(WsEnvelope envelope, CancellationToken ct = default)
    {
        ClientWebSocket? socket = _socket;
        if (socket is null || socket.State != WebSocketState.Open)
        {
            throw new InvalidOperationException("WebSocket is not connected.");
        }

        return SendRawAsync(socket, envelope, ct);
    }

    private async Task SendRawAsync(ClientWebSocket socket, WsEnvelope envelope, CancellationToken ct)
    {
        byte[] payload = V2Json.SerializeWsBytes(envelope);
        await _writeLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await socket.SendAsync(payload.AsMemory(), WebSocketMessageType.Text, endOfMessage: true, ct)
                .ConfigureAwait(false);
        }
        finally
        {
            _writeLock.Release();
        }
    }

    private async Task ReceiveLoopAsync(ClientWebSocket socket, CancellationToken ct)
    {
        byte[] buffer = new byte[4096];
        string disconnectReason = "Disconnected.";
        try
        {
            while (!ct.IsCancellationRequested && socket.State == WebSocketState.Open)
            {
                WsEnvelope? env = await ReceiveEnvelopeAsync(socket, buffer, ct).ConfigureAwait(false);
                if (env is null)
                {
                    disconnectReason = "Server closed the connection.";
                    break;
                }

                Dispatch(env);
            }
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception ex)
        {
            disconnectReason = ex.Message;
        }
        finally
        {
            if (!ct.IsCancellationRequested)
            {
                Disconnected?.Invoke(disconnectReason);
            }
        }
    }

    private void Dispatch(WsEnvelope env)
    {
        switch (env.Type)
        {
            case WsEventTypes.MessageNew when env.Message is not null:
                MessageReceived?.Invoke(env.Message);
                break;

            case WsEventTypes.MessageAck:
                MessageAcked?.Invoke(env);
                break;

            case WsEventTypes.Typing when env.ConversationId.HasValue && env.UserId.HasValue:
                TypingChanged?.Invoke(env.ConversationId.Value, env.UserId.Value, env.IsTyping == true);
                break;

            case WsEventTypes.Presence when env.UserId.HasValue:
                PresenceChanged?.Invoke(env.UserId.Value, env.IsOnline == true);
                break;

            case WsEventTypes.ReadUpdated when env.ConversationId.HasValue && env.UserId.HasValue && env.MessageId.HasValue:
                ReadUpdated?.Invoke(env.ConversationId.Value, env.UserId.Value, env.MessageId.Value);
                break;

            case WsEventTypes.ConversationCreated:
            case WsEventTypes.ConversationUpdated:
            case WsEventTypes.MemberJoined:
            case WsEventTypes.MemberLeft:
                ConversationEvent?.Invoke(env);
                break;
        }
    }

    private static async Task<WsEnvelope?> ReceiveEnvelopeAsync(WebSocket socket, byte[] buffer, CancellationToken ct)
    {
        using var stream = new MemoryStream();
        while (true)
        {
            ValueWebSocketReceiveResult result = await socket.ReceiveAsync(buffer.AsMemory(), ct).ConfigureAwait(false);
            if (result.MessageType == WebSocketMessageType.Close)
            {
                return null;
            }

            if (result.MessageType != WebSocketMessageType.Text)
            {
                throw new InvalidOperationException("Expected text WebSocket message.");
            }

            if (stream.Length + result.Count > V2Constants.MaxFrameBytes)
            {
                throw new InvalidOperationException($"Incoming frame exceeds {V2Constants.MaxFrameBytes} bytes.");
            }

            if (result.Count > 0)
            {
                stream.Write(buffer, 0, result.Count);
            }

            if (result.EndOfMessage)
            {
                string json = StrictUtf8.GetString(stream.GetBuffer(), 0, (int)stream.Length);
                return V2Json.DeserializeWs(json);
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        _loopCts?.Cancel();
        ClientWebSocket? socket = _socket;
        _socket = null;
        if (socket is not null)
        {
            try
            {
                if (socket.State is WebSocketState.Open or WebSocketState.CloseReceived)
                {
                    using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(1));
                    await socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "bye", cts.Token)
                        .ConfigureAwait(false);
                }
            }
            catch
            {
            }
            finally
            {
                socket.Dispose();
            }
        }

        if (_receiveLoop is not null)
        {
            try
            {
                await _receiveLoop.ConfigureAwait(false);
            }
            catch
            {
            }
        }

        _loopCts?.Dispose();
    }
}
