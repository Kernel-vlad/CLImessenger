using System.Net;
using CliMessenger.Configuration;
using CliMessenger.Protocol;

namespace CliMessenger.Tests;

public class CliOptionsTests
{
    [Fact]
    public void Parse_HostWithDefaults()
    {
        CliOptions options = CliOptions.Parse(["--host", "--nick", "Alice"]);

        Assert.True(options.IsHost);
        Assert.Equal("Alice", options.Nick);
        Assert.Equal(ProtocolConstants.DefaultPort, options.Port);
        Assert.Equal(IPAddress.Loopback, options.Address);
        Assert.Null(options.DataDirectory);
    }

    [Fact]
    public void Parse_ConnectWithCustomValuesAndTrimmedNick()
    {
        CliOptions options = CliOptions.Parse([
            "--connect",
            "--nick", "  Bob  ",
            "--port", "6000",
            "--address", "::1",
            "--data-dir", "/tmp/chat-data",
        ]);

        Assert.False(options.IsHost);
        Assert.Equal("Bob", options.Nick);
        Assert.Equal(6000, options.Port);
        Assert.Equal(IPAddress.IPv6Loopback, options.Address);
        Assert.Equal("/tmp/chat-data", options.DataDirectory);
    }

    [Fact]
    public void Parse_SupportsInlineValues()
    {
        CliOptions options = CliOptions.Parse(["--host", "--nick=Carol", "--port=6001", "--address=0.0.0.0"]);

        Assert.Equal("Carol", options.Nick);
        Assert.Equal(6001, options.Port);
        Assert.Equal(IPAddress.Any, options.Address);
    }

    [Fact]
    public void Parse_RelayMode()
    {
        CliOptions options = CliOptions.Parse([
            "--relay", "https://my-relay.example.com",
            "--room", "  My-Room  ",
            "--nick", "Alice",
        ]);

        Assert.True(options.IsRelay);
        Assert.Equal("wss://my-relay.example.com/ws/room", options.RelayUri!.ToString());
        Assert.Equal("my-room", options.RoomName);
        Assert.Equal("Alice", options.Nick);
    }

    [Fact]
    public void Parse_V2ServerMode()
    {
        CliOptions options = CliOptions.Parse(["--server", "climessenger.onrender.com"]);

        Assert.True(options.IsV2Server);
        Assert.Equal("https://climessenger.onrender.com/", options.ServerUri!.ToString());
    }

    public static TheoryData<string[]> InvalidArguments => new()
    {
        Array.Empty<string>(),
        new[] { "--nick", "Alice" },
        new[] { "--host", "--connect", "--nick", "Alice" },
        new[] { "--host" },
        new[] { "--host", "--nick", "Alice", "--port", "0" },
        new[] { "--host", "--nick", "Alice", "--port", "70000" },
        new[] { "--host", "--nick", "Alice", "--port", "abc" },
        new[] { "--host", "--nick", "Alice", "--address", "not-an-ip" },
        new[] { "--host", "--nick", "Alice", "--unknown" },
        new[] { "--host", "--host", "--nick", "Alice" },
        new[] { "--connect", "--connect", "--nick", "Alice" },
        new[] { "--host", "--nick", "Alice", "--nick", "Bob" },
        new[] { "--host", "--nick" },
        new[] { "--host", "--nick", "Alice", "--data-dir", "   " },
        new[] { "--host=1", "--nick", "Alice" },
        new[] { "--host", "--nick= " },
        new[] { "--host", "--nick", new string('a', 33) },
        new[] { "--relay", "wss://relay.example.com", "--nick", "Alice" },
        new[] { "--room", "friends", "--nick", "Alice", "--host" },
        new[] { "--relay", "wss://relay.example.com", "--room", "friends", "--nick", "Alice", "--host" },
        new[] { "--relay", "wss://relay.example.com", "--room", "friends", "--nick", "Alice", "--port", "5050" },
        new[] { "--relay", "ftp://relay.example.com", "--room", "friends", "--nick", "Alice" },
        new[] { "--relay", "wss://relay.example.com", "--room", "ab", "--nick", "Alice" },
    };

    [Theory]
    [MemberData(nameof(InvalidArguments))]
    public void Parse_RejectsInvalidArguments(string[] args)
    {
        Assert.Throws<CliArgumentException>(() => CliOptions.Parse(args));
    }
}
