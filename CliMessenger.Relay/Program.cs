using System.Net.WebSockets;
using System.Text;
using CliMessenger.Chat;
using CliMessenger.Protocol;
using CliMessenger.Relay;
using CliMessenger.Relay.Api;
using CliMessenger.Relay.Data;
using CliMessenger.Relay.Services;
using CliMessenger.V2;
using Microsoft.EntityFrameworkCore;

WebApplicationBuilder builder = WebApplication.CreateBuilder(args);

string? portEnv = Environment.GetEnvironmentVariable("PORT");
if (int.TryParse(portEnv, out int envPort) && envPort is > 0 and <= 65535)
{
    builder.WebHost.UseUrls($"http://0.0.0.0:{envPort}");
}

string? databaseUrl = Environment.GetEnvironmentVariable("DATABASE_URL")
    ?? builder.Configuration.GetConnectionString("Default");

builder.Services.AddDbContext<MessengerDbContext>(options =>
{
    if (!string.IsNullOrWhiteSpace(databaseUrl))
    {
        string npgsqlConnection = DatabaseUrlHelper.ToNpgsqlConnectionString(databaseUrl);
        options.UseNpgsql(npgsqlConnection);
    }
    else
    {
        options.UseSqlite("Data Source=climessenger.db");
    }
});

builder.Services.AddSingleton<RoomRegistry>();
builder.Services.AddSingleton<ConnectionHub>();
builder.Services.AddSingleton<AuthRateLimiter>();
builder.Services.AddScoped<AuthService>();
builder.Services.AddScoped<MessengerService>();

WebApplication app = builder.Build();

using (IServiceScope scope = app.Services.CreateScope())
{
    MessengerDbContext db = scope.ServiceProvider.GetRequiredService<MessengerDbContext>();
    await db.Database.EnsureCreatedAsync();
}

app.UseWebSockets(new WebSocketOptions
{
    KeepAliveInterval = TimeSpan.FromSeconds(ProtocolConstants.RelayKeepAliveSeconds),
});

app.MapGet("/health", () => Results.Text("ok", "text/plain"));

// v2 API + multiplexed WebSocket
app.MapMessengerV2();

// Legacy v1 room relay endpoint
app.Map(ProtocolConstants.RelayWebSocketPath, async (HttpContext context, RoomRegistry registry) =>
{
    if (!context.WebSockets.IsWebSocketRequest)
    {
        context.Response.StatusCode = StatusCodes.Status400BadRequest;
        await context.Response.WriteAsync("WebSocket connection required.").ConfigureAwait(false);
        return;
    }

    using WebSocket socket = await context.WebSockets.AcceptWebSocketAsync().ConfigureAwait(false);
    string remoteIp = context.Connection.RemoteIpAddress?.ToString() ?? "unknown";

    await RelayHandler.HandleConnectionAsync(socket, registry, remoteIp, context.RequestAborted).ConfigureAwait(false);
});

app.Run();

public partial class Program
{
}

internal static class RelayHandler
{
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
    private static readonly TimeSpan JoinTimeout = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan WaitTimeout = TimeSpan.FromMinutes(ProtocolConstants.RoomWaitTimeoutMinutes);

