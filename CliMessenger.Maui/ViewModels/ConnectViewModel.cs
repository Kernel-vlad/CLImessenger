using System.Net;
using System.Net.Sockets;
using CliMessenger.Chat;
using CliMessenger.Maui.Services;
using CliMessenger.Protocol;

namespace CliMessenger.Maui.ViewModels;

public sealed record ChatLaunchArgs(
    ChatSession Session,
    HistoryStore History,
    string Subtitle);

public sealed class ConnectViewModel : ObservableBase
{
    private readonly Func<ChatLaunchArgs, Task> _openChatAsync;

    private string _nick;
    private bool _useRelay;
    private string _relayUrl;
    private string _roomName;
    private string _roomPassword = string.Empty;
    private bool _directIsHost;
    private string _directHost;
    private string _directPortText;
    private bool _isBusy;
    private string _statusMessage = string.Empty;
    private string _errorMessage = string.Empty;
    private string _lanHint = string.Empty;
    private CancellationTokenSource? _connectCts;

    public ConnectViewModel(Func<ChatLaunchArgs, Task> openChatAsync)
    {
        _openChatAsync = openChatAsync ?? throw new ArgumentNullException(nameof(openChatAsync));
        _nick = AppSettings.Nick;
        _useRelay = AppSettings.UseRelay;
        _relayUrl = AppSettings.RelayUrl;
        _roomName = AppSettings.RoomName;
        _directIsHost = AppSettings.DirectIsHost;
        _directHost = AppSettings.DirectHost;
        _directPortText = AppSettings.DirectPort.ToString();
        RefreshLanHint();

        SelectRelayCommand = new Command(() => UseRelay = true, () => !IsBusy);
        SelectDirectCommand = new Command(() => UseRelay = false, () => !IsBusy);
        SelectDirectHostCommand = new Command(() => DirectIsHost = true, () => !IsBusy);
        SelectDirectClientCommand = new Command(() => DirectIsHost = false, () => !IsBusy);
        ConnectCommand = new Command(async () => await ConnectAsync(), () => !IsBusy);
        CancelCommand = new Command(Cancel, () => IsBusy);
    }

    public string Nick
    {
        get => _nick;
        set => SetProperty(ref _nick, value);
    }

    public bool UseRelay
    {
        get => _useRelay;
        set
        {
            if (SetProperty(ref _useRelay, value))
            {
                OnPropertyChanged(nameof(UseDirect));
                OnPropertyChanged(nameof(PrimaryButtonText));
                ErrorMessage = string.Empty;
                RefreshLanHint();
            }
        }
    }

    public bool UseDirect => !UseRelay;

    public string RelayUrl
    {
        get => _relayUrl;
        set => SetProperty(ref _relayUrl, value);
    }

    public string RoomName
    {
        get => _roomName;
        set => SetProperty(ref _roomName, value);
    }

    // Never persisted to Preferences or disk.
    public string RoomPassword
    {
        get => _roomPassword;
        set => SetProperty(ref _roomPassword, value);
    }

    public bool DirectIsHost
    {
        get => _directIsHost;
        set
        {
            if (SetProperty(ref _directIsHost, value))
            {
                OnPropertyChanged(nameof(DirectIsClient));
                OnPropertyChanged(nameof(PrimaryButtonText));
                if (value && string.Equals(_directHost, "127.0.0.1", StringComparison.Ordinal))
                {
                    DirectHost = "0.0.0.0";
                }
                else if (!value && string.Equals(_directHost, "0.0.0.0", StringComparison.Ordinal))
                {
                    DirectHost = "127.0.0.1";
                }

                RefreshLanHint();
            }
        }
    }

    public bool DirectIsClient => !DirectIsHost;

    public string DirectHost
    {
        get => _directHost;
        set => SetProperty(ref _directHost, value);
    }

