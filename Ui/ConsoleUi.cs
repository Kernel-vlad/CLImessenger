using System.Globalization;
using System.Net.Sockets;
using System.Text;
using System.Threading.Channels;
using CliMessenger.Chat;
using CliMessenger.Protocol;

namespace CliMessenger.Ui;

public sealed class ConsoleUi
{
    private const int TickIntervalMilliseconds = 200;
    private const int KeyPollIntervalMilliseconds = 15;

    private readonly ChatSession _session;
    private readonly HistoryStore _history;
    private readonly string _localNick;
    private readonly string _peerNick;
    private readonly bool _interactive;
    private readonly bool _colorEnabled;
    private readonly LineEditor _editor = new();
    private readonly object _gate = new();

    private CancellationTokenSource? _exitCts;
    private Task? _tickTask;
    private bool _uiReady;
    private bool _closing;
    private bool _peerGone;
    private bool _peerTyping;
    private DateTimeOffset _peerTypingUntil;
    private bool _typingShown;
    private bool _localTypingSent;
    private DateTimeOffset _lastLocalEditUtc;

    public ConsoleUi(ChatSession session, HistoryStore history)
    {
        _session = session ?? throw new ArgumentNullException(nameof(session));
        _history = history ?? throw new ArgumentNullException(nameof(history));
        _localNick = session.LocalNick;
        _peerNick = session.PeerNick;
        _interactive = !Console.IsInputRedirected && !Console.IsOutputRedirected;
        _colorEnabled = _interactive && string.IsNullOrEmpty(Environment.GetEnvironmentVariable("NO_COLOR"));

        _session.ChatReceived += OnChatReceived;
        _session.PeerTypingChanged += OnPeerTypingChanged;
        _session.PeerStatusChanged += OnPeerStatusChanged;
        _session.WarningOccurred += OnWarningOccurred;
        _session.Disconnected += OnDisconnected;
    }

    public bool PeerGone
    {
        get
        {
            lock (_gate)
            {
                return _peerGone;
            }
        }
    }

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        using var exitCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        lock (_gate)
        {
            _exitCts = exitCts;
        }

        bool previousTreatControlC = false;
        bool treatControlCChanged = false;

