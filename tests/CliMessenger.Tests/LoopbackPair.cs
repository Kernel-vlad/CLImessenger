using System.Net;
using System.Net.Sockets;

namespace CliMessenger.Tests;

internal sealed class LoopbackPair
{
    private LoopbackPair(TcpClient a, TcpClient b)
    {
        A = a;
        B = b;
    }

    public TcpClient A { get; }
    public TcpClient B { get; }

    public NetworkStream StreamA => A.GetStream();
    public NetworkStream StreamB => B.GetStream();

    public static async Task<LoopbackPair> ConnectAsync(CancellationToken cancellationToken)
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        TcpClient? a = null;
        TcpClient? b = null;
        try
        {
            int port = ((IPEndPoint)listener.LocalEndpoint).Port;
            a = new TcpClient();
            ValueTask connectTask = a.ConnectAsync(IPAddress.Loopback, port, cancellationToken);
            b = await listener.AcceptTcpClientAsync(cancellationToken).ConfigureAwait(false);
            await connectTask.ConfigureAwait(false);
            a.NoDelay = true;
            b.NoDelay = true;
            return new LoopbackPair(a, b);
        }
        catch
        {
            a?.Dispose();
            b?.Dispose();
            throw;
        }
        finally
        {
            listener.Stop();
        }
    }
}
