namespace CliMessenger.Relay.Data;

public sealed class UserEntity
{
    public Guid Id { get; set; }
    public string Username { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string PasswordHash { get; set; } = string.Empty;
    public DateTimeOffset CreatedAtUtc { get; set; }
}

public sealed class UserSessionEntity
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public UserEntity User { get; set; } = null!;
    public byte[] TokenHash { get; set; } = Array.Empty<byte>();
    public string DeviceName { get; set; } = string.Empty;
    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset ExpiresAtUtc { get; set; }
    public DateTimeOffset? RevokedAtUtc { get; set; }
}

public sealed class ConversationEntity
{
    public Guid Id { get; set; }
    public string Type { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public Guid CreatedByUserId { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }

    public List<ConversationMemberEntity> Members { get; set; } = new();
    public List<MessageEntity> Messages { get; set; } = new();
}

public sealed class ConversationMemberEntity
{
    public Guid ConversationId { get; set; }
    public ConversationEntity Conversation { get; set; } = null!;
    public Guid UserId { get; set; }
    public UserEntity User { get; set; } = null!;
    public string Role { get; set; } = string.Empty;
    public DateTimeOffset JoinedAtUtc { get; set; }
    public long LastReadMessageId { get; set; }
}

public sealed class MessageEntity
{
    public long Id { get; set; }
    public Guid ConversationId { get; set; }
    public ConversationEntity Conversation { get; set; } = null!;
    public Guid SenderUserId { get; set; }
    public UserEntity Sender { get; set; } = null!;
    public string ClientMessageId { get; set; } = string.Empty;
    public string Text { get; set; } = string.Empty;
    public DateTimeOffset CreatedAtUtc { get; set; }
}
