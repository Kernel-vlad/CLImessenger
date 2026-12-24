using System.Net;
using System.Net.Sockets;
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

        ChatConnection? unownedConnection = null;
        try
        {
            ChatConnection connection;
            string peerNick;

            if (options.IsHost)
            {
                using var server = new TcpChatServer(options.Address, options.Port);
                int boundPort = server.Start();
                Console.WriteLine($"* Listening on {FormatEndpoint(options.Address, boundPort)} as {options.Nick}. Waiting for peer...");
                connection = await server.AcceptAsync(shutdownCts.Token).ConfigureAwait(false);
                unownedConnection = connection;
                Console.WriteLine("* Peer connected. Performing handshake...");
                peerNick = await ChatHandshake.RunHostAsync(connection, options.Nick, shutdownCts.Token).ConfigureAwait(false);
            }
            else
            {
                Console.WriteLine($"* Connecting to {FormatEndpoint(options.Address, options.Port)} as {options.Nick}...");
                using var connectCts = CancellationTokenSource.CreateLinkedTokenSource(shutdownCts.Token);
                connectCts.CancelAfter(TimeSpan.FromSeconds(ProtocolConstants.HandshakeTimeoutSeconds));
                try
                {
                    connection = await TcpChatTransport.ConnectAsync(options.Address, options.Port, connectCts.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (!shutdownCts.IsCancellationRequested)
                {
                    Console.Error.WriteLine($"Error: Connection to {FormatEndpoint(options.Address, options.Port)} timed out.");
                    return 1;
                }

                unownedConnection = connection;
                peerNick = await ChatHandshake.RunClientAsync(connection, options.Nick, shutdownCts.Token).ConfigureAwait(false);
            }

            var history = new HistoryStore(options.DataDirectory, options.Nick);
            await using var session = new ChatSession(connection, options.Nick, peerNick);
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

    private static string FormatEndpoint(IPAddress address, int port)
    {
        return new IPEndPoint(address, port).ToString();
    }
}
