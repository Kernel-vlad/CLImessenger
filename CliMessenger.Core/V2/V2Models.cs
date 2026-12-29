using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace CliMessenger.V2;

public sealed record RegisterRequest(
    string Username,
    string DisplayName,
    string Password,
    string? DeviceName = null);

public sealed record LoginRequest(
    string Username,
    string Password,
    string? DeviceName = null);

public sealed record UserDto(
    Guid Id,
    string Username,
    string DisplayName,
    bool IsOnline = false);

public sealed record AuthResponse(
    UserDto User,
    string AccessToken,
    DateTimeOffset ExpiresAtUtc);

public sealed record ErrorResponse(string Error);

public sealed record CreateDirectRequest(Guid TargetUserId);

public sealed record CreateGroupRequest(string Title, IReadOnlyList<Guid> MemberUserIds);

public sealed record AddMemberRequest(Guid UserId);

public sealed record MarkReadRequest(long MessageId);

public sealed record ConversationMemberDto(
    Guid UserId,
    string Username,
    string DisplayName,
    string Role,
    bool IsOnline,
    long LastReadMessageId);

public sealed record MessageDto(
    long Id,
    Guid ConversationId,
    Guid SenderUserId,
    string SenderUsername,
    string SenderDisplayName,
    string ClientMessageId,
    string Text,
    DateTimeOffset CreatedAtUtc);

public sealed record ConversationDto(
    Guid Id,
    string Type,
    string Title,
    int MemberCount,
    int UnreadCount,
    MessageDto? LastMessage,
    IReadOnlyList<ConversationMemberDto> Members,
    DateTimeOffset CreatedAtUtc);

public sealed record MessagePageResponse(
    IReadOnlyList<MessageDto> Messages,
    bool HasMore);

public sealed class WsEnvelope
{
    public string Type { get; set; } = string.Empty;
    public string? Token { get; set; }
    public Guid? UserId { get; set; }
    public Guid? ConversationId { get; set; }
    public string? ClientMessageId { get; set; }
    public long? MessageId { get; set; }
    public string? Text { get; set; }
    public bool? IsTyping { get; set; }
    public bool? IsOnline { get; set; }
    public string? Error { get; set; }
    public DateTimeOffset? TimestampUtc { get; set; }
    public MessageDto? Message { get; set; }
    public ConversationDto? Conversation { get; set; }
    public ConversationMemberDto? Member { get; set; }
}

public static class V2Json
{
    public static readonly JsonSerializerOptions Options = CreateOptions();
    public static readonly V2JsonContext Context = new(Options);

    private static JsonSerializerOptions CreateOptions()
    {
        return new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            WriteIndented = false,
            PropertyNameCaseInsensitive = true,
        };
    }

    public static byte[] SerializeWsBytes(WsEnvelope envelope)
    {
        return JsonSerializer.SerializeToUtf8Bytes(envelope, Context.WsEnvelope);
    }

    public static WsEnvelope? DeserializeWs(string json)
    {
        return JsonSerializer.Deserialize(json, Context.WsEnvelope);
    }
}

[JsonSerializable(typeof(RegisterRequest))]
[JsonSerializable(typeof(LoginRequest))]
[JsonSerializable(typeof(UserDto))]
[JsonSerializable(typeof(List<UserDto>))]
[JsonSerializable(typeof(AuthResponse))]
[JsonSerializable(typeof(ErrorResponse))]
[JsonSerializable(typeof(CreateDirectRequest))]
[JsonSerializable(typeof(CreateGroupRequest))]
[JsonSerializable(typeof(AddMemberRequest))]
[JsonSerializable(typeof(MarkReadRequest))]
[JsonSerializable(typeof(ConversationMemberDto))]
[JsonSerializable(typeof(List<ConversationMemberDto>))]
[JsonSerializable(typeof(MessageDto))]
[JsonSerializable(typeof(ConversationDto))]
[JsonSerializable(typeof(List<ConversationDto>))]
[JsonSerializable(typeof(MessagePageResponse))]
[JsonSerializable(typeof(WsEnvelope))]
public sealed partial class V2JsonContext : JsonSerializerContext
{
}
