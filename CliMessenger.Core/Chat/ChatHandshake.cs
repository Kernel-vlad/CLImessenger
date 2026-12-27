using System.Net.Sockets;
using CliMessenger.Networking;
using CliMessenger.Protocol;

namespace CliMessenger.Chat;

public static class ChatHandshake
{
    public static async Task<string> RunHostAsync(
        IChatConnection connection,
        string localNick,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentException.ThrowIfNullOrWhiteSpace(localNick);

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(ProtocolConstants.HandshakeTimeoutSeconds));

        try
        {
            ChatEnvelope? hello = await connection.ReceiveAsync(timeoutCts.Token).ConfigureAwait(false);
            if (hello is null)
            {
                throw new HandshakeException("Peer closed the connection before the handshake.");
            }

            if (hello.Type != MessageTypes.Hello)
            {
                await TrySendErrorAsync(connection, localNick, "Expected a hello message.", cancellationToken).ConfigureAwait(false);
                throw new HandshakeException("Peer sent an unexpected handshake message.");
            }

            if (hello.ProtocolVersion != ProtocolConstants.Version)
            {
                string version = hello.ProtocolVersion?.ToString() ?? "none";
                await TrySendErrorAsync(
                    connection,
                    localNick,
                    $"Unsupported protocol version {version}. Expected {ProtocolConstants.Version}.",
                    cancellationToken).ConfigureAwait(false);
                throw new HandshakeException($"Unsupported protocol version: {version}.");
            }

            if (!NickValidator.IsValid(hello.From, out string nickError))
            {
                await TrySendErrorAsync(connection, localNick, $"Invalid nickname: {nickError}", cancellationToken).ConfigureAwait(false);
                throw new HandshakeException($"Peer sent an invalid nickname: {nickError}");
            }

            string peerNick = hello.From!;
            if (string.Equals(peerNick, localNick, StringComparison.OrdinalIgnoreCase))
            {
                await TrySendErrorAsync(connection, localNick, "Nickname is already used by the host.", cancellationToken).ConfigureAwait(false);
                throw new HandshakeException("Peer uses the same nickname as the host.");
            }

            var ack = new ChatEnvelope
            {
                Type = MessageTypes.HelloAck,
                ProtocolVersion = ProtocolConstants.Version,
                From = localNick,
                Status = "online",
                TimestampUtc = DateTimeOffset.UtcNow,
            };

            await connection.SendAsync(ack, timeoutCts.Token).ConfigureAwait(false);
            return peerNick;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new HandshakeException("Handshake timed out.");
        }
        catch (HandshakeException)
        {
            throw;
        }
        catch (ProtocolException ex)
        {
            throw new HandshakeException($"Invalid handshake message: {ex.Message}", ex);
        }
        catch (IOException ex)
        {
            throw new HandshakeException($"Connection error during handshake: {ex.Message}", ex);
        }
        catch (SocketException ex)
        {
            throw new HandshakeException($"Connection error during handshake: {ex.Message}", ex);
        }
    }

    public static async Task<string> RunClientAsync(
        IChatConnection connection,
        string localNick,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentException.ThrowIfNullOrWhiteSpace(localNick);

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(ProtocolConstants.HandshakeTimeoutSeconds));

        try
        {
            var hello = new ChatEnvelope
            {
                Type = MessageTypes.Hello,
                ProtocolVersion = ProtocolConstants.Version,
                From = localNick,
                Status = "online",
                TimestampUtc = DateTimeOffset.UtcNow,
            };

            await connection.SendAsync(hello, timeoutCts.Token).ConfigureAwait(false);
            ChatEnvelope? response = await connection.ReceiveAsync(timeoutCts.Token).ConfigureAwait(false);
            if (response is null)
            {
                throw new HandshakeException("Host closed the connection during the handshake.");
            }

            if (response.Type == MessageTypes.Error)
            {
                string reason = string.IsNullOrWhiteSpace(response.Error) ? "unknown reason" : response.Error.Trim();
                throw new HandshakeException($"Host rejected the connection: {reason}");
            }

            if (response.Type != MessageTypes.HelloAck)
            {
                throw new HandshakeException("Host sent an unexpected handshake response.");
            }

            if (response.ProtocolVersion != ProtocolConstants.Version)
            {
                string version = response.ProtocolVersion?.ToString() ?? "none";
                throw new HandshakeException($"Host uses an unsupported protocol version: {version}.");
            }

            if (!NickValidator.IsValid(response.From, out string nickError))
            {
                throw new HandshakeException($"Host sent an invalid nickname: {nickError}");
            }

            string hostNick = response.From!;
            if (string.Equals(hostNick, localNick, StringComparison.OrdinalIgnoreCase))
            {
                throw new HandshakeException("Host uses the same nickname as the client.");
            }

            return hostNick;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new HandshakeException("Handshake timed out.");
        }
        catch (HandshakeException)
        {
            throw;
        }
        catch (ProtocolException ex)
        {
            throw new HandshakeException($"Invalid handshake message: {ex.Message}", ex);
        }
        catch (IOException ex)
        {
            throw new HandshakeException($"Connection error during handshake: {ex.Message}", ex);
        }
        catch (SocketException ex)
        {
            throw new HandshakeException($"Connection error during handshake: {ex.Message}", ex);
        }
    }

    private static async Task TrySendErrorAsync(
        IChatConnection connection,
        string from,
        string message,
        CancellationToken cancellationToken)
    {
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            cts.CancelAfter(TimeSpan.FromSeconds(2));
            var error = new ChatEnvelope
            {
                Type = MessageTypes.Error,
                ProtocolVersion = ProtocolConstants.Version,
                From = from,
                Error = message,
            };

            await connection.SendAsync(error, cts.Token).ConfigureAwait(false);
        }
        catch
        {
        }
    }
}
