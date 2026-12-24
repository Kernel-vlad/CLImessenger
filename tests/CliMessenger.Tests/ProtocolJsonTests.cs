using System.Text;
using CliMessenger.Protocol;

namespace CliMessenger.Tests;

public class ProtocolJsonTests
{
    [Fact]
    public void SerializeFrame_RoundTripsEnvelope()
    {
        var timestamp = new DateTimeOffset(2026, 12, 24, 20, 15, 30, TimeSpan.Zero);
        var original = new ChatEnvelope
        {
            Type = MessageTypes.Chat,
            ProtocolVersion = ProtocolConstants.Version,
            Id = "abc123",
            From = "Аліса",
            Text = "Привіт, Бобе!",
            TimestampUtc = timestamp,
        };

        byte[] frame = ProtocolJson.SerializeFrame(original);

        Assert.Equal((byte)'\n', frame[^1]);
        Assert.Equal(1, frame.Count(b => b == (byte)'\n'));

        string json = Encoding.UTF8.GetString(frame, 0, frame.Length - 1);
        Assert.Contains("\"type\":\"chat\"", json);
        Assert.Contains("Привіт, Бобе!", json);

        ChatEnvelope roundTripped = ProtocolJson.Deserialize(json);
        Assert.Equal(original.Type, roundTripped.Type);
        Assert.Equal(original.ProtocolVersion, roundTripped.ProtocolVersion);
        Assert.Equal(original.Id, roundTripped.Id);
        Assert.Equal(original.From, roundTripped.From);
        Assert.Equal(original.Text, roundTripped.Text);
        Assert.Equal(timestamp, roundTripped.TimestampUtc);
        Assert.Null(roundTripped.IsTyping);
    }

    [Fact]
    public void SerializeFrame_PreservesFalseBooleans()
    {
        var original = new ChatEnvelope
        {
            Type = MessageTypes.Typing,
            From = "Bob",
            IsTyping = false,
        };

        byte[] frame = ProtocolJson.SerializeFrame(original);
        string json = Encoding.UTF8.GetString(frame, 0, frame.Length - 1);

        Assert.Contains("\"isTyping\":false", json);
        ChatEnvelope roundTripped = ProtocolJson.Deserialize(json);
        Assert.False(roundTripped.IsTyping);
    }

    [Fact]
    public void SerializeFrame_RejectsOversizedFrame()
    {
        var envelope = new ChatEnvelope
        {
            Type = MessageTypes.Chat,
            From = "Alice",
            Text = new string('x', ProtocolConstants.MaxFrameBytes),
        };

        Assert.Throws<ProtocolException>(() => ProtocolJson.SerializeFrame(envelope));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("not json")]
    [InlineData("{}")]
    [InlineData("{\"type\":\"\"}")]
    [InlineData("{\"type\":\"chat\",")]
    [InlineData("null")]
    public void Deserialize_RejectsInvalidFrames(string json)
    {
        Assert.Throws<ProtocolException>(() => ProtocolJson.Deserialize(json));
    }
}
