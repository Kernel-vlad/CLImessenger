using System.Collections.ObjectModel;
using System.Net.Sockets;
using CliMessenger.Chat;
using CliMessenger.Maui.Models;
using CliMessenger.Maui.Services;
using CliMessenger.Protocol;

namespace CliMessenger.Maui.ViewModels;

public sealed class ChatViewModel : ObservableBase
{
    private const int TickIntervalMs = 250;

    private readonly ChatSession _session;
    private readonly HistoryStore _history;
    private readonly Func<Task> _navigateBackAsync;
    private readonly CancellationTokenSource _lifetimeCts = new();

    private string _draftText = string.Empty;
    private string _peerStatus = "online";
    private string _typingText = string.Empty;
    private string _disconnectReason = string.Empty;
    private bool _peerGone;
    private bool _started;
    private bool _left;
    private bool _peerTyping;
    private DateTimeOffset _peerTypingUntil;
    private bool _localTypingSent;
    private DateTimeOffset _lastLocalEditUtc;

    public ChatViewModel(ChatLaunchArgs args, Func<Task> navigateBackAsync)
    {
        ArgumentNullException.ThrowIfNull(args);
        _session = args.Session;
        _history = args.History;
        _navigateBackAsync = navigateBackAsync ?? throw new ArgumentNullException(nameof(navigateBackAsync));
        Subtitle = args.Subtitle;

        PeerNick = DisplaySanitizer.SingleLine(_session.PeerNick);
        LocalNick = DisplaySanitizer.SingleLine(_session.LocalNick);

        Messages = new ObservableCollection<ChatMessageItem>();
        SendCommand = new Command(async () => await SendAsync(), CanSend);
        LeaveCommand = new Command(async () => await LeaveAndGoBackAsync());

        _session.ChatReceived += OnChatReceived;
        _session.PeerTypingChanged += OnPeerTypingChanged;
        _session.PeerStatusChanged += OnPeerStatusChanged;
        _session.WarningOccurred += OnWarningOccurred;
        _session.Disconnected += OnDisconnected;
    }

    public string PeerNick { get; }
    public string LocalNick { get; }
    public string Subtitle { get; }

    public ObservableCollection<ChatMessageItem> Messages { get; }

    public event Action? MessageAdded;

    public string DraftText
    {
        get => _draftText;
        set
        {
            if (SetProperty(ref _draftText, value))
            {
                OnLocalDraftChanged(value);
                SendCommand.ChangeCanExecute();
            }
        }
    }

    public string PeerStatus
    {
        get => _peerStatus;
        private set => SetProperty(ref _peerStatus, value);
    }

    public string TypingText
    {
        get => _typingText;
        private set
        {
            if (SetProperty(ref _typingText, value))
            {
                OnPropertyChanged(nameof(HasTyping));
            }
        }
    }

    public bool HasTyping => !string.IsNullOrEmpty(TypingText);

    public string DisconnectReason
    {
        get => _disconnectReason;
        private set
        {
            if (SetProperty(ref _disconnectReason, value))
            {
                OnPropertyChanged(nameof(IsDisconnected));
                OnPropertyChanged(nameof(IsConnected));
                SendCommand.ChangeCanExecute();
            }
        }
    }

    public bool IsDisconnected => _peerGone;
    public bool IsConnected => !_peerGone;

    public Command SendCommand { get; }
    public Command LeaveCommand { get; }

    public async Task StartAsync()
    {
        if (_started)
        {
            return;
        }

        _started = true;
        AddSystemMessage($"Підключено до {PeerNick} як {LocalNick}.");

        HistoryLoadResult historyResult;
        try
        {
            historyResult = await Task.Run(() => _history.LoadForPeer(_session.PeerNick));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AddSystemMessage($"Не вдалося завантажити історію: {ex.Message}");
            historyResult = HistoryLoadResult.Empty;
        }

        if (historyResult.SkippedLines > 0)
        {
            AddSystemMessage($"Пропущено пошкоджених рядків історії: {historyResult.SkippedLines}.");
        }

        foreach (ChatMessage message in historyResult.Messages)
        {
            AddChatBubble(message);
        }

        _session.Start(_lifetimeCts.Token);
        _ = Task.Run(() => TickLoopAsync(_lifetimeCts.Token));
    }

    public async Task LeaveAsync()
    {
        if (_left)
        {
            return;
        }

        _left = true;
        _lifetimeCts.Cancel();
        await _session.CloseAsync(sendBye: !_peerGone);
        _lifetimeCts.Dispose();
    }

    private async Task LeaveAndGoBackAsync()
    {
        await LeaveAsync();
        await _navigateBackAsync();
    }

    private bool CanSend()
    {
        return !_peerGone && !string.IsNullOrWhiteSpace(DraftText);
    }

