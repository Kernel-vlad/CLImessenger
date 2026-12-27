using CliMessenger.Protocol;

namespace CliMessenger.Networking;

public interface IChatConnection : IAsyncDisposable
{
    Task SendAsync(ChatEnvelope envelope, CancellationToken cancellationToken);
    Task<ChatEnvelope?> ReceiveAsync(CancellationToken cancellationToken);
}