    public static async Task HandleConnectionAsync(
        WebSocket socket,
        RoomRegistry registry,
        string remoteIp,
        CancellationToken requestAborted)
    {
        RelayEnvelope? joinRequest;
        using (var joinCts = CancellationTokenSource.CreateLinkedTokenSource(requestAborted))
        {
            joinCts.CancelAfter(JoinTimeout);
            try
            {
                byte[]? payload = await ReceiveFrameBytesAsync(socket, joinCts.Token).ConfigureAwait(false);
                if (payload is null)
                {
                    return;
                }

                string json = StrictUtf8.GetString(payload);
                joinRequest = ProtocolJson.DeserializeRelay(json);
            }
            catch (OperationCanceledException)
            {
                await TrySendErrorAndCloseAsync(socket, "Timed out waiting for join-room request.").ConfigureAwait(false);
                return;
            }
            catch (DecoderFallbackException)
            {
                await TrySendErrorAndCloseAsync(socket, "Invalid UTF-8 frame.").ConfigureAwait(false);
                return;
            }
            catch (ProtocolException ex)
            {
                await TrySendErrorAndCloseAsync(socket, ex.Message).ConfigureAwait(false);
                return;
            }
            catch (WebSocketException)
            {
                return;
            }
        }

        if (joinRequest.Type != RelayMessageTypes.JoinRoom)
        {
            await TrySendErrorAndCloseAsync(socket, "Expected join-room message.").ConfigureAwait(false);
            return;
        }

        if (!RoomCredentials.TryNormalizeRoomName(joinRequest.Room, out string normalizedRoom, out string roomError))
        {
            await TrySendErrorAndCloseAsync(socket, roomError).ConfigureAwait(false);
            return;
        }

        if (!RoomCredentials.IsValidAuthToken(joinRequest.AuthToken))
        {
            await TrySendErrorAndCloseAsync(socket, "Invalid room auth token.").ConfigureAwait(false);
            return;
        }

        JoinOutcome outcome = registry.TryEnterRoom(normalizedRoom, joinRequest.AuthToken!, socket, remoteIp);
        if (outcome.Kind == JoinOutcomeKind.Rejected)
        {
            await TrySendErrorAndCloseAsync(socket, outcome.Error ?? "Rejected.").ConfigureAwait(false);
            return;
        }

        RoomEntry entry = outcome.Entry!;
        if (outcome.Kind == JoinOutcomeKind.Waiting)
        {
            await HandleHostAsync(socket, entry, registry, requestAborted).ConfigureAwait(false);
        }
        else
        {
            await HandleClientAsync(socket, entry, registry, requestAborted).ConfigureAwait(false);
        }
    }

    private static async Task HandleHostAsync(
        WebSocket hostSocket,
        RoomEntry entry,
        RoomRegistry registry,
        CancellationToken requestAborted)
    {
        try
        {
            await SendRelayEnvelopeAsync(
                hostSocket,
                new RelayEnvelope { Type = RelayMessageTypes.RoomWaiting, Role = RelayRoles.Host },
                requestAborted).ConfigureAwait(false);

            WebSocket? clientSocket;
            byte[]? pendingHostFrame = null;
            using var delayCts = CancellationTokenSource.CreateLinkedTokenSource(requestAborted);
            Task<WebSocket> peerTask = entry.PeerJoinedTcs.Task;
            Task<byte[]?> firstHostReadTask = ReceiveFrameBytesAsync(hostSocket, requestAborted);
            Task timeoutTask = Task.Delay(WaitTimeout, delayCts.Token);

            Task completed = await Task.WhenAny(peerTask, firstHostReadTask, timeoutTask).ConfigureAwait(false);
            await delayCts.CancelAsync().ConfigureAwait(false);

            if (completed == timeoutTask)
            {
                if (!requestAborted.IsCancellationRequested && hostSocket.State == WebSocketState.Open)
                {
                    await TrySendErrorAndCloseAsync(hostSocket, "Room wait timed out.").ConfigureAwait(false);
                }

                return;
            }

            if (completed == firstHostReadTask)
            {
                // Host either disconnected or sent an unexpected frame before peer joined.
                return;
            }

            clientSocket = await peerTask.ConfigureAwait(false);

            await SendRelayEnvelopeAsync(
                hostSocket,
                new RelayEnvelope { Type = RelayMessageTypes.PeerJoined, Role = RelayRoles.Host },
                requestAborted).ConfigureAwait(false);
            entry.HostReadyTcs.TrySetResult();

            using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(requestAborted, entry.SessionCts.Token);

            // Drain the already-in-flight read without ever cancelling hostSocket.ReceiveAsync (which would abort the socket).
            Task completedRead = await Task.WhenAny(firstHostReadTask, Task.Delay(Timeout.Infinite, linkedCts.Token))
                .ConfigureAwait(false);
            if (completedRead != firstHostReadTask)
            {
                return;
            }

            pendingHostFrame = await firstHostReadTask.ConfigureAwait(false);
            if (pendingHostFrame is null)
            {
                return;
            }

            if (clientSocket.State != WebSocketState.Open)
            {
                return;
            }

            await clientSocket.SendAsync(pendingHostFrame.AsMemory(), WebSocketMessageType.Text, endOfMessage: true, linkedCts.Token)
                .ConfigureAwait(false);

            await PumpAsync(hostSocket, clientSocket, linkedCts.Token).ConfigureAwait(false);
        }
        catch (Exception)
        {
            entry.HostReadyTcs.TrySetCanceled();
        }
        finally
        {
            try
            {
                entry.SessionCts.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }

            entry.PeerJoinedTcs.TrySetCanceled();
            registry.RemoveRoom(entry);
            await TryCloseAsync(hostSocket).ConfigureAwait(false);
        }
    }

