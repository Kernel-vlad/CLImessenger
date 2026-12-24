using System.Threading.Channels;
using CliMessenger.Chat;
using CliMessenger.Networking;

namespace CliMessenger.Tests;

public class ChatSessionTests
{
    private static CancellationTokenSource CreateTimeout()
    {
        return new CancellationTokenSource(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task Sessions_ExchangeTypingChatAndLeaveEvents()
    {
        using var cts = CreateTimeout();
        LoopbackPair pair = await LoopbackPair.ConnectAsync(cts.Token);
        await using var aliceConnection = new ChatConnection(pair.B);
        await using var bobConnection = new ChatConnection(pair.A);

        Task<string> hostHandshake = ChatHandshake.RunHostAsync(aliceConnection, "Alice", cts.Token);
        Task<string> clientHandshake = ChatHandshake.RunClientAsync(bobConnection, "Bob", cts.Token);
        Assert.Equal("Bob", await hostHandshake);
        Assert.Equal("Alice", await clientHandshake);

        await using var alice = new ChatSession(aliceConnection, "Alice", "Bob");
        await using var bob = new ChatSession(bobConnection, "Bob", "Alice");

        Channel<bool> typingEvents = Channel.CreateUnbounded<bool>();
        Channel<ChatMessage> chatEvents = Channel.CreateUnbounded<ChatMessage>();
        Channel<string> disconnectEvents = Channel.CreateUnbounded<string>();

        alice.PeerTypingChanged += typing => typingEvents.Writer.TryWrite(typing);
        alice.ChatReceived += message => chatEvents.Writer.TryWrite(message);
        alice.Disconnected += reason => disconnectEvents.Writer.TryWrite(reason);

        alice.Start(cts.Token);
        bob.Start(cts.Token);

        await bob.SendTypingAsync(true, cts.Token);
        Assert.True(await typingEvents.Reader.ReadAsync(cts.Token));
        await bob.SendTypingAsync(false, cts.Token);
        Assert.False(await typingEvents.Reader.ReadAsync(cts.Token));

        ChatMessage sent = await bob.SendChatAsync("  Привіт, Алісо!  ", cts.Token);
        Assert.Equal(ChatDirection.Sent, sent.Direction);
        Assert.Equal("Привіт, Алісо!", sent.Text);

        ChatMessage received = await chatEvents.Reader.ReadAsync(cts.Token);
        Assert.Equal(ChatDirection.Received, received.Direction);
        Assert.Equal("Bob", received.Peer);
        Assert.Equal("Bob", received.From);
        Assert.Equal("Привіт, Алісо!", received.Text);
        Assert.NotEqual(default, received.TimestampUtc);

        await bob.CloseAsync(sendBye: true);
        string disconnectReason = await disconnectEvents.Reader.ReadAsync(cts.Token);
        Assert.Equal("Bob left the chat.", disconnectReason);

        await alice.CloseAsync(sendBye: false);
    }
}
