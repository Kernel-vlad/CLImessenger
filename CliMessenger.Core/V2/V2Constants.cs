namespace CliMessenger.V2;

public static class V2Constants
{
    public const int MinUsernameLength = 3;
    public const int MaxUsernameLength = 32;
    public const int MinDisplayNameLength = 1;
    public const int MaxDisplayNameLength = 64;
    public const int MinPasswordLength = 6;
    public const int MaxPasswordLength = 256;
    public const int MaxGroupTitleLength = 80;
    public const int MaxMessageLength = 4000;
    public const int MaxClientMessageIdLength = 64;
    public const int MaxFrameBytes = 16 * 1024;
    public const int SessionLifetimeDays = 30;
    public const int DefaultPageSize = 50;
    public const int MaxPageSize = 100;
    public const int KeepAliveSeconds = 20;
    public const string WebSocketPath = "/ws";
}

public static class ConversationTypes
{
    public const string Direct = "direct";
    public const string Group = "group";
}

public static class MemberRoles
{
    public const string Owner = "owner";
    public const string Admin = "admin";
    public const string Member = "member";
}

public static class WsEventTypes
{
    public const string Auth = "auth";
    public const string AuthOk = "auth.ok";
    public const string AuthError = "auth.error";
    public const string MessageSend = "message.send";
    public const string MessageAck = "message.ack";
    public const string MessageNew = "message.new";
    public const string Typing = "typing";
    public const string Presence = "presence";
    public const string ReadUpdated = "read.updated";
    public const string ConversationCreated = "conversation.created";
    public const string ConversationUpdated = "conversation.updated";
    public const string MemberJoined = "member.joined";
    public const string MemberLeft = "member.left";
    public const string Error = "error";
}
