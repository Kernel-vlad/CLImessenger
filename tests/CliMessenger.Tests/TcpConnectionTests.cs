using System.Net.Sockets;
using System.Text;
using CliMessenger.Networking;
using CliMessenger.Protocol;

namespace CliMessenger.Tests;

public class TcpConnectionTests
{
    private static CancellationTokenSource CreateTimeout()
    {
        return new CancellationTokenSource(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task SendAndReceive_RoundTripsMultipleEnvelopesInOrder()
    {
        using var cts = CreateTimeout();
        LoopbackPair pair = await LoopbackPair.ConnectAsync(cts.Token);
        await using var sender = new ChatConnection(pair.A);
        await using var receiver = new ChatConnection(pair.B);

        DateTimeOffset timestamp = DateTimeOffset.UtcNow;
        var first = new ChatEnvelope
        {
            Type = MessageTypes.Chat,
            Id = "1",
            From = "Alice",
            Text = "Привіт, Бобе!",
            TimestampUtc = timestamp,
        };
        var second = new ChatEnvelope
        {
            Type = MessageTypes.Typing,
            From = "Alice",
            IsTyping = true,
        };

        await sender.SendAsync(first, cts.Token);
        await sender.SendAsync(second, cts.Token);

        ChatEnvelope? receivedFirst = await receiver.ReceiveAsync(cts.Token);
        ChatEnvelope? receivedSecond = await receiver.ReceiveAsync(cts.Token);

        Assert.NotNull(receivedFirst);
        Assert.Equal(MessageTypes.Chat, receivedFirst!.Type);
        Assert.Equal("1", receivedFirst.Id);
        Assert.Equal("Alice", receivedFirst.From);
        Assert.Equal("Привіт, Бобе!", receivedFirst.Text);
        Assert.Equal(timestamp, receivedFirst.TimestampUtc);

        Assert.NotNull(receivedSecond);
        Assert.Equal(MessageTypes.Typing, receivedSecond!.Type);
        Assert.Equal("Alice", receivedSecond.From);
        Assert.True(receivedSecond.IsTyping);
    }

    [Fact]
    public async Task Receive_HandlesCrLfAndSplitFrames()
    {
        using var cts = CreateTimeout();
        LoopbackPair pair = await LoopbackPair.ConnectAsync(cts.Token);
        await using var receiver = new ChatConnection(pair.B);
        NetworkStream senderStream = pair.StreamA;

        byte[] payload = Encoding.UTF8.GetBytes("{\"type\":\"chat\",\"from\":\"Bob\",\"text\":\"привіт\"}\r\n");
        const int split = 11;
        await senderStream.WriteAsync(payload.AsMemory(0, split), cts.Token);
        await senderStream.FlushAsync(cts.Token);
        await Task.Delay(25, cts.Token);
        await senderStream.WriteAsync(payload.AsMemory(split), cts.Token);
        await senderStream.FlushAsync(cts.Token);

        ChatEnvelope? envelope = await receiver.ReceiveAsync(cts.Token);

        Assert.NotNull(envelope);
        Assert.Equal(MessageTypes.Chat, envelope!.Type);
        Assert.Equal("Bob", envelope.From);
        Assert.Equal("привіт", envelope.Text);
        pair.A.Dispose();
    }

    [Fact]
    public async Task Receive_ReturnsNullOnCleanEof()
    {
        using var cts = CreateTimeout();
        LoopbackPair pair = await LoopbackPair.ConnectAsync(cts.Token);
        await using var receiver = new ChatConnection(pair.B);
        NetworkStream senderStream = pair.StreamA;
        await senderStream.WriteAsync(Encoding.UTF8.GetBytes("{\"type\":\"bye\",\"from\":\"Bob\"}\n"), cts.Token);
        await senderStream.FlushAsync(cts.Token);

        ChatEnvelope? envelope = await receiver.ReceiveAsync(cts.Token);
        Assert.NotNull(envelope);
        Assert.Equal(MessageTypes.Bye, envelope!.Type);

        pair.A.Dispose();
        Assert.Null(await receiver.ReceiveAsync(cts.Token));
    }

    [Fact]
    public async Task Receive_ThrowsOnTruncatedFrame()
    {
        using var cts = CreateTimeout();
        LoopbackPair pair = await LoopbackPair.ConnectAsync(cts.Token);
        await using var receiver = new ChatConnection(pair.B);
        NetworkStream senderStream = pair.StreamA;
        await senderStream.WriteAsync(Encoding.UTF8.GetBytes("{\"type\":\"chat\""), cts.Token);
        await senderStream.FlushAsync(cts.Token);

        pair.A.Dispose();

        await Assert.ThrowsAsync<ProtocolException>(() => receiver.ReceiveAsync(cts.Token));
    }

    [Fact]
    public async Task Receive_ThrowsOnOversizedFrame()
    {
        using var cts = CreateTimeout();
        LoopbackPair pair = await LoopbackPair.ConnectAsync(cts.Token);
        await using var receiver = new ChatConnection(pair.B);
        NetworkStream senderStream = pair.StreamA;

        byte[] oversized = new byte[ProtocolConstants.MaxFrameBytes + 1];
        Array.Fill(oversized, (byte)'a');
        await senderStream.WriteAsync(oversized, cts.Token);
        await senderStream.FlushAsync(cts.Token);

        await Assert.ThrowsAsync<ProtocolException>(() => receiver.ReceiveAsync(cts.Token));
        pair.A.Dispose();
    }

    [Fact]
    public async Task Receive_ThrowsOnInvalidUtf8()
    {
        using var cts = CreateTimeout();
        LoopbackPair pair = await LoopbackPair.ConnectAsync(cts.Token);
        await using var receiver = new ChatConnection(pair.B);
        NetworkStream senderStream = pair.StreamA;
        await senderStream.WriteAsync(new byte[] { 0xff, (byte)'\n' }, cts.Token);
        await senderStream.FlushAsync(cts.Token);

        await Assert.ThrowsAsync<ProtocolException>(() => receiver.ReceiveAsync(cts.Token));
        pair.A.Dispose();
    }
}
