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
}
