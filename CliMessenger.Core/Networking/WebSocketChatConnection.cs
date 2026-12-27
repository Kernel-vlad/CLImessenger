using System.Net.WebSockets;
using System.Text;
using CliMessenger.Protocol;

namespace CliMessenger.Networking;

public sealed class WebSocketChatConnection : IChatConnection
{
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private readonly WebSocket _webSocket;
    private readonly SemaphoreSlim _writeLock = new(1, 1);
    private readonly byte[] _receiveBuffer = new byte[4096];
    private int _disposed;

    public WebSocketChatConnection(WebSocket webSocket)
    {
        _webSocket = webSocket ?? throw new ArgumentNullException(nameof(webSocket));
    }

    public async Task SendAsync(ChatEnvelope envelope, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        byte[] payload = ProtocolJson.SerializeUtf8Bytes(envelope);
        await SendTextPayloadAsync(payload, cancellationToken).ConfigureAwait(false);
    }

    public async Task<ChatEnvelope?> ReceiveAsync(CancellationToken cancellationToken)
    {
        string? json = await ReceiveTextFrameAsync(_webSocket, _receiveBuffer, cancellationToken).ConfigureAwait(false);
        return json is null ? null : ProtocolJson.Deserialize(json);
    }

    internal async Task SendTextPayloadAsync(byte[] payload, CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        await _writeLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
            await _webSocket.SendAsync(payload.AsMemory(), WebSocketMessageType.Text, endOfMessage: true, cancellationToken)
                .ConfigureAwait(false);
        }
        finally
        {
            _writeLock.Release();
        }
    }

    internal static async Task<string?> ReceiveTextFrameAsync(
        WebSocket webSocket,
        byte[] buffer,
        CancellationToken cancellationToken)
    {
        using var messageStream = new MemoryStream();

        while (true)
        {
            ValueWebSocketReceiveResult result = await webSocket.ReceiveAsync(buffer.AsMemory(), cancellationToken)
                .ConfigureAwait(false);

            if (result.MessageType == WebSocketMessageType.Close)
            {
                if (messageStream.Length > 0)
                {
                    throw new ProtocolException("Connection closed in the middle of a message.");
                }

                return null;
            }

            if (result.MessageType != WebSocketMessageType.Text)
            {
                throw new ProtocolException("Expected a text WebSocket message.");
            }

            if (messageStream.Length + result.Count > ProtocolConstants.MaxFrameBytes)
            {
                throw new ProtocolException($"Incoming message exceeds {ProtocolConstants.MaxFrameBytes} bytes.");
            }

            if (result.Count > 0)
            {
                messageStream.Write(buffer, 0, result.Count);
            }

            if (result.EndOfMessage)
            {
                if (messageStream.Length == 0)
                {
                    throw new ProtocolException("Empty message frame.");
                }

                try
                {
                    return StrictUtf8.GetString(messageStream.GetBuffer(), 0, (int)messageStream.Length);
                }
                catch (DecoderFallbackException ex)
                {
                    throw new ProtocolException("Message frame is not valid UTF-8.", ex);
                }
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        try
        {
            if (_webSocket.State is WebSocketState.Open or WebSocketState.CloseReceived)
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(1));
                await _webSocket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "bye", cts.Token)
                    .ConfigureAwait(false);
            }
        }
        catch
        {
        }
        finally
        {
            _webSocket.Dispose();
        }
    }
}