    private async Task SendAsync()
    {
        if (_peerGone)
        {
            return;
        }

        string text = DraftText.Trim();
        if (text.Length == 0)
        {
            return;
        }

        if (text.Length > ProtocolConstants.MaxTextLength)
        {
            AddSystemMessage($"Повідомлення задовге (максимум {ProtocolConstants.MaxTextLength} символів).");
            return;
        }

        DraftText = string.Empty;
        if (_localTypingSent)
        {
            _localTypingSent = false;
            _ = SendTypingBestEffortAsync(false);
        }

        try
        {
            ChatMessage message = await _session.SendChatAsync(text, _lifetimeCts.Token);
            AddChatBubble(message);
            _ = SaveHistoryBestEffortAsync(message);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex) when (ex is IOException or SocketException or ObjectDisposedException or InvalidOperationException)
        {
            AddSystemMessage($"Не вдалося надіслати: {ex.Message}");
        }
    }

    private void OnLocalDraftChanged(string text)
    {
        if (_peerGone || _left)
        {
            return;
        }

        _lastLocalEditUtc = DateTimeOffset.UtcNow;
        bool hasText = !string.IsNullOrEmpty(text);

        if (hasText && !_localTypingSent)
        {
            _localTypingSent = true;
            _ = SendTypingBestEffortAsync(true);
        }
        else if (!hasText && _localTypingSent)
        {
            _localTypingSent = false;
            _ = SendTypingBestEffortAsync(false);
        }
    }

    private async Task SendTypingBestEffortAsync(bool isTyping)
    {
        if (_peerGone || _left)
        {
            return;
        }

        try
        {
            await _session.SendTypingAsync(isTyping, CancellationToken.None).ConfigureAwait(false);
        }
        catch
        {
        }
    }

    private async Task SaveHistoryBestEffortAsync(ChatMessage message)
    {
        try
        {
            await Task.Run(() => _history.Append(message)).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MainThread.BeginInvokeOnMainThread(() =>
                AddSystemMessage($"Не вдалося зберегти історію: {ex.Message}"));
        }
    }

    private async Task TickLoopAsync(CancellationToken cancellationToken)
    {
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                await Task.Delay(TickIntervalMs, cancellationToken).ConfigureAwait(false);
                DateTimeOffset now = DateTimeOffset.UtcNow;

                bool expirePeerTyping = _peerTyping && now >= _peerTypingUntil;
                bool idleLocalTyping = _localTypingSent
                    && !string.IsNullOrEmpty(_draftText)
                    && now - _lastLocalEditUtc >= TimeSpan.FromSeconds(ProtocolConstants.TypingIdleSeconds);

                if (expirePeerTyping)
                {
                    _peerTyping = false;
                    MainThread.BeginInvokeOnMainThread(() => TypingText = string.Empty);
                }

                if (idleLocalTyping)
                {
                    _localTypingSent = false;
                    _ = SendTypingBestEffortAsync(false);
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private void OnChatReceived(ChatMessage message)
    {
        _ = SaveHistoryBestEffortAsync(message);
        MainThread.BeginInvokeOnMainThread(() =>
        {
            _peerTyping = false;
            TypingText = string.Empty;
            AddChatBubble(message);
        });
    }

    private void OnPeerTypingChanged(bool isTyping)
    {
        MainThread.BeginInvokeOnMainThread(() =>
        {
            if (_peerGone || _left)
            {
                return;
            }

            _peerTyping = isTyping;
            if (isTyping)
            {
                _peerTypingUntil = DateTimeOffset.UtcNow.AddSeconds(ProtocolConstants.TypingExpireSeconds);
                TypingText = $"{PeerNick} набирає...";
            }
            else
            {
                TypingText = string.Empty;
            }
        });
    }

    private void OnPeerStatusChanged(string status)
    {
        string clean = DisplaySanitizer.SingleLine(status);
        MainThread.BeginInvokeOnMainThread(() =>
        {
            if (_peerGone || _left)
            {
                return;
            }

            PeerStatus = clean;
            AddSystemMessage($"{PeerNick} зараз {clean}.");
        });
    }

    private void OnWarningOccurred(string message)
    {
        MainThread.BeginInvokeOnMainThread(() =>
        {
            if (!_left)
            {
                AddSystemMessage($"Увага: {DisplaySanitizer.SingleLine(message)}");
            }
        });
    }

    private void OnDisconnected(string reason)
    {
        MainThread.BeginInvokeOnMainThread(() =>
        {
            if (_peerGone || _left)
            {
                return;
            }

            _peerGone = true;
            _peerTyping = false;
            TypingText = string.Empty;
            PeerStatus = "offline";
            DisconnectReason = DisplaySanitizer.SingleLine(reason);
            AddSystemMessage(DisconnectReason);
        });
    }

    private void AddChatBubble(ChatMessage message)
    {
        bool outgoing = message.Direction == ChatDirection.Sent;
        string time = message.TimestampUtc.ToLocalTime().ToString("HH:mm");
        string meta = outgoing ? $"Ви · {time}" : $"{DisplaySanitizer.SingleLine(message.From)} · {time}";
        Messages.Add(new ChatMessageItem(
            outgoing ? ChatItemKind.Outgoing : ChatItemKind.Incoming,
            message.Text,
            meta));
        MessageAdded?.Invoke();
    }

    private void AddSystemMessage(string text)
    {
        Messages.Add(new ChatMessageItem(ChatItemKind.System, text, string.Empty));
        MessageAdded?.Invoke();
    }
}
