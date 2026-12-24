using CliMessenger.Chat;
using CliMessenger.Networking;
using CliMessenger.Protocol;

namespace CliMessenger.Tests;

public class ChatHandshakeTests
{
    private static CancellationTokenSource CreateTimeout()
    {
        return new CancellationTokenSource(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task Handshake_ExchangesNicknames()
    {
        using var cts = CreateTimeout();
        LoopbackPair pair = await LoopbackPair.ConnectAsync(cts.Token);
        await using var hostConnection = new ChatConnection(pair.B);
        await using var clientConnection = new ChatConnection(pair.A);

        Task<string> hostTask = ChatHandshake.RunHostAsync(hostConnection, "Alice", cts.Token);
        Task<string> clientTask = ChatHandshake.RunClientAsync(clientConnection, "Bob", cts.Token);

        Assert.Equal("Bob", await hostTask);
        Assert.Equal("Alice", await clientTask);
    }

    [Fact]
    public async Task Handshake_RejectsDuplicateNicknameIgnoringCase()
    {
        using var cts = CreateTimeout();
        LoopbackPair pair = await LoopbackPair.ConnectAsync(cts.Token);
        await using var hostConnection = new ChatConnection(pair.B);
        await using var clientConnection = new ChatConnection(pair.A);

        Task<string> hostTask = ChatHandshake.RunHostAsync(hostConnection, "Alice", cts.Token);
        Task<string> clientTask = ChatHandshake.RunClientAsync(clientConnection, "alice", cts.Token);

        HandshakeException hostError = await Assert.ThrowsAsync<HandshakeException>(() => hostTask);
        HandshakeException clientError = await Assert.ThrowsAsync<HandshakeException>(() => clientTask);

        Assert.Contains("same nickname", hostError.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("rejected", clientError.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("already used by the host", clientError.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Host_RejectsUnsupportedProtocolVersion_AndSendsError()
    {
        using var cts = CreateTimeout();
        LoopbackPair pair = await LoopbackPair.ConnectAsync(cts.Token);
        await using var hostConnection = new ChatConnection(pair.B);
        await using var clientConnection = new ChatConnection(pair.A);

        Task<string> hostTask = ChatHandshake.RunHostAsync(hostConnection, "Alice", cts.Token);
        await clientConnection.SendAsync(
            new ChatEnvelope
            {
                Type = MessageTypes.Hello,
                ProtocolVersion = 999,
                From = "Bob",
            },
            cts.Token);

        HandshakeException hostError = await Assert.ThrowsAsync<HandshakeException>(() => hostTask);
        Assert.Contains("Unsupported protocol version", hostError.Message);

        ChatEnvelope? error = await clientConnection.ReceiveAsync(cts.Token);
        Assert.NotNull(error);
        Assert.Equal(MessageTypes.Error, error!.Type);
        Assert.Contains("Unsupported protocol version", error.Error);
    }

    [Fact]
    public async Task Host_RejectsUnexpectedFirstMessage_AndSendsError()
    {
        using var cts = CreateTimeout();
        LoopbackPair pair = await LoopbackPair.ConnectAsync(cts.Token);
        await using var hostConnection = new ChatConnection(pair.B);
        await using var clientConnection = new ChatConnection(pair.A);

        Task<string> hostTask = ChatHandshake.RunHostAsync(hostConnection, "Alice", cts.Token);
        await clientConnection.SendAsync(
            new ChatEnvelope
            {
                Type = MessageTypes.Chat,
                From = "Bob",
                Text = "hi",
            },
            cts.Token);

        HandshakeException hostError = await Assert.ThrowsAsync<HandshakeException>(() => hostTask);
        Assert.Contains("unexpected handshake", hostError.Message, StringComparison.OrdinalIgnoreCase);

        ChatEnvelope? error = await clientConnection.ReceiveAsync(cts.Token);
        Assert.NotNull(error);
        Assert.Equal(MessageTypes.Error, error!.Type);
        Assert.Contains("Expected a hello message", error.Error);
    }
}