    private static async Task HandleClientAsync(
        WebSocket clientSocket,
        RoomEntry entry,
        RoomRegistry registry,
        CancellationToken requestAborted)
    {
        try
        {
            await SendRelayEnvelopeAsync(
                clientSocket,
                new RelayEnvelope { Type = RelayMessageTypes.RoomReady, Role = RelayRoles.Client },
                requestAborted).ConfigureAwait(false);

            if (!entry.PeerJoinedTcs.TrySetResult(clientSocket))
            {
                await TrySendErrorAndCloseAsync(clientSocket, "Host disconnected before pairing completed.").ConfigureAwait(false);
                return;
            }

            using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(requestAborted, entry.SessionCts.Token);
            await entry.HostReadyTcs.Task.WaitAsync(linkedCts.Token).ConfigureAwait(false);
            await PumpAsync(clientSocket, entry.HostSocket, linkedCts.Token).ConfigureAwait(false);
        }
        catch (Exception)
        {
        }
        finally
        {
            try
            {
                entry.SessionCts.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }

            registry.RemoveRoom(entry);
            await TryCloseAsync(clientSocket).ConfigureAwait(false);
        }
    }

    private static async Task PumpAsync(WebSocket source, WebSocket destination, CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested && source.State == WebSocketState.Open)
        {
            byte[]? payload;
            try
            {
                payload = await ReceiveFrameBytesAsync(source, cancellationToken).ConfigureAwait(false);
            }
            catch (ProtocolException)
            {
                return;
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (WebSocketException)
            {
                return;
            }

            if (payload is null)
            {
                return;
            }

            if (destination.State != WebSocketState.Open)
            {
                return;
            }

            try
            {
                await destination.SendAsync(payload.AsMemory(), WebSocketMessageType.Text, endOfMessage: true, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch
            {
                return;
            }
        }
    }

    private static async Task<byte[]?> ReceiveFrameBytesAsync(WebSocket socket, CancellationToken cancellationToken)
    {
        byte[] buffer = new byte[4096];
        using var stream = new MemoryStream();

        while (true)
        {
            ValueWebSocketReceiveResult result = await socket.ReceiveAsync(buffer.AsMemory(), cancellationToken)
                .ConfigureAwait(false);

            if (result.MessageType == WebSocketMessageType.Close)
            {
                if (stream.Length > 0)
                {
                    throw new ProtocolException("Connection closed mid-frame.");
                }

                return null;
            }

            if (result.MessageType != WebSocketMessageType.Text)
            {
                throw new ProtocolException("Only text WebSocket messages are supported.");
            }

            if (stream.Length + result.Count > ProtocolConstants.MaxFrameBytes)
            {
                throw new ProtocolException($"Message exceeds {ProtocolConstants.MaxFrameBytes} bytes.");
            }

            if (result.Count > 0)
            {
                stream.Write(buffer, 0, result.Count);
            }

            if (result.EndOfMessage)
            {
                return stream.ToArray();
            }
        }
    }

    private static Task SendRelayEnvelopeAsync(WebSocket socket, RelayEnvelope envelope, CancellationToken cancellationToken)
    {
        byte[] payload = ProtocolJson.SerializeRelayUtf8Bytes(envelope);
        return socket.SendAsync(payload.AsMemory(), WebSocketMessageType.Text, endOfMessage: true, cancellationToken).AsTask();
    }

    private static async Task TrySendErrorAndCloseAsync(WebSocket socket, string message)
    {
        try
        {
            if (socket.State == WebSocketState.Open)
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                await SendRelayEnvelopeAsync(
                    socket,
                    new RelayEnvelope { Type = RelayMessageTypes.RelayError, Error = message },
                    cts.Token).ConfigureAwait(false);
            }
        }
        catch
        {
        }
        finally
        {
            await TryCloseAsync(socket).ConfigureAwait(false);
        }
    }

    private static async Task TryCloseAsync(WebSocket socket)
    {
        try
        {
            if (socket.State is WebSocketState.Open or WebSocketState.CloseReceived)
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(1));
                await socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "closed", cts.Token)
                    .ConfigureAwait(false);
            }
        }
        catch
        {
        }
    }
}