    public string DirectPortText
    {
        get => _directPortText;
        set => SetProperty(ref _directPortText, value);
    }

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (SetProperty(ref _isBusy, value))
            {
                OnPropertyChanged(nameof(IsNotBusy));
                ((Command)SelectRelayCommand).ChangeCanExecute();
                ((Command)SelectDirectCommand).ChangeCanExecute();
                ((Command)SelectDirectHostCommand).ChangeCanExecute();
                ((Command)SelectDirectClientCommand).ChangeCanExecute();
                ((Command)ConnectCommand).ChangeCanExecute();
                ((Command)CancelCommand).ChangeCanExecute();
            }
        }
    }

    public bool IsNotBusy => !IsBusy;

    public string StatusMessage
    {
        get => _statusMessage;
        private set
        {
            if (SetProperty(ref _statusMessage, value))
            {
                OnPropertyChanged(nameof(HasStatus));
            }
        }
    }

    public bool HasStatus => !string.IsNullOrWhiteSpace(StatusMessage);

    public string ErrorMessage
    {
        get => _errorMessage;
        private set
        {
            if (SetProperty(ref _errorMessage, value))
            {
                OnPropertyChanged(nameof(HasError));
            }
        }
    }

    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);

    public string LanHint
    {
        get => _lanHint;
        private set
        {
            if (SetProperty(ref _lanHint, value))
            {
                OnPropertyChanged(nameof(HasLanHint));
            }
        }
    }

    public bool HasLanHint => UseDirect && DirectIsHost && !string.IsNullOrEmpty(LanHint);

    public string PrimaryButtonText => UseRelay
        ? "Увійти в кімнату"
        : DirectIsHost ? "Очікувати співрозмовника" : "Підключитися";

    public Command SelectRelayCommand { get; }
    public Command SelectDirectCommand { get; }
    public Command SelectDirectHostCommand { get; }
    public Command SelectDirectClientCommand { get; }
    public Command ConnectCommand { get; }
    public Command CancelCommand { get; }

    public void ClearPassword()
    {
        RoomPassword = string.Empty;
    }

    public void Cancel()
    {
        try
        {
            _connectCts?.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }
    }

    private void RefreshLanHint()
    {
        IReadOnlyList<string> ips = LocalIpProvider.GetLanIPv4Addresses();
        LanHint = ips.Count > 0
            ? $"Локальні IP цього пристрою: {string.Join(", ", ips)}"
            : "Локальну IP-адресу не знайдено.";
        OnPropertyChanged(nameof(HasLanHint));
    }

    private async Task ConnectAsync()
    {
        if (IsBusy)
        {
            return;
        }

        ErrorMessage = string.Empty;
        StatusMessage = string.Empty;

        string trimmedNick = Nick.Trim();
        if (!NickValidator.IsValid(trimmedNick, out string nickError))
        {
            ErrorMessage = nickError;
            return;
        }

        AppSettings.Nick = trimmedNick;
        AppSettings.UseRelay = UseRelay;

        using var cts = new CancellationTokenSource();
        _connectCts = cts;
        IsBusy = true;

        try
        {
            ConnectedPeer connected;
            string subtitle;

            if (UseRelay)
            {
                if (!RoomCredentials.TryNormalizeRelayUri(RelayUrl, out Uri? relayUri, out string relayError))
                {
                    ErrorMessage = relayError;
                    return;
                }

                if (!RoomCredentials.TryNormalizeRoomName(RoomName, out string normalizedRoom, out string roomError))
                {
                    ErrorMessage = roomError;
                    return;
                }

                string password = RoomPassword;
                if (!RoomCredentials.IsValidPassword(password, out string passwordError))
                {
                    ErrorMessage = passwordError;
                    return;
                }

                AppSettings.RelayUrl = RelayUrl.Trim();
                AppSettings.RoomName = normalizedRoom;
                RoomName = normalizedRoom;

                string warningPrefix = relayUri!.Scheme == "ws" && !IsLoopbackHost(relayUri.Host)
                    ? "Увага: ws:// без шифрування. "
                    : string.Empty;

                connected = await ChatConnector.ConnectRelayAsync(
                    relayUri,
                    normalizedRoom,
                    password,
                    trimmedNick,
                    state => MainThread.BeginInvokeOnMainThread(() =>
                    {
                        StatusMessage = state switch
                        {
                            RelayConnectionState.DerivingKey => $"{warningPrefix}Підготовка ключа кімнати...",
                            RelayConnectionState.Connecting => $"{warningPrefix}Підключення до сервера...",
                            RelayConnectionState.WaitingForPeer => $"{warningPrefix}Очікування співрозмовника у «{normalizedRoom}»...",
                            RelayConnectionState.Handshaking => "Співрозмовник зайшов! Рукостискання...",
                            _ => string.Empty,
                        };
                    }),
                    cts.Token);

                subtitle = $"Кімната: {normalizedRoom}";
            }
            else
            {
                if (!int.TryParse(DirectPortText.Trim(), out int port) || port is < 1 or > 65535)
                {
                    ErrorMessage = "Порт має бути цілим числом від 1 до 65535.";
                    return;
                }

                string hostText = DirectHost.Trim();
                if (string.IsNullOrEmpty(hostText))
                {
                    hostText = DirectIsHost ? "0.0.0.0" : "127.0.0.1";
                }

                AppSettings.DirectIsHost = DirectIsHost;
                AppSettings.DirectHost = hostText;
                AppSettings.DirectPort = port;

                if (DirectIsHost)
                {
                    if (!IPAddress.TryParse(hostText, out IPAddress? bindAddress))
                    {
                        ErrorMessage = "Для режиму Host вкажіть IP-адресу (наприклад, 0.0.0.0 або 127.0.0.1).";
                        return;
                    }

                    connected = await ChatConnector.HostTcpAsync(
                        bindAddress,
                        port,
                        trimmedNick,
                        boundPort => MainThread.BeginInvokeOnMainThread(() =>
                            StatusMessage = $"Очікування на {bindAddress}:{boundPort}..."),
                        () => MainThread.BeginInvokeOnMainThread(() =>
                            StatusMessage = "Співрозмовник підключився! Рукостискання..."),
                        cts.Token);
                    subtitle = $"TCP Host · :{port}";
                }
                else
                {
                    StatusMessage = $"Підключення до {hostText}:{port}...";
                    connected = await ChatConnector.ConnectTcpAsync(hostText, port, trimmedNick, cts.Token);
                    subtitle = $"TCP · {hostText}:{port}";
                }
            }

            var history = new HistoryStore(FileSystem.AppDataDirectory, trimmedNick);
            var session = new ChatSession(connected.Connection, trimmedNick, connected.PeerNick);

            // Immediately clear in-memory password after entering the room.
            ClearPassword();
            StatusMessage = string.Empty;
            await _openChatAsync(new ChatLaunchArgs(session, history, subtitle));
        }
        catch (OperationCanceledException)
        {
            StatusMessage = "Скасовано.";
        }
        catch (HandshakeException ex)
        {
            ErrorMessage = ex.Message;
        }
        catch (TimeoutException ex)
        {
            ErrorMessage = ex.Message;
        }
        catch (ProtocolException ex)
        {
            ErrorMessage = $"Помилка протоколу: {ex.Message}";
        }
        catch (SocketException ex)
        {
            ErrorMessage = $"Помилка мережі: {ex.Message}";
        }
        catch (IOException ex)
        {
            ErrorMessage = $"Помилка з'єднання: {ex.Message}";
        }
        finally
        {
            _connectCts = null;
            IsBusy = false;
        }
    }

    private static bool IsLoopbackHost(string host)
    {
        return string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase)
            || (IPAddress.TryParse(host, out IPAddress? ip) && IPAddress.IsLoopback(ip));
    }
}
