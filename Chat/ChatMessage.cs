namespace CliMessenger.Chat;

public sealed record ChatMessage(
    DateTimeOffset TimestampUtc,
    ChatDirection Direction,
    string Peer,
    string From,
    string Text);
