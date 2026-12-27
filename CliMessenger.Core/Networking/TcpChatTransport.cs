using System.Net;
using System.Net.Sockets;

namespace CliMessenger.Networking;

public static class TcpChatTransport
{
    public static async Task<ChatConnection> ConnectAsync(IPAddress address, int port, CancellationToken cancellationToken)
    {
        var client = new TcpClient();
        try
        {
            await client.ConnectAsync(address, port, cancellationToken).ConfigureAwait(false);
            client.NoDelay = true;
            return new ChatConnection(client);
        }
        catch
        {
            client.Dispose();
            throw;
        }
    }

    public static async Task<ChatConnection> ConnectAsync(string host, int port, CancellationToken cancellationToken)
    {
        var client = new TcpClient();
        try
        {
            await client.ConnectAsync(host, port, cancellationToken).ConfigureAwait(false);
            client.NoDelay = true;
            return new ChatConnection(client);
        }
        catch
        {
            client.Dispose();
            throw;
        }
    }
}
