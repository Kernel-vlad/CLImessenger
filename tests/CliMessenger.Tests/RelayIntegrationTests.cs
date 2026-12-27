using System.Net;
using System.Net.WebSockets;
using System.Threading.Channels;
using CliMessenger.Chat;
using CliMessenger.Protocol;
using CliMessenger.Relay;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace CliMessenger.Tests;

public class RelayIntegrationTests : IAsyncLifetime
{
    private WebApplication? _app;
    private Uri _relayUri = null!;

    public async Task InitializeAsync()
    {
        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        builder.WebHost.ConfigureKestrel(options => options.Listen(IPAddress.Loopback, 0));
        builder.Services.AddSingleton<RoomRegistry>();

        _app = builder.Build();
        _app.UseWebSockets(new WebSocketOptions { KeepAliveInterval = TimeSpan.FromSeconds(10) });
        _app.MapGet("/health", () => Results.Text("ok", "text/plain"));
        _app.Map(ProtocolConstants.RelayWebSocketPath, async (HttpContext context, RoomRegistry registry) =>
        {
            if (!context.WebSockets.IsWebSocketRequest)
            {
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                return;
            }

            using WebSocket socket = await context.WebSockets.AcceptWebSocketAsync().ConfigureAwait(false);
            string remoteIp = context.Connection.RemoteIpAddress?.ToString() ?? "loopback";
            await HandleRelaySocketAsync(socket, registry, remoteIp, context.RequestAborted).ConfigureAwait(false);
        });

        await _app.StartAsync();
        string address = _app.Services.GetRequiredService<IServer>()
            .Features.Get<IServerAddressesFeature>()!
            .Addresses.Single();
        var httpUri = new Uri(address);
        _relayUri = new Uri($"ws://{httpUri.Host}:{httpUri.Port}{ProtocolConstants.RelayWebSocketPath}");
    }

    public async Task DisposeAsync()
    {
        if (_app is not null)
        {
            await _app.StopAsync();
            await _app.DisposeAsync();
        }
    }

    [Fact]
    public async Task TwoPeersWithSameRoomAndPassword_ExchangeMessagesOverRelay()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var aliceWaiting = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        Task<ConnectedPeer> aliceTask = ChatConnector.ConnectRelayAsync(
            _relayUri,
            "Friends-Room",
            "secret-pass",
            "Alice",
            state =>
            {
                if (state == RelayConnectionState.WaitingForPeer)
                {
                    aliceWaiting.TrySetResult();
                }
            },
            cts.Token);

        await aliceWaiting.Task.WaitAsync(cts.Token);

        ConnectedPeer bob = await ChatConnector.ConnectRelayAsync(
            _relayUri,
            "friends-room",
            "secret-pass",
            "Bob",
            null,
            cts.Token);

        ConnectedPeer alice = await aliceTask.WaitAsync(cts.Token);

        Assert.Equal("Bob", alice.PeerNick);
        Assert.Equal("Alice", bob.PeerNick);

        await using var aliceSession = new ChatSession(alice.Connection, "Alice", alice.PeerNick);
        await using var bobSession = new ChatSession(bob.Connection, "Bob", bob.PeerNick);

        Channel<ChatMessage> aliceIncoming = Channel.CreateUnbounded<ChatMessage>();
        Channel<string> aliceDisconnected = Channel.CreateUnbounded<string>();
        aliceSession.ChatReceived += msg => aliceIncoming.Writer.TryWrite(msg);
        aliceSession.Disconnected += reason => aliceDisconnected.Writer.TryWrite(reason);

        aliceSession.Start(cts.Token);
        bobSession.Start(cts.Token);

        await bobSession.SendChatAsync("Привіт через ретранслятор!", cts.Token);
        ChatMessage received = await aliceIncoming.Reader.ReadAsync(cts.Token);
        Assert.Equal("Привіт через ретранслятор!", received.Text);
        Assert.Equal("Bob", received.From);

        await bobSession.CloseAsync(sendBye: true);
        string reason = await aliceDisconnected.Reader.ReadAsync(cts.Token);
        Assert.Equal("Bob left the chat.", reason);

        await aliceSession.CloseAsync(sendBye: false);
    }

    [Fact]
    public async Task WrongPassword_IsRejected_WithoutDisruptingWaitingHost()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var aliceWaiting = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        Task<ConnectedPeer> aliceTask = ChatConnector.ConnectRelayAsync(
            _relayUri,
            "protected-room",
            "correct-pass",
            "Alice",
            state =>
            {
                if (state == RelayConnectionState.WaitingForPeer)
                {
                    aliceWaiting.TrySetResult();
                }
            },
            cts.Token);

        await aliceWaiting.Task.WaitAsync(cts.Token);

        HandshakeException wrongPassError = await Assert.ThrowsAsync<HandshakeException>(() =>
            ChatConnector.ConnectRelayAsync(_relayUri, "protected-room", "wrong-pass", "Eve", null, cts.Token));
        Assert.Contains("password", wrongPassError.Message, StringComparison.OrdinalIgnoreCase);

        ConnectedPeer bob = await ChatConnector.ConnectRelayAsync(
            _relayUri,
            "protected-room",
            "correct-pass",
            "Bob",
            null,
            cts.Token);
        ConnectedPeer alice = await aliceTask.WaitAsync(cts.Token);

        Assert.Equal("Bob", alice.PeerNick);
        Assert.Equal("Alice", bob.PeerNick);

        // Third peer must be rejected while room is active.
        HandshakeException fullError = await Assert.ThrowsAsync<HandshakeException>(() =>
            ChatConnector.ConnectRelayAsync(_relayUri, "protected-room", "correct-pass", "Carol", null, cts.Token));
        Assert.Contains("full", fullError.Message, StringComparison.OrdinalIgnoreCase);

        await bob.Connection.DisposeAsync();
        await alice.Connection.DisposeAsync();
    }

    private static async Task HandleRelaySocketAsync(
        WebSocket socket,
        RoomRegistry registry,
        string remoteIp,
        CancellationToken cancellationToken)
    {
        // Invoke the relay handler in CliMessenger.Relay via its public RoomRegistry to avoid exposing internals.
        var handlerType = typeof(RoomRegistry).Assembly.GetType("RelayHandler", throwOnError: true)!;
        var method = handlerType.GetMethod("HandleConnectionAsync")!;
        await ((Task)method.Invoke(null, [socket, registry, remoteIp, cancellationToken])!).ConfigureAwait(false);
    }
}
