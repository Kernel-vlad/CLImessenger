using System.Net;
using System.Net.Sockets;
using System.Text;
using CliMessenger.Chat;
using CliMessenger.Configuration;
using CliMessenger.Networking;
using CliMessenger.Protocol;
using CliMessenger.Ui;

namespace CliMessenger;

public static class Program
{
    public static async Task<int> Main(string[] args)
    {
        if (args.Any(argument => argument is "--help" or "-h"))
        {
            Console.WriteLine(CliOptions.UsageText);
            return 0;
        }

        CliOptions options;
        try
        {
            options = CliOptions.Parse(args);
        }
        catch (CliArgumentException ex)
        {
            Console.Error.WriteLine($"Error: {ex.Message}");
            Console.Error.WriteLine();
            Console.Error.WriteLine(CliOptions.UsageText);
            return 2;
        }

        using var shutdownCts = new CancellationTokenSource();
        ConsoleCancelEventHandler cancelHandler = (_, eventArgs) =>
        {
            eventArgs.Cancel = true;
            shutdownCts.Cancel();
        };
        Console.CancelKeyPress += cancelHandler;

        IChatConnection? unownedConnection = null;
        try
        {
            if (options.IsV2Server)
            {
                return await V2ConsoleClient.RunAsync(options.ServerUri!, shutdownCts.Token).ConfigureAwait(false);
            }

            ConnectedPeer connected;

            if (options.IsRelay)
            {
                if (options.RelayUri!.Scheme == "ws" && !IsLoopbackHost(options.RelayUri.Host))
                {
                    Console.WriteLine("* Warning: unencrypted ws:// relay connection. Use wss:// over the Internet.");
                }

                string? password = ReadRoomPassword(options.RoomName!);
                if (password is null)
                {
                    Console.WriteLine("* Cancelled.");
                    return 0;
                }

                if (!RoomCredentials.IsValidPassword(password, out string passwordError))
                {
                    Console.Error.WriteLine($"Error: {passwordError}");
                    return 2;
                }

                connected = await ChatConnector.ConnectRelayAsync(
                    options.RelayUri,
                    options.RoomName!,
                    password,
                    options.Nick,
                    state =>
                    {
                        switch (state)
                        {
                            case RelayConnectionState.DerivingKey:
                                Console.WriteLine("* Preparing room credentials...");
                                break;
                            case RelayConnectionState.Connecting:
                                Console.WriteLine($"* Connecting to relay {options.RelayUri}...");
                                break;
                            case RelayConnectionState.WaitingForPeer:
                                Console.WriteLine($"* Waiting for peer in room '{options.RoomName}'...");
                                break;
                            case RelayConnectionState.Handshaking:
                                Console.WriteLine("* Peer joined. Performing handshake...");
                                break;
                        }
                    },
                    shutdownCts.Token).ConfigureAwait(false);
            }
            else if (options.IsHost)
            {
                connected = await ChatConnector.HostTcpAsync(
                    options.Address,
                    options.Port,
                    options.Nick,
                    boundPort => Console.WriteLine($"* Listening on {FormatEndpoint(options.Address, boundPort)} as {options.Nick}. Waiting for peer..."),
                    () => Console.WriteLine("* Peer connected. Performing handshake..."),
                    shutdownCts.Token).ConfigureAwait(false);
            }
            else
            {
                Console.WriteLine($"* Connecting to {FormatEndpoint(options.Address, options.Port)} as {options.Nick}...");
                try
                {
                    connected = await ChatConnector.ConnectTcpAsync(
                        options.Address,
                        options.Port,
                        options.Nick,
                        shutdownCts.Token).ConfigureAwait(false);
                }
                catch (TimeoutException)
                {
                    Console.Error.WriteLine($"Error: Connection to {FormatEndpoint(options.Address, options.Port)} timed out.");
                    return 1;
                }
            }

            unownedConnection = connected.Connection;
            var history = new HistoryStore(options.DataDirectory, options.Nick);
            await using var session = new ChatSession(connected.Connection, options.Nick, connected.PeerNick);
            unownedConnection = null;

            var ui = new ConsoleUi(session, history);
            try
            {
                await ui.RunAsync(shutdownCts.Token).ConfigureAwait(false);
            }
            finally
            {
                await session.CloseAsync(sendBye: !ui.PeerGone).ConfigureAwait(false);
            }

            return 0;
        }
        catch (OperationCanceledException) when (shutdownCts.IsCancellationRequested)
        {
            Console.WriteLine("* Cancelled.");
            return 0;
        }
        catch (HandshakeException ex)
        {
            Console.Error.WriteLine($"Error: Handshake failed: {ex.Message}");
            return 1;
        }
        catch (ProtocolException ex)
        {
            Console.Error.WriteLine($"Error: Protocol error: {ex.Message}");
            return 1;
        }
        catch (SocketException ex)
        {
            Console.Error.WriteLine($"Error: Network error: {ex.Message}");
            return 1;
        }
        catch (IOException ex)
        {
            Console.Error.WriteLine($"Error: I/O error: {ex.Message}");
            return 1;
        }
        finally
        {
            Console.CancelKeyPress -= cancelHandler;
            if (unownedConnection is not null)
            {
                await unownedConnection.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    private static string? ReadRoomPassword(string roomName)
    {
        string? envPassword = Environment.GetEnvironmentVariable("CLIMES_ROOM_PASSWORD");
        if (!string.IsNullOrEmpty(envPassword))
        {
            return envPassword;
        }

        Console.Write($"Room password for '{roomName}': ");
        if (Console.IsInputRedirected)
        {
            return Console.In.ReadLine();
        }

        var buffer = new StringBuilder();
        while (true)
        {
            ConsoleKeyInfo key = Console.ReadKey(intercept: true);
            if (key.Key == ConsoleKey.Enter)
            {
                Console.WriteLine();
                return buffer.ToString();
            }

            if (key.Key == ConsoleKey.Backspace)
            {
                if (buffer.Length > 0)
                {
                    buffer.Length--;
                }

                continue;
            }

            if ((key.Key == ConsoleKey.C && (key.Modifiers & ConsoleModifiers.Control) != 0) || key.KeyChar == '\u0003')
            {
                Console.WriteLine();
                return null;
            }

            if (key.KeyChar != '\0' && !char.IsControl(key.KeyChar))
            {
                buffer.Append(key.KeyChar);
            }
        }
    }

    private static bool IsLoopbackHost(string host)
    {
        return string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase)
            || (IPAddress.TryParse(host, out IPAddress? ip) && IPAddress.IsLoopback(ip));
    }

    private static string FormatEndpoint(IPAddress address, int port)
    {
        return new IPEndPoint(address, port).ToString();
    }
}
