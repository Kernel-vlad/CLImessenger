using CliMessenger.Chat;

namespace CliMessenger.Tests;

public class RoomCredentialsTests
{
    [Theory]
    [InlineData("  Friends-Chat  ", "friends-chat")]
    [InlineData("Кімната 1", "кімната 1")]
    [InlineData("abc", "abc")]
    public void TryNormalizeRoomName_AcceptsAndNormalizes(string input, string expected)
    {
        Assert.True(RoomCredentials.TryNormalizeRoomName(input, out string normalized, out string error), error);
        Assert.Equal(expected, normalized);
        Assert.Equal(string.Empty, error);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("ab")]
    [InlineData("a\nbcd")]
    public void TryNormalizeRoomName_RejectsInvalid(string? input)
    {
        Assert.False(RoomCredentials.TryNormalizeRoomName(input, out _, out string error));
        Assert.NotEmpty(error);
    }

    [Fact]
    public void DeriveAuthToken_IsDeterministicAndRoomScoped()
    {
        string tokenA1 = RoomCredentials.DeriveAuthToken("room-one", "secret123");
        string tokenA2 = RoomCredentials.DeriveAuthToken("room-one", "secret123");
        string tokenOtherRoom = RoomCredentials.DeriveAuthToken("room-two", "secret123");
        string tokenOtherPass = RoomCredentials.DeriveAuthToken("room-one", "secret124");

        Assert.Equal(tokenA1, tokenA2);
        Assert.NotEqual(tokenA1, tokenOtherRoom);
        Assert.NotEqual(tokenA1, tokenOtherPass);
        Assert.True(RoomCredentials.IsValidAuthToken(tokenA1));
    }

    [Theory]
    [InlineData("wss://relay.example.com", "wss://relay.example.com/ws/room")]
    [InlineData("https://relay.example.com", "wss://relay.example.com/ws/room")]
    [InlineData("http://127.0.0.1:8080", "ws://127.0.0.1:8080/ws/room")]
    [InlineData("ws://10.0.2.2:8080/custom/ws", "ws://10.0.2.2:8080/custom/ws")]
    public void TryNormalizeRelayUri_NormalizesSchemeAndPath(string input, string expected)
    {
        Assert.True(RoomCredentials.TryNormalizeRelayUri(input, out Uri? uri, out string error), error);
        Assert.Equal(expected, uri!.ToString());
    }

    [Theory]
    [InlineData("")]
    [InlineData("not-a-uri")]
    [InlineData("ftp://example.com")]
    public void TryNormalizeRelayUri_RejectsInvalid(string input)
    {
        Assert.False(RoomCredentials.TryNormalizeRelayUri(input, out _, out string error));
        Assert.NotEmpty(error);
    }
}
