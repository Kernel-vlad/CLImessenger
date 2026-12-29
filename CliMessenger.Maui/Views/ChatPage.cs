using System.Collections.ObjectModel;
using CliMessenger.Maui.Models;
using CliMessenger.Maui.Services;
using CliMessenger.Protocol;
using CliMessenger.V2;
using Microsoft.Maui.Controls.Shapes;

namespace CliMessenger.Maui.Views;

public sealed class ChatPage : ContentPage
{
    private readonly V2ClientSession _session;
    private readonly ConversationDto _conversation;
    private readonly ObservableCollection<ChatMessageItem> _messages = new();
    private readonly Dictionary<Guid, DateTimeOffset> _typingUsers = new();
    private readonly Dictionary<Guid, string> _memberNames = new();

    private readonly CollectionView _messagesView;
    private readonly Button _loadOlderButton;
    private readonly Label _subtitleLabel;
    private readonly Label _typingLabel;
    private readonly Label _connectionBanner;
    private readonly Entry _messageEntry;
    private readonly Button _sendButton;

    private readonly CancellationTokenSource _pageCts = new();
    private bool _loaded;
    private bool _hasMore;
    private bool _localTypingSent;
    private DateTimeOffset _lastLocalEditUtc;

    public ChatPage(V2ClientSession session, ConversationDto conversation)
    {
        _session = session ?? throw new ArgumentNullException(nameof(session));
        _conversation = conversation ?? throw new ArgumentNullException(nameof(conversation));
        NavigationPage.SetHasNavigationBar(this, false);

        foreach (ConversationMemberDto m in _conversation.Members)
        {
            _memberNames[m.UserId] = m.DisplayName;
        }

        var backButton = BuildHeaderButton("←", async () => await Navigation.PopAsync());

        _subtitleLabel = new Label
        {
            Text = BuildSubtitleText(),
            FontSize = 12,
            TextColor = Color.FromArgb("#DBEAFE"),
            LineBreakMode = LineBreakMode.TailTruncation,
        };

        var header = new Grid
        {
            BackgroundColor = Color.FromArgb("#1D4ED8"),
            Padding = new Thickness(12, 12),
            ColumnSpacing = 10,
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Auto),
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto),
            },
        };
        header.Add(backButton, 0);
        header.Add(new VerticalStackLayout
        {
            Spacing = 2,
            VerticalOptions = LayoutOptions.Center,
            Children =
            {
                new Label
                {
                    Text = _conversation.Title,
                    FontSize = 18,
                    FontAttributes = FontAttributes.Bold,
                    TextColor = Colors.White,
                    LineBreakMode = LineBreakMode.TailTruncation,
                },
                _subtitleLabel,
            },
        }, 1);

        if (_conversation.Type == ConversationTypes.Group)
        {
            header.Add(BuildHeaderButton("Учасники", async () =>
                await Navigation.PushAsync(new GroupMembersPage(_session, _conversation))), 2);
        }

        _connectionBanner = new Label
        {
            BackgroundColor = Color.FromArgb("#FEF3C7"),
            TextColor = Color.FromArgb("#92400E"),
            FontSize = 12,
            HorizontalTextAlignment = TextAlignment.Center,
            Padding = new Thickness(12, 6),
            IsVisible = !_session.IsConnected,
            Text = "Перепідключення до сервера...",
        };

        _loadOlderButton = new Button
        {
            Text = "Завантажити старіші повідомлення",
            FontSize = 12,
            HeightRequest = 34,
            CornerRadius = 8,
            BackgroundColor = Color.FromArgb("#E2E8F0"),
            TextColor = Color.FromArgb("#1E293B"),
            Margin = new Thickness(16, 6, 16, 0),
            IsVisible = false,
        };
        _loadOlderButton.Clicked += async (_, _) => await LoadOlderAsync();

        _messagesView = new CollectionView
        {
            ItemsSource = _messages,
            SelectionMode = SelectionMode.None,
            ItemsLayout = new LinearItemsLayout(ItemsLayoutOrientation.Vertical) { ItemSpacing = 6 },
            ItemTemplate = new DataTemplate(BuildMessageTemplate),
            Margin = new Thickness(12, 6),
        };

        _typingLabel = new Label
        {
            FontSize = 12,
            FontAttributes = FontAttributes.Italic,
            TextColor = Color.FromArgb("#64748B"),
            Margin = new Thickness(16, 0, 16, 4),
            IsVisible = false,
        };

        _messageEntry = new Entry
        {
            Placeholder = "Повідомлення...",
            ReturnType = ReturnType.Send,
            HeightRequest = 44,
        };
        _messageEntry.TextChanged += OnDraftChanged;
        _messageEntry.Completed += async (_, _) => await SendAsync();

        _sendButton = new Button
        {
            Text = "Надіслати",
            BackgroundColor = Color.FromArgb("#2563EB"),
            TextColor = Colors.White,
            FontAttributes = FontAttributes.Bold,
            HeightRequest = 44,
            CornerRadius = 10,
            Padding = new Thickness(16, 0),
        };
        _sendButton.Clicked += async (_, _) => await SendAsync();

        var composer = new Grid
        {
            Padding = new Thickness(12, 8, 12, 12),
            ColumnSpacing = 8,
            ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) },
        };
        composer.Add(_messageEntry, 0);
        composer.Add(_sendButton, 1);

        var chatBody = new Grid
        {
            MaximumWidthRequest = 860,
            HorizontalOptions = LayoutOptions.Fill,
            RowDefinitions =
            {
                new RowDefinition(GridLength.Auto),
                new RowDefinition(GridLength.Auto),
                new RowDefinition(GridLength.Star),
                new RowDefinition(GridLength.Auto),
                new RowDefinition(GridLength.Auto),
            },
        };
        chatBody.Add(_connectionBanner, 0, 0);
        chatBody.Add(_loadOlderButton, 0, 1);
        chatBody.Add(_messagesView, 0, 2);
        chatBody.Add(_typingLabel, 0, 3);
        chatBody.Add(composer, 0, 4);

        var root = new Grid
        {
            RowDefinitions =
            {
                new RowDefinition(GridLength.Auto),
                new RowDefinition(GridLength.Star),
            },
        };
        root.Add(header, 0, 0);
        root.Add(chatBody, 0, 1);
        Content = root;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        _session.OpenConversationId = _conversation.Id;
        SubscribeEvents();

        if (!_loaded)
        {
            _loaded = true;
            await LoadInitialMessagesAsync();
            _ = Task.Run(() => TypingTickLoopAsync(_pageCts.Token));
        }
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        UnsubscribeEvents();
        if (_session.OpenConversationId == _conversation.Id)
        {
            _session.OpenConversationId = null;
        }

        if (!Navigation.NavigationStack.Contains(this))
        {
            _pageCts.Cancel();
            _pageCts.Dispose();
        }
    }

    private void SubscribeEvents()
    {
        _session.MessageReceived += OnMessageReceived;
        _session.MessageAcked += OnMessageAcked;
        _session.TypingChanged += OnTypingChanged;
        _session.PresenceChanged += OnPresenceChanged;
        _session.ConnectionStateChanged += OnConnectionStateChanged;
    }

    private void UnsubscribeEvents()
    {
        _session.MessageReceived -= OnMessageReceived;
        _session.MessageAcked -= OnMessageAcked;
        _session.TypingChanged -= OnTypingChanged;
        _session.PresenceChanged -= OnPresenceChanged;
        _session.ConnectionStateChanged -= OnConnectionStateChanged;
    }

    private async Task LoadInitialMessagesAsync()
    {
        try
        {
            MessagePageResponse page = await _session.Api.GetMessagesAsync(_conversation.Id);
            _hasMore = page.HasMore;
            _loadOlderButton.IsVisible = _hasMore;

            _messages.Clear();
            foreach (MessageDto dto in page.Messages)
            {
                _messages.Add(ToChatItem(dto));
            }

            ScrollToBottom();
            if (page.Messages.Count > 0)
            {
                long lastId = page.Messages[^1].Id;
                _ = MarkReadBestEffortAsync(lastId);
            }
        }
        catch (Exception ex)
        {
            _messages.Add(new ChatMessageItem(ChatItemKind.System, $"Не вдалося завантажити історію: {ex.Message}", string.Empty));
        }
    }

    private async Task LoadOlderAsync()
    {
        ChatMessageItem? first = _messages.FirstOrDefault(m => m.MessageId > 0);
        if (first is null)
        {
            return;
        }

        _loadOlderButton.IsEnabled = false;
        try
        {
            MessagePageResponse page = await _session.Api.GetMessagesAsync(_conversation.Id, beforeMessageId: first.MessageId);
            _hasMore = page.HasMore;
            _loadOlderButton.IsVisible = _hasMore;

            for (int i = page.Messages.Count - 1; i >= 0; i--)
            {
                _messages.Insert(0, ToChatItem(page.Messages[i]));
            }
        }
        catch (Exception ex)
        {
            _messages.Add(new ChatMessageItem(ChatItemKind.System, $"Помилка завантаження: {ex.Message}", string.Empty));
        }
        finally
        {
            _loadOlderButton.IsEnabled = true;
        }
    }

    private async Task SendAsync()
    {
        string text = _messageEntry.Text?.Trim() ?? string.Empty;
        if (text.Length == 0)
        {
            return;
        }

        if (text.Length > V2Constants.MaxMessageLength)
        {
            _messages.Add(new ChatMessageItem(ChatItemKind.System, $"Повідомлення задовге (макс. {V2Constants.MaxMessageLength} символів).", string.Empty));
            return;
        }

        string clientMessageId = Guid.NewGuid().ToString("N");
        _messageEntry.Text = string.Empty;
        if (_localTypingSent)
        {
            _localTypingSent = false;
            _ = _session.SendTypingAsync(_conversation.Id, false);
        }

        var optimistic = new ChatMessageItem(
            ChatItemKind.Outgoing,
            text,
            $"{DateTimeOffset.Now:HH:mm} · …",
            clientMessageId: clientMessageId);
        _messages.Add(optimistic);
        ScrollToBottom();

        try
        {
            await _session.SendMessageAsync(_conversation.Id, clientMessageId, text);
        }
        catch (Exception ex)
        {
            optimistic.MetaText = "Не надіслано";
            _messages.Add(new ChatMessageItem(ChatItemKind.System, ex.Message, string.Empty));
        }
    }

    private void OnDraftChanged(object? sender, TextChangedEventArgs e)
    {
        _lastLocalEditUtc = DateTimeOffset.UtcNow;
        bool hasText = !string.IsNullOrEmpty(e.NewTextValue);
        if (hasText && !_localTypingSent)
        {
            _localTypingSent = true;
            _ = _session.SendTypingAsync(_conversation.Id, true);
        }
        else if (!hasText && _localTypingSent)
        {
            _localTypingSent = false;
            _ = _session.SendTypingAsync(_conversation.Id, false);
        }
    }

    private void OnMessageReceived(MessageDto message)
    {
        if (message.ConversationId != _conversation.Id)
        {
            return;
        }

        MainThread.BeginInvokeOnMainThread(() =>
        {
            _memberNames[message.SenderUserId] = message.SenderDisplayName;
            _typingUsers.Remove(message.SenderUserId);
            UpdateTypingLabel();

            ChatMessageItem? existing = _messages.FirstOrDefault(m =>
                (!string.IsNullOrEmpty(message.ClientMessageId) && m.ClientMessageId == message.ClientMessageId)
                || (m.MessageId > 0 && m.MessageId == message.Id));

            if (existing is not null)
            {
                existing.MessageId = message.Id;
                string time = message.CreatedAtUtc.ToLocalTime().ToString("HH:mm");
                existing.MetaText = existing.Kind == ChatItemKind.Outgoing ? $"{time} · ✓" : time;
                return;
            }

            _messages.Add(ToChatItem(message));
            ScrollToBottom();

            if (message.SenderUserId != _session.CurrentUser.Id)
            {
                _ = MarkReadBestEffortAsync(message.Id);
            }
        });
    }

    private void OnMessageAcked(WsEnvelope ack)
    {
        if (ack.ConversationId != _conversation.Id || string.IsNullOrEmpty(ack.ClientMessageId))
        {
            return;
        }

        MainThread.BeginInvokeOnMainThread(() =>
        {
            ChatMessageItem? existing = _messages.FirstOrDefault(m => m.ClientMessageId == ack.ClientMessageId);
            if (existing is not null)
            {
                if (ack.MessageId.HasValue)
                {
                    existing.MessageId = ack.MessageId.Value;
                }

                string time = (ack.TimestampUtc ?? DateTimeOffset.UtcNow).ToLocalTime().ToString("HH:mm");
                existing.MetaText = $"{time} · ✓";
            }
        });
    }

    private void OnTypingChanged(Guid conversationId, Guid userId, bool isTyping)
    {
        if (conversationId != _conversation.Id || userId == _session.CurrentUser.Id)
        {
            return;
        }

        MainThread.BeginInvokeOnMainThread(() =>
        {
            if (isTyping)
            {
                _typingUsers[userId] = DateTimeOffset.UtcNow.AddSeconds(ProtocolConstants.TypingExpireSeconds);
            }
            else
            {
                _typingUsers.Remove(userId);
            }

            UpdateTypingLabel();
        });
    }

    private void OnPresenceChanged(Guid userId, bool isOnline)
    {
        if (_conversation.Type != ConversationTypes.Direct)
        {
            return;
        }

        ConversationMemberDto? peer = _conversation.Members.FirstOrDefault(m => m.UserId == userId);
        if (peer is null || userId == _session.CurrentUser.Id)
        {
            return;
        }

        MainThread.BeginInvokeOnMainThread(() =>
            _subtitleLabel.Text = $"@{peer.Username} · {(isOnline ? "онлайн" : "офлайн")}");
    }

    private void OnConnectionStateChanged(string state)
    {
        MainThread.BeginInvokeOnMainThread(() =>
        {
            bool connected = string.Equals(state, "Онлайн", StringComparison.Ordinal);
            _connectionBanner.IsVisible = !connected;
            _connectionBanner.Text = state;
        });
    }

    private async Task TypingTickLoopAsync(CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested)
            {
                await Task.Delay(500, ct).ConfigureAwait(false);
                DateTimeOffset now = DateTimeOffset.UtcNow;

                if (_localTypingSent && now - _lastLocalEditUtc >= TimeSpan.FromSeconds(ProtocolConstants.TypingIdleSeconds))
                {
                    _localTypingSent = false;
                    _ = _session.SendTypingAsync(_conversation.Id, false);
                }

                List<Guid> expired = _typingUsers.Where(kv => now >= kv.Value).Select(kv => kv.Key).ToList();
                if (expired.Count > 0)
                {
                    MainThread.BeginInvokeOnMainThread(() =>
                    {
                        foreach (Guid uid in expired)
                        {
                            _typingUsers.Remove(uid);
                        }

                        UpdateTypingLabel();
                    });
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private void UpdateTypingLabel()
    {
        if (_typingUsers.Count == 0)
        {
            _typingLabel.IsVisible = false;
            _typingLabel.Text = string.Empty;
            return;
        }

        List<string> names = _typingUsers.Keys
            .Select(uid => _memberNames.TryGetValue(uid, out string? n) ? n : "Хтось")
            .ToList();
        _typingLabel.Text = names.Count == 1
            ? $"{names[0]} набирає..."
            : $"{string.Join(", ", names)} набирають...";
        _typingLabel.IsVisible = true;
    }

    private async Task MarkReadBestEffortAsync(long messageId)
    {
        try
        {
            await _session.Api.MarkReadAsync(_conversation.Id, messageId).ConfigureAwait(false);
        }
        catch
        {
        }
    }

    private ChatMessageItem ToChatItem(MessageDto dto)
    {
        bool outgoing = dto.SenderUserId == _session.CurrentUser.Id;
        string time = dto.CreatedAtUtc.ToLocalTime().ToString("HH:mm");
        string? senderName = !outgoing && _conversation.Type == ConversationTypes.Group
            ? dto.SenderDisplayName
            : null;
        string meta = outgoing ? $"{time} · ✓" : time;

        return new ChatMessageItem(
            outgoing ? ChatItemKind.Outgoing : ChatItemKind.Incoming,
            dto.Text,
            meta,
            senderName: senderName,
            clientMessageId: dto.ClientMessageId,
            messageId: dto.Id);
    }

    private string BuildSubtitleText()
    {
        if (_conversation.Type == ConversationTypes.Group)
        {
            return $"{_conversation.MemberCount} учасників";
        }

        ConversationMemberDto? peer = _conversation.Members.FirstOrDefault(m => m.UserId != _session.CurrentUser.Id);
        return peer is null ? string.Empty : $"@{peer.Username} · {(peer.IsOnline ? "онлайн" : "офлайн")}";
    }

    private void ScrollToBottom()
    {
        if (_messages.Count == 0)
        {
            return;
        }

        MainThread.BeginInvokeOnMainThread(() =>
        {
            if (_messages.Count > 0)
            {
                _messagesView.ScrollTo(_messages.Count - 1, position: ScrollToPosition.End, animate: false);
            }
        });
    }

    private static View BuildMessageTemplate()
    {
        var senderLabel = new Label
        {
            FontSize = 12,
            FontAttributes = FontAttributes.Bold,
        };
        senderLabel.SetBinding(Label.TextProperty, nameof(ChatMessageItem.SenderName));
        senderLabel.SetBinding(Label.TextColorProperty, nameof(ChatMessageItem.SenderNameColor));
        senderLabel.SetBinding(IsVisibleProperty, nameof(ChatMessageItem.HasSenderName));

        var bubbleText = new Label
        {
            FontSize = 15,
            LineBreakMode = LineBreakMode.WordWrap,
        };
        bubbleText.SetBinding(Label.TextProperty, nameof(ChatMessageItem.Text));
        bubbleText.SetBinding(Label.TextColorProperty, nameof(ChatMessageItem.BubbleTextColor));

        var metaLabel = new Label
        {
            FontSize = 11,
            HorizontalOptions = LayoutOptions.End,
        };
        metaLabel.SetBinding(Label.TextProperty, nameof(ChatMessageItem.MetaText));
        metaLabel.SetBinding(Label.TextColorProperty, nameof(ChatMessageItem.MetaTextColor));
        metaLabel.SetBinding(IsVisibleProperty, nameof(ChatMessageItem.HasMeta));

        var bubble = new Border
        {
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 14 },
            Padding = new Thickness(12, 8),
            MaximumWidthRequest = 560,
            Content = new VerticalStackLayout
            {
                Spacing = 2,
                Children = { senderLabel, bubbleText, metaLabel },
            },
        };
        bubble.SetBinding(Border.BackgroundColorProperty, nameof(ChatMessageItem.BubbleBackground));
        bubble.SetBinding(View.HorizontalOptionsProperty, nameof(ChatMessageItem.BubbleAlignment));
        bubble.SetBinding(IsVisibleProperty, nameof(ChatMessageItem.IsBubble));

        var systemLabel = new Label
        {
            FontSize = 12,
            TextColor = Color.FromArgb("#64748B"),
            HorizontalOptions = LayoutOptions.Center,
            HorizontalTextAlignment = TextAlignment.Center,
            Margin = new Thickness(8, 2),
        };
        systemLabel.SetBinding(Label.TextProperty, nameof(ChatMessageItem.Text));
        systemLabel.SetBinding(IsVisibleProperty, nameof(ChatMessageItem.IsSystem));

        return new Grid
        {
            Padding = new Thickness(4, 0),
            Children = { bubble, systemLabel },
        };
    }

    private static Button BuildHeaderButton(string text, Func<Task> onClick)
    {
        var btn = new Button
        {
            Text = text,
            BackgroundColor = Color.FromArgb("#1E3A8A"),
            TextColor = Colors.White,
            FontSize = 13,
            HeightRequest = 34,
            CornerRadius = 8,
            Padding = new Thickness(12, 0),
        };
        btn.Clicked += async (_, _) => await onClick();
        return btn;
    }
}
