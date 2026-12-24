using CliMessenger.Protocol;

namespace CliMessenger.Tests;

public class NickValidatorTests
{
    [Theory]
    [InlineData("Alice")]
    [InlineData("Боб")]
    [InlineData("a b")]
    [InlineData("user-1_2")]
    [InlineData("x")]
    public void IsValid_AcceptsValidNicknames(string nick)
    {
        Assert.True(NickValidator.IsValid(nick, out string error), error);
        Assert.Equal(string.Empty, error);
    }

    [Fact]
    public void IsValid_AcceptsMaximumLength()
    {
        string nick = new('a', ProtocolConstants.MaxNickLength);
        Assert.True(NickValidator.IsValid(nick, out string error));
        Assert.Equal(string.Empty, error);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(" Alice")]
    [InlineData("Alice ")]
    [InlineData("Ali\nce")]
    [InlineData("Ali\tce")]
    public void IsValid_RejectsInvalidNicknames(string? nick)
    {
        Assert.False(NickValidator.IsValid(nick, out string error));
        Assert.NotEmpty(error);
    }

    [Fact]
    public void IsValid_RejectsTooLongNickname()
    {
        string nick = new('a', ProtocolConstants.MaxNickLength + 1);
        Assert.False(NickValidator.IsValid(nick, out string error));
        Assert.Contains("at most", error);
    }
}
