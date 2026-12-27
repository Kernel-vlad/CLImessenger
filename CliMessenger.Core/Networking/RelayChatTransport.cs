using System.Net.WebSockets;
using CliMessenger.Protocol;

namespace CliMessenger.Networking;

public sealed record RelayJoinResult(IChatConnection Connection, bool IsHost);

public static class RelayChatTransport
{
    public static async Task<RelayJoinResult> JoinRoomAsync(
        Uri relayUri,
        string normalizedRoomName,
        string authToken,
        Action? onWaitingForPeer,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(relayUri);
        ArgumentException.ThrowIfNullOrWhiteSpace(normalizedRoomName);
        ArgumentException.ThrowIfNullOrEmpty(authToken);

        var webSocket = new ClientWebSocket();
        webSocket.Options.KeepAliveInterval = TimeSpan.FromSeconds(ProtocolConstants.RelayKeepAliveSeconds);

        try
        {
            using (var connectCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
            {
                connectCts.CancelAfter(TimeSpan.FromSeconds(ProtocolConstants.RelayConnectTimeoutSeconds));
                try
                {
                    await webSocket.ConnectAsync(relayUri, connectCts.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                {
                    throw new HandshakeException($"Connection to relay '{relayUri}' timed out.");
                }
                catch (WebSocketException ex)
                {
                    throw new HandshakeException($"Could not connect to relay '{relayUri}': {ex.Message}", ex);
                }
            }

            var connection = new WebSocketChatConnection(webSocket);
            try
            {
                var join = new RelayEnvelope
                {
                    Type = RelayMessageTypes.JoinRoom,
                    Room = normalizedRoomName,
                    AuthToken = authToken,
                };

                byte[] payload = ProtocolJson.SerializeRelayUtf8Bytes(join);
                await connection.SendTextPayloadAsync(payload, cancellationToken).ConfigureAwait(false);

                var receiveBuffer = new byte[4096];
                while (true)
                {
                    string? raw;
                    try
                    {
                        raw = await WebSocketChatConnection.ReceiveTextFrameAsync(webSocket, receiveBuffer, cancellationToken)
                            .ConfigureAwait(false);
                    }
                    catch (WebSocketException ex)
                    {
                        throw new HandshakeException($"Relay connection error: {ex.Message}", ex);
                    }
                    catch (ProtocolException ex)
                    {
                        throw new HandshakeException($"Invalid relay response: {ex.Message}", ex);
                    }

                    if (raw is null)
                    {
                        throw new HandshakeException("Relay closed the connection before the peer joined.");
                    }

                    RelayEnvelope response;
                    try
                    {
                        response = ProtocolJson.DeserializeRelay(raw);
                    }
                    catch (ProtocolException ex)
                    {
                        throw new HandshakeException($"Invalid relay message: {ex.Message}", ex);
                    }

                    switch (response.Type)
                    {
                        case RelayMessageTypes.RoomWaiting:
                            onWaitingForPeer?.Invoke();
                            break;

                        case RelayMessageTypes.PeerJoined:
                            return new RelayJoinResult(connection, IsHost: true);

                        case RelayMessageTypes.RoomReady:
                            return new RelayJoinResult(connection, IsHost: false);

                        case RelayMessageTypes.RelayError:
                            string reason = string.IsNullOrWhiteSpace(response.Error)
                                ? "unknown relay error"
                                : response.Error.Trim();
                            throw new HandshakeException(reason);

                        default:
                            throw new HandshakeException($"Unexpected relay message type '{response.Type}'.");
                    }
                }
            }
            catch
            {
                await connection.DisposeAsync().ConfigureAwait(false);
                throw;
            }
        }
        catch
        {
            webSocket.Dispose();
            throw;
        }
    }
}
