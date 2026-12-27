using CliMessenger.Protocol;

namespace CliMessenger.Maui.Services;

public static class AppSettings
{
    private const string KeyNick = "climes.nick";
    private const string KeyUseRelay = "climes.useRelay";
    private const string KeyRelayUrl = "climes.relayUrl";
    private const string KeyRoomName = "climes.roomName";
    private const string KeyDirectHost = "climes.directHost";
    private const string KeyDirectPort = "climes.directPort";
    private const string KeyDirectIsHost = "climes.directIsHost";

    public static string Nick
    {
        get => Preferences.Default.Get(KeyNick, string.Empty);
        set => Preferences.Default.Set(KeyNick, value);
    }

    public static bool UseRelay
    {
        get => Preferences.Default.Get(KeyUseRelay, true);
        set => Preferences.Default.Set(KeyUseRelay, value);
    }

    public static string RelayUrl
    {
        get => Preferences.Default.Get(KeyRelayUrl, string.Empty);
        set => Preferences.Default.Set(KeyRelayUrl, value);
    }

    // Room name is persisted for convenience; room password is NEVER persisted.
    public static string RoomName
    {
        get => Preferences.Default.Get(KeyRoomName, string.Empty);
        set => Preferences.Default.Set(KeyRoomName, value);
    }

    public static string DirectHost
    {
        get => Preferences.Default.Get(KeyDirectHost, "127.0.0.1");
        set => Preferences.Default.Set(KeyDirectHost, value);
    }

    public static int DirectPort
    {
        get => Preferences.Default.Get(KeyDirectPort, ProtocolConstants.DefaultPort);
        set => Preferences.Default.Set(KeyDirectPort, value);
    }

    public static bool DirectIsHost
    {
        get => Preferences.Default.Get(KeyDirectIsHost, false);
        set => Preferences.Default.Set(KeyDirectIsHost, value);
    }
}
