namespace CliMessenger.Protocol;

public static class RelayMessageTypes
{
    public const string JoinRoom = "join-room";
    public const string RoomWaiting = "room-waiting";
    public const string PeerJoined = "peer-joined";
    public const string RoomReady = "room-ready";
    public const string RelayError = "relay-error";
}

public static class RelayRoles
{
    public const string Host = "host";
    public const string Client = "client";
}

public sealed class RelayEnvelope
{
    public string Type { get; set; } = string.Empty;
    public string? Room { get; set; }
    public string? AuthToken { get; set; }
    public string? Role { get; set; }
    public string? Error { get; set; }
}
