using System.Net.Sockets;
using System.Text;
using CliMessenger.Protocol;

namespace CliMessenger.Networking;

public sealed class ChatConnection : IAsyncDisposable
{
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private readonly TcpClient _client;
    private readonly NetworkStream _stream;
    private readonly SemaphoreSlim _writeLock = new(1, 1);
    private readonly byte[] _readBuffer = new byte[4096];
    private readonly byte[] _pending = new byte[ProtocolConstants.MaxFrameBytes];
    private int _pendingLength;
    private int _readStart;
    private int _readEnd;
    private int _disposed;

    public ChatConnection(TcpClient client)
    {
        ArgumentNullException.ThrowIfNull(client);
        _client = client;
        try
        {
            _stream = client.GetStream();
        }
        catch
        {
            client.Dispose();
            throw;
        }
    }

    public async Task SendAsync(ChatEnvelope envelope, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        byte[] frame = ProtocolJson.SerializeFrame(envelope);

        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        await _writeLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
            await _stream.WriteAsync(frame, cancellationToken).ConfigureAwait(false);
            await _stream.FlushAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _writeLock.Release();
        }
    }

    public async Task<ChatEnvelope?> ReceiveAsync(CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);

        while (true)
        {
            if (_readStart < _readEnd)
            {
                int newlineIndex = _readBuffer.AsSpan(_readStart, _readEnd - _readStart).IndexOf((byte)'\n');
                if (newlineIndex >= 0)
                {
                    int segmentLength = newlineIndex;
                    long totalLength = (long)_pendingLength + segmentLength;
                    if (totalLength > ProtocolConstants.MaxFrameBytes)
                    {
                        throw new ProtocolException($"Incoming message exceeds {ProtocolConstants.MaxFrameBytes} bytes.");
                    }

                    byte[] lineBytes = new byte[(int)totalLength];
                    if (_pendingLength > 0)
                    {
                        Buffer.BlockCopy(_pending, 0, lineBytes, 0, _pendingLength);
                    }

                    if (segmentLength > 0)
                    {
                        Buffer.BlockCopy(_readBuffer, _readStart, lineBytes, _pendingLength, segmentLength);
                    }

                    _readStart += segmentLength + 1;
                    _pendingLength = 0;

                    int lineLength = lineBytes.Length;
                    if (lineLength > 0 && lineBytes[lineLength - 1] == (byte)'\r')
                    {
                        lineLength--;
                    }

                    string json;
                    try
                    {
                        json = StrictUtf8.GetString(lineBytes, 0, lineLength);
                    }
                    catch (DecoderFallbackException ex)
                    {
                        throw new ProtocolException("Message frame is not valid UTF-8.", ex);
                    }

                    return ProtocolJson.Deserialize(json);
                }

                int remaining = _readEnd - _readStart;
                if (_pendingLength + remaining > ProtocolConstants.MaxFrameBytes)
                {
                    throw new ProtocolException($"Incoming message exceeds {ProtocolConstants.MaxFrameBytes} bytes.");
                }

                Buffer.BlockCopy(_readBuffer, _readStart, _pending, _pendingLength, remaining);
                _pendingLength += remaining;
                _readStart = _readEnd = 0;
            }

            int read = await _stream.ReadAsync(_readBuffer.AsMemory(), cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                if (_pendingLength > 0)
                {
                    throw new ProtocolException("Connection closed in the middle of a message.");
                }

                return null;
            }

            _readStart = 0;
            _readEnd = read;
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        try
        {
            _stream.Dispose();
        }
        catch (IOException)
        {
        }

        _client.Dispose();
    }

    public ValueTask DisposeAsync()
    {
        Dispose();
        return ValueTask.CompletedTask;
    }
}
