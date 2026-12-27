namespace CliMessenger.Protocol;

public static class ProtocolConstants
{
    public const int Version = 1;
    public const int MaxFrameBytes = 16 * 1024;
    public const int MaxTextLength = 4000;
    public const int MaxNickLength = 32;
    public const int DefaultPort = 5050;
    public const int HandshakeTimeoutSeconds = 10;
    public const int HistoryLimit = 50;
    public const int TypingIdleSeconds = 3;
    public const int TypingExpireSeconds = 5;
    public const int RelayConnectTimeoutSeconds = 45;
    public const int RelayKeepAliveSeconds = 20;
    public const int MinRoomNameLength = 3;
    public const int MaxRoomNameLength = 64;
    public const int MinRoomPasswordLength = 4;
    public const int MaxRoomPasswordLength = 256;
    public const int RoomWaitTimeoutMinutes = 10;
    public const int RoomKeyIterations = 100_000;
    public const int RoomAuthTokenBytes = 32;
    public const string RelayWebSocketPath = "/ws/room";
}
