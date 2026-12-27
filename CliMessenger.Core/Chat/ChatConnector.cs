using System.Net;
using CliMessenger.Networking;
using CliMessenger.Protocol;

namespace CliMessenger.Chat;

public enum RelayConnectionState
{
    DerivingKey,
    Connecting,
    WaitingForPeer,
    Handshaking,
}

public sealed record ConnectedPeer(IChatConnection Connection, string PeerNick);

public static class ChatConnector
{
    public static async Task<ConnectedPeer> HostTcpAsync(
        IPAddress address,
        int port,
        string localNick,
        Action<int>? onListening,
        Action? onPeerAccepted,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(address);
        if (!NickValidator.IsValid(localNick, out string nickError))
        {
            throw new ArgumentException(nickError, nameof(localNick));
        }

        using var server = new TcpChatServer(address, port);
        int boundPort = server.Start();
        onListening?.Invoke(boundPort);

        ChatConnection connection = await server.AcceptAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            onPeerAccepted?.Invoke();
            string peerNick = await ChatHandshake.RunHostAsync(connection, localNick, cancellationToken)
                .ConfigureAwait(false);
            return new ConnectedPeer(connection, peerNick);
        }
        catch
        {
            await connection.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    public static Task<ConnectedPeer> ConnectTcpAsync(
        IPAddress address,
        int port,
        string localNick,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(address);
        return ConnectTcpCoreAsync(
            ct => TcpChatTransport.ConnectAsync(address, port, ct),
            new IPEndPoint(address, port).ToString(),
            localNick,
            cancellationToken);
    }

    public static Task<ConnectedPeer> ConnectTcpAsync(
        string host,
        int port,
        string localNick,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(host);
        string trimmed = host.Trim();
        return ConnectTcpCoreAsync(
            ct => IPAddress.TryParse(trimmed, out IPAddress? ip)
                ? TcpChatTransport.ConnectAsync(ip, port, ct)
                : TcpChatTransport.ConnectAsync(trimmed, port, ct),
            $"{trimmed}:{port}",
            localNick,
            cancellationToken);
    }

    public static async Task<ConnectedPeer> ConnectRelayAsync(
        Uri relayUri,
        string roomName,
        string password,
        string localNick,
        Action<RelayConnectionState>? onStateChanged,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(relayUri);
        if (!NickValidator.IsValid(localNick, out string nickError))
        {
            throw new ArgumentException(nickError, nameof(localNick));
        }

        if (!RoomCredentials.TryNormalizeRoomName(roomName, out string normalizedRoom, out string roomError))
        {
            throw new HandshakeException(roomError);
        }

        if (!RoomCredentials.IsValidPassword(password, out string passwordError))
        {
            throw new HandshakeException(passwordError);
        }

        onStateChanged?.Invoke(RelayConnectionState.DerivingKey);
        string authToken = await Task.Run(
                () => RoomCredentials.DeriveAuthToken(normalizedRoom, password),
                cancellationToken)
            .ConfigureAwait(false);

        onStateChanged?.Invoke(RelayConnectionState.Connecting);
        RelayJoinResult joined = await RelayChatTransport.JoinRoomAsync(
                relayUri,
                normalizedRoom,
                authToken,
                () => onStateChanged?.Invoke(RelayConnectionState.WaitingForPeer),
                cancellationToken)
            .ConfigureAwait(false);

        try
        {
            onStateChanged?.Invoke(RelayConnectionState.Handshaking);
            string peerNick = joined.IsHost
                ? await ChatHandshake.RunHostAsync(joined.Connection, localNick, cancellationToken).ConfigureAwait(false)
                : await ChatHandshake.RunClientAsync(joined.Connection, localNick, cancellationToken).ConfigureAwait(false);
            return new ConnectedPeer(joined.Connection, peerNick);
        }
        catch
        {
            await joined.Connection.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    private static async Task<ConnectedPeer> ConnectTcpCoreAsync(
        Func<CancellationToken, Task<ChatConnection>> connectFunc,
        string endpointLabel,
        string localNick,
        CancellationToken cancellationToken)
    {
        if (!NickValidator.IsValid(localNick, out string nickError))
        {
            throw new ArgumentException(nickError, nameof(localNick));
        }

        ChatConnection connection;
        using (var connectCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
        {
            connectCts.CancelAfter(TimeSpan.FromSeconds(ProtocolConstants.HandshakeTimeoutSeconds));
            try
            {
                connection = await connectFunc(connectCts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                throw new TimeoutException($"Connection to {endpointLabel} timed out.");
            }
        }

        try
        {
            string peerNick = await ChatHandshake.RunClientAsync(connection, localNick, cancellationToken)
                .ConfigureAwait(false);
            return new ConnectedPeer(connection, peerNick);
        }
        catch
        {
            await connection.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }
}
