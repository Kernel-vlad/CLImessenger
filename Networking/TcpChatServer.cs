using System.Net;
using System.Net.Sockets;

namespace CliMessenger.Networking;

public sealed class TcpChatServer : IDisposable
{
    private readonly TcpListener _listener;
    private bool _started;

    public TcpChatServer(IPAddress address, int port)
    {
        ArgumentNullException.ThrowIfNull(address);
        if (port < 1 || port > 65535)
        {
            throw new ArgumentOutOfRangeException(nameof(port));
        }

        Address = address;
        Port = port;
        _listener = new TcpListener(address, port);
    }

    public IPAddress Address { get; }
    public int Port { get; private set; }
    public bool IsListening => _started;

    public int Start()
    {
        if (_started)
        {
            throw new InvalidOperationException("Server is already started.");
        }

        _listener.Start();
        _started = true;
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        return Port;
    }

    public async Task<ChatConnection> AcceptAsync(CancellationToken cancellationToken)
    {
        if (!_started)
        {
            throw new InvalidOperationException("Server has not been started.");
        }

        TcpClient client;
        try
        {
            client = await _listener.AcceptTcpClientAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _listener.Stop();
            _started = false;
        }

        client.NoDelay = true;
        return new ChatConnection(client);
    }

    public void Dispose()
    {
        try
        {
            _listener.Stop();
        }
        catch (SocketException)
        {
        }

        _started = false;
    }
}
