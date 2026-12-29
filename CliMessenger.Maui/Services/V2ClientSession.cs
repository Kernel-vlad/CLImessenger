using CliMessenger.V2;

namespace CliMessenger.Maui.Services;

public sealed class V2ClientSession : IAsyncDisposable
{
    private readonly object _stateGate = new();
    private CancellationTokenSource? _reconnectCts;
    private MessengerSocketClient? _socket;
    private bool _intentionalDisconnect;

    public V2ClientSession(Uri serverUri, UserDto currentUser, string accessToken)
    {
        ServerUri = MessengerApiClient.NormalizeHttpBaseUri(serverUri);
        CurrentUser = currentUser;
        AccessToken = accessToken;
        Api = new MessengerApiClient(ServerUri);
        Api.SetAccessToken(accessToken);
    }

    public Uri ServerUri { get; }
    public UserDto CurrentUser { get; }
    public string AccessToken { get; }
    public MessengerApiClient Api { get; }
    public Guid? OpenConversationId { get; set; }
    public bool IsConnected => _socket?.IsConnected == true;

    public event Action<string>? ConnectionStateChanged;
    public event Action<MessageDto>? MessageReceived;
    public event Action<WsEnvelope>? MessageAcked;
    public event Action<Guid, Guid, bool>? TypingChanged;
    public event Action<Guid, bool>? PresenceChanged;
    public event Action<Guid, Guid, long>? ReadUpdated;
    public event Action<WsEnvelope>? ConversationEvent;

    public async Task StartSocketAsync()
    {
        CancellationToken token;
        lock (_stateGate)
        {
            _intentionalDisconnect = false;
            _reconnectCts?.Cancel();
            _reconnectCts?.Dispose();
            _reconnectCts = new CancellationTokenSource();
            token = _reconnectCts.Token;
        }

        await ConnectSocketOnceAsync(token);
    }

    public async Task SendMessageAsync(Guid conversationId, string clientMessageId, string text, CancellationToken ct = default)
    {
        MessengerSocketClient? socket = _socket;
        if (socket is null || !socket.IsConnected)
        {
            throw new InvalidOperationException("Немає підключення до сервера. Зачекайте перепідключення.");
        }

        await socket.SendMessageAsync(conversationId, clientMessageId, text, ct).ConfigureAwait(false);
    }

    public async Task SendTypingAsync(Guid conversationId, bool isTyping)
    {
        MessengerSocketClient? socket = _socket;
        if (socket is null || !socket.IsConnected)
        {
            return;
        }

        try
        {
            await socket.SendTypingAsync(conversationId, isTyping, CancellationToken.None).ConfigureAwait(false);
        }
        catch
        {
        }
    }

    public async Task LogoutAsync()
    {
        _intentionalDisconnect = true;
        try
        {
            await Api.LogoutAsync();
        }
        catch
        {
        }
        finally
        {
            AppSettings.ClearAccessToken();
            await DisposeAsync();
        }
    }

    private MessengerSocketClient CreateSocket(CancellationToken ct)
    {
        var socket = new MessengerSocketClient(ServerUri, AccessToken);
        socket.Connected += () => ConnectionStateChanged?.Invoke("Онлайн");
        socket.MessageReceived += msg => MessageReceived?.Invoke(msg);
        socket.MessageAcked += ack => MessageAcked?.Invoke(ack);
        socket.TypingChanged += (cid, uid, typing) => TypingChanged?.Invoke(cid, uid, typing);
        socket.PresenceChanged += (uid, online) => PresenceChanged?.Invoke(uid, online);
        socket.ReadUpdated += (cid, uid, mid) => ReadUpdated?.Invoke(cid, uid, mid);
        socket.ConversationEvent += env => ConversationEvent?.Invoke(env);
        socket.Disconnected += _reason =>
        {
            if (!_intentionalDisconnect && !ct.IsCancellationRequested)
            {
                ConnectionStateChanged?.Invoke("Перепідключення...");
                _ = Task.Run(() => ReconnectLoopAsync(ct));
            }
        };
        return socket;
    }

    private async Task ConnectSocketOnceAsync(CancellationToken ct)
    {
        ConnectionStateChanged?.Invoke("Підключення...");
        MessengerSocketClient socket = CreateSocket(ct);

        try
        {
            await socket.ConnectAsync(ct).ConfigureAwait(false);
            MessengerSocketClient? previous = Interlocked.Exchange(ref _socket, socket);
            if (previous is not null)
            {
                await previous.DisposeAsync().ConfigureAwait(false);
            }
        }
        catch
        {
            await socket.DisposeAsync().ConfigureAwait(false);
            if (!_intentionalDisconnect && !ct.IsCancellationRequested)
            {
                ConnectionStateChanged?.Invoke("Офлайн");
                _ = Task.Run(() => ReconnectLoopAsync(ct));
            }
        }
    }

    private async Task ReconnectLoopAsync(CancellationToken ct)
    {
        int[] delaysSeconds = [1, 2, 5, 10];
        int attempt = 0;

        while (!_intentionalDisconnect && !ct.IsCancellationRequested)
        {
            int delay = delaysSeconds[Math.Min(attempt, delaysSeconds.Length - 1)];
            attempt++;
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(delay), ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            if (_intentionalDisconnect || ct.IsCancellationRequested || IsConnected)
            {
                return;
            }

            ConnectionStateChanged?.Invoke($"Перепідключення (спроба {attempt})...");
            MessengerSocketClient socket = CreateSocket(ct);
            try
            {
                await socket.ConnectAsync(ct).ConfigureAwait(false);
                MessengerSocketClient? previous = Interlocked.Exchange(ref _socket, socket);
                if (previous is not null)
                {
                    await previous.DisposeAsync().ConfigureAwait(false);
                }

                return;
            }
            catch
            {
                await socket.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        _intentionalDisconnect = true;
        CancellationTokenSource? cts;
        MessengerSocketClient? socket;
        lock (_stateGate)
        {
            cts = _reconnectCts;
            _reconnectCts = null;
            socket = _socket;
            _socket = null;
        }

        cts?.Cancel();
        if (socket is not null)
        {
            await socket.DisposeAsync().ConfigureAwait(false);
        }

        cts?.Dispose();
        Api.Dispose();
    }
}