        try
        {
            PrintStartup();

            if (_interactive)
            {
                try
                {
                    previousTreatControlC = Console.TreatControlCAsInput;
                    Console.TreatControlCAsInput = true;
                    treatControlCChanged = true;
                }
                catch (Exception ex) when (ex is IOException or InvalidOperationException or PlatformNotSupportedException)
                {
                }
            }

            lock (_gate)
            {
                _uiReady = true;
                if (_interactive)
                {
                    ClearBottomLocked();
                    DrawBottomLocked();
                }
            }

            _session.Start(exitCts.Token);
            _tickTask = Task.Run(() => TickLoopAsync(exitCts.Token), CancellationToken.None);

            if (_interactive)
            {
                await InteractiveInputLoopAsync(exitCts.Token).ConfigureAwait(false);
            }
            else
            {
                await PlainInputLoopAsync(exitCts.Token).ConfigureAwait(false);
            }
        }
        finally
        {
            lock (_gate)
            {
                _closing = true;
                _uiReady = false;
                if (_interactive && !_peerGone)
                {
                    ClearBottomLocked();
                    Console.WriteLine("* Leaving chat...");
                    Console.Out.Flush();
                }
            }

            exitCts.Cancel();
            if (_tickTask is not null)
            {
                try
                {
                    await _tickTask.ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                }
            }

            if (treatControlCChanged)
            {
                try
                {
                    Console.TreatControlCAsInput = previousTreatControlC;
                }
                catch (Exception ex) when (ex is IOException or InvalidOperationException or PlatformNotSupportedException)
                {
                }
            }
        }
    }

    private void PrintStartup()
    {
        Console.WriteLine($"* Connected to {SanitizeForDisplay(_peerNick)} as {SanitizeForDisplay(_localNick)}.");

        HistoryLoadResult result;
        try
        {
            result = _history.LoadForPeer(_peerNick);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Console.WriteLine($"* Warning: could not load history: {SanitizeForDisplay(ex.Message)}");
            return;
        }

        if (result.SkippedLines > 0)
        {
            Console.WriteLine($"* Warning: skipped {result.SkippedLines} unreadable history line(s).");
        }

        foreach (ChatMessage message in result.Messages)
        {
            Console.WriteLine(FormatChatLine(message));
        }

        if (result.Messages.Count > 0)
        {
            Console.WriteLine($"* Loaded {result.Messages.Count} message(s) from history.");
        }
    }

    private async Task InteractiveInputLoopAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            if (!Console.KeyAvailable)
            {
                try
                {
                    await Task.Delay(KeyPollIntervalMilliseconds, cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    return;
                }

                continue;
            }

            ConsoleKeyInfo key;
            try
            {
                key = Console.ReadKey(intercept: true);
            }
            catch (InvalidOperationException)
            {
                return;
            }

            bool isCtrlC = (key.Key == ConsoleKey.C && (key.Modifiers & ConsoleModifiers.Control) != 0)
                || key.KeyChar == '\u0003';
            if (isCtrlC)
            {
                return;
            }

            if (key.Key == ConsoleKey.Enter)
            {
                string text = _editor.Take();
                lock (_gate)
                {
                    if (_closing)
                    {
                        return;
                    }

                    if (_localTypingSent)
                    {
                        _localTypingSent = false;
                        QueueTypingLocked(false);
                    }

                    if (_uiReady)
                    {
                        RedrawBottomLocked();
                    }
                }

                await SubmitInputAsync(text, cancellationToken).ConfigureAwait(false);
                continue;
            }

            if (key.Key == ConsoleKey.Backspace)
            {
                lock (_gate)
                {
                    if (_closing)
                    {
                        return;
                    }

                    if (BackspaceInputLocked() && _uiReady)
                    {
                        RedrawBottomLocked();
                    }
                }

                continue;
            }

            if (key.KeyChar != '\0')
            {
                lock (_gate)
                {
                    if (_closing)
                    {
                        return;
                    }

                    if (AppendToInputLocked(key.KeyChar) && _uiReady)
                    {
                        RedrawBottomLocked();
                    }
                }
            }
        }
    }

    private async Task PlainInputLoopAsync(CancellationToken cancellationToken)
    {
        var inputLines = Channel.CreateUnbounded<string?>(
            new UnboundedChannelOptions { SingleWriter = true, SingleReader = true });

        var readerThread = new Thread(() =>
        {
            try
            {
                while (true)
                {
                    string? line = Console.In.ReadLine();
                    inputLines.Writer.TryWrite(line);
                    if (line is null)
                    {
                        break;
                    }
                }
            }
            catch (Exception)
            {
                inputLines.Writer.TryWrite(null);
            }
            finally
            {
                inputLines.Writer.TryComplete();
            }
        })
        {
            IsBackground = true,
            Name = "CliMessenger stdin reader",
        };

        readerThread.Start();

        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                if (PeerGone)
                {
                    break;
                }

                string? line;
                try
                {
                    line = await inputLines.Reader.ReadAsync(cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (ChannelClosedException)
                {
                    break;
                }

                if (line is null)
                {
                    break;
                }

                await SubmitInputAsync(line, cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            inputLines.Writer.TryComplete();
        }
    }

    private async Task SubmitInputAsync(string rawText, CancellationToken cancellationToken)
    {
        string text = rawText.Trim();
        if (text.Length == 0)
        {
            return;
        }

        if (text.Length > ProtocolConstants.MaxTextLength)
        {
            lock (_gate)
            {
                if (!_closing)
                {
                    RenderLineLocked($"* Message is too long (maximum {ProtocolConstants.MaxTextLength} characters).");
                }
            }

            return;
        }

        try
        {
            ChatMessage message = await _session.SendChatAsync(text, cancellationToken).ConfigureAwait(false);

            string? historyError = null;
            try
            {
                _history.Append(message);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                historyError = $"could not save history: {ex.Message}";
            }

            lock (_gate)
            {
                if (_closing)
                {
                    return;
                }

                RenderLineLocked(FormatChatLine(message));
                if (historyError is not null)
                {
                    RenderLineLocked($"* Warning: {SanitizeForDisplay(historyError)}");
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex) when (ex is IOException or SocketException or ObjectDisposedException or InvalidOperationException)
        {
            lock (_gate)
            {
                if (!_closing)
                {
                    RenderLineLocked($"* Failed to send message: {SanitizeForDisplay(ex.Message)}");
                }
            }
        }
    }

    private async Task TickLoopAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            await Task.Delay(TickIntervalMilliseconds, cancellationToken).ConfigureAwait(false);
            DateTimeOffset now = DateTimeOffset.UtcNow;

            lock (_gate)
            {
                if (_closing)
                {
                    continue;
                }

                if (_peerTyping && now >= _peerTypingUntil)
                {
                    SetPeerTypingLocked(false);
                }

                if (_localTypingSent
                    && !_editor.IsEmpty
                    && now - _lastLocalEditUtc >= TimeSpan.FromSeconds(ProtocolConstants.TypingIdleSeconds))
                {
                    _localTypingSent = false;
                    QueueTypingLocked(false);
                }
            }
        }
    }

    private void OnChatReceived(ChatMessage message)
    {
        string? historyError = null;
        try
        {
            _history.Append(message);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            historyError = $"could not save history: {ex.Message}";
        }

        lock (_gate)
        {
            if (_closing)
            {
                return;
            }

            _peerTyping = false;
            RenderLineLocked(FormatChatLine(message));
            if (historyError is not null)
            {
                RenderLineLocked($"* Warning: {SanitizeForDisplay(historyError)}");
            }
        }
    }

    private void OnPeerTypingChanged(bool isTyping)
    {
        lock (_gate)
        {
            if (_closing || _peerGone)
            {
                return;
            }

            SetPeerTypingLocked(isTyping);
        }
    }

    private void SetPeerTypingLocked(bool isTyping)
    {
        bool changed = _peerTyping != isTyping;
        _peerTyping = isTyping;
        if (isTyping)
        {
            _peerTypingUntil = DateTimeOffset.UtcNow.AddSeconds(ProtocolConstants.TypingExpireSeconds);
        }

        if (!_interactive)
        {
            if (changed && isTyping)
            {
                Console.WriteLine($"* {SanitizeForDisplay(_peerNick)} is typing...");
                Console.Out.Flush();
            }

            return;
        }

        if (changed)
        {
            RedrawBottomLocked();
        }
    }

    private void OnPeerStatusChanged(string status)
    {
        lock (_gate)
        {
            if (_closing || _peerGone)
            {
                return;
            }

            RenderLineLocked($"* {SanitizeForDisplay(_peerNick)} is {SanitizeForDisplay(status)}.");
        }
    }

    private void OnWarningOccurred(string message)
    {
        lock (_gate)
        {
            if (_closing)
            {
                return;
            }

            RenderLineLocked($"* Warning: {SanitizeForDisplay(message)}");
        }
    }

    private void OnDisconnected(string reason)
    {
        CancellationTokenSource? exitCts;
        lock (_gate)
        {
            if (_closing || _peerGone)
            {
                return;
            }

            _peerGone = true;
            _peerTyping = false;

            if (_interactive && _uiReady)
            {
                ClearBottomLocked();
            }

            Console.WriteLine($"* {SanitizeForDisplay(reason)}");
            Console.Out.Flush();
            exitCts = _exitCts;
        }

        if (exitCts is not null)
        {
            // Cancel off the receive thread: continuations may otherwise run inline
            // and deadlock while the session waits for its receive loop to finish.
            _ = Task.Run(() =>
            {
                try
                {
                    exitCts.Cancel();
                }
                catch (ObjectDisposedException)
                {
                }
            });
        }
    }

    private bool AppendToInputLocked(char value)
    {
        if (!_editor.Append(value))
        {
            return false;
        }

        AfterLocalEditLocked();
        return true;
    }

    private bool BackspaceInputLocked()
    {
        if (!_editor.Backspace())
        {
            return false;
        }

        AfterLocalEditLocked();
        return true;
    }

    private void AfterLocalEditLocked()
    {
        _lastLocalEditUtc = DateTimeOffset.UtcNow;
        bool hasText = !_editor.IsEmpty;

        if (hasText && !_localTypingSent)
        {
            _localTypingSent = true;
            QueueTypingLocked(true);
        }
        else if (!hasText && _localTypingSent)
        {
            _localTypingSent = false;
            QueueTypingLocked(false);
        }
    }

    private void QueueTypingLocked(bool isTyping)
    {
        _ = SendTypingBestEffortAsync(isTyping);
    }

    private async Task SendTypingBestEffortAsync(bool isTyping)
    {
        if (_closing)
        {
            return;
        }

        try
        {
            await _session.SendTypingAsync(isTyping, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or SocketException or ObjectDisposedException or InvalidOperationException or OperationCanceledException)
        {
        }
    }

    private void ClearBottomLocked()
    {
        if (!_interactive || !_uiReady)
        {
            return;
        }

        if (_typingShown)
        {
            Console.Write("\x1b[1A");
            _typingShown = false;
        }

        Console.Write("\r\x1b[J");
    }

    private void DrawBottomLocked()
    {
        if (!_interactive || !_uiReady)
        {
            return;
        }

        if (_peerTyping && !_peerGone && !_closing)
        {
            string indicator = $"* {SanitizeForDisplay(_peerNick)} is typing...";
            if (_colorEnabled)
            {
                Console.Write($"\x1b[2m{indicator}\x1b[0m\n");
            }
            else
            {
                Console.Write(indicator + "\n");
            }

            _typingShown = true;
        }
        else
        {
            _typingShown = false;
        }

        Console.Write("You> ");
        Console.Write(_editor.Text);
        Console.Out.Flush();
    }

    private void RedrawBottomLocked()
    {
        if (!_interactive || !_uiReady)
        {
            return;
        }

        ClearBottomLocked();
        DrawBottomLocked();
    }

    private void RenderLineLocked(string line)
    {
        if (_interactive && _uiReady)
        {
            ClearBottomLocked();
            Console.WriteLine(line);
            DrawBottomLocked();
            Console.Out.Flush();
        }
        else
        {
            Console.WriteLine(line);
            Console.Out.Flush();
        }
    }

    private static string FormatChatLine(ChatMessage message)
    {
        string label = message.Direction == ChatDirection.Sent
            ? "You"
            : SanitizeForDisplay(message.From);
        return $"[{message.TimestampUtc.ToLocalTime():HH:mm}] {label}: {SanitizeForDisplay(message.Text)}";
    }

    private static string SanitizeForDisplay(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        var builder = new StringBuilder(text.Length);
        foreach (char c in text)
        {
            UnicodeCategory category = CharUnicodeInfo.GetUnicodeCategory(c);
            if (char.IsControl(c)
                || category is UnicodeCategory.Control
                    or UnicodeCategory.Format
                    or UnicodeCategory.LineSeparator
                    or UnicodeCategory.ParagraphSeparator)
            {
                builder.Append(' ');
            }
            else
            {
                builder.Append(c);
            }
        }

        return builder.ToString();
    }
}
