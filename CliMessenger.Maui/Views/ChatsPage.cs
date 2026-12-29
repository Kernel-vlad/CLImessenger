using System.Collections.ObjectModel;
using CliMessenger.Maui.Models;
using CliMessenger.Maui.Services;
using CliMessenger.V2;
using Microsoft.Maui.Controls.Shapes;

namespace CliMessenger.Maui.Views;

public sealed class ChatsPage : ContentPage
{
    private readonly V2ClientSession _session;
    private readonly ObservableCollection<ConversationListItem> _items = new();
    private readonly Label _connectionLabel;
    private readonly Label _emptyLabel;
    private readonly RefreshView _refreshView;
    private readonly CollectionView _listView;
    private bool _loaded;

    public ChatsPage(V2ClientSession session)
    {
        _session = session ?? throw new ArgumentNullException(nameof(session));
        NavigationPage.SetHasNavigationBar(this, false);

        _connectionLabel = new Label
        {
            Text = _session.IsConnected ? "Онлайн" : "Підключення...",
            FontSize = 12,
            TextColor = Color.FromArgb("#DBEAFE"),
        };

        var logoutButton = BuildHeaderButton("Вийти", LogoutAsync);
        var refreshButton = BuildHeaderButton("↻", RefreshAsync);

        var header = new Grid
        {
            BackgroundColor = Color.FromArgb("#1D4ED8"),
            Padding = new Thickness(16, 12),
            ColumnSpacing = 8,
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto),
                new ColumnDefinition(GridLength.Auto),
            },
        };
        header.Add(new VerticalStackLayout
        {
            Spacing = 2,
            Children =
            {
                new Label
                {
                    Text = $"{_session.CurrentUser.DisplayName} (@{_session.CurrentUser.Username})",
                    FontSize = 17,
                    FontAttributes = FontAttributes.Bold,
                    TextColor = Colors.White,
                    LineBreakMode = LineBreakMode.TailTruncation,
                },
                _connectionLabel,
            },
        }, 0);
        header.Add(refreshButton, 1);
        header.Add(logoutButton, 2);

        var newDmButton = new Button
        {
            Text = "+ Новий чат",
            BackgroundColor = Color.FromArgb("#2563EB"),
            TextColor = Colors.White,
            FontSize = 13,
            FontAttributes = FontAttributes.Bold,
            HeightRequest = 40,
            CornerRadius = 10,
        };
        newDmButton.Clicked += async (_, _) => await Navigation.PushAsync(new NewChatPage(_session));

        var newGroupButton = new Button
        {
            Text = "+ Нова група",
            BackgroundColor = Color.FromArgb("#059669"),
            TextColor = Colors.White,
            FontSize = 13,
            FontAttributes = FontAttributes.Bold,
            HeightRequest = 40,
            CornerRadius = 10,
        };
        newGroupButton.Clicked += async (_, _) => await Navigation.PushAsync(new CreateGroupPage(_session));

        var actionBar = new Grid
        {
            Padding = new Thickness(12, 10),
            ColumnSpacing = 10,
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Star),
            },
        };
        actionBar.Add(newDmButton, 0);
        actionBar.Add(newGroupButton, 1);

        _emptyLabel = new Label
        {
            Text = "Ще немає чатів.\nНатисни «+ Новий чат» або «+ Нова група».",
            HorizontalTextAlignment = TextAlignment.Center,
            VerticalOptions = LayoutOptions.Center,
            TextColor = Color.FromArgb("#64748B"),
            FontSize = 14,
            Margin = new Thickness(24),
            IsVisible = false,
        };

        _listView = new CollectionView
        {
            ItemsSource = _items,
            SelectionMode = SelectionMode.None,
            ItemTemplate = new DataTemplate(BuildConversationTemplate),
            ItemsLayout = new LinearItemsLayout(ItemsLayoutOrientation.Vertical) { ItemSpacing = 2 },
        };

        _refreshView = new RefreshView
        {
            Content = _listView,
        };
        _refreshView.Refreshing += async (_, _) => await RefreshAsync();

        var body = new Grid
        {
            MaximumWidthRequest = 760,
            HorizontalOptions = LayoutOptions.Fill,
            RowDefinitions =
            {
                new RowDefinition(GridLength.Auto),
                new RowDefinition(GridLength.Star),
            },
        };
        body.Add(actionBar, 0, 0);
        body.Add(new Grid { Children = { _refreshView, _emptyLabel } }, 0, 1);

        var root = new Grid
        {
            RowDefinitions =
            {
                new RowDefinition(GridLength.Auto),
                new RowDefinition(GridLength.Star),
            },
        };
        root.Add(header, 0, 0);
        root.Add(body, 0, 1);
        Content = root;

        _session.ConnectionStateChanged += OnConnectionStateChanged;
        _session.MessageReceived += OnMessageReceived;
        _session.ConversationEvent += OnConversationEvent;
        _session.PresenceChanged += OnPresenceChanged;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        _session.OpenConversationId = null;
        if (!_loaded)
        {
            _loaded = true;
            await RefreshAsync();
        }
        else
        {
            await RefreshAsync();
        }
    }

    private async Task RefreshAsync()
    {
        try
        {
            List<ConversationDto> conversations = await _session.Api.GetConversationsAsync();
            MainThread.BeginInvokeOnMainThread(() =>
            {
                _items.Clear();
                foreach (ConversationDto dto in conversations)
                {
                    _items.Add(new ConversationListItem(dto, _session.CurrentUser.Id));
                }

                _emptyLabel.IsVisible = _items.Count == 0;
            });
        }
        catch (Exception ex)
        {
            MainThread.BeginInvokeOnMainThread(() =>
                _connectionLabel.Text = $"Помилка: {ex.Message}");
        }
        finally
        {
            MainThread.BeginInvokeOnMainThread(() => _refreshView.IsRefreshing = false);
        }
    }

    private void OnConnectionStateChanged(string state)
    {
        MainThread.BeginInvokeOnMainThread(() => _connectionLabel.Text = state);
    }

    private void OnMessageReceived(MessageDto message)
    {
        MainThread.BeginInvokeOnMainThread(() =>
        {
            ConversationListItem? existing = _items.FirstOrDefault(i => i.Id == message.ConversationId);
            if (existing is null)
            {
                _ = RefreshAsync();
                return;
            }

            bool isOpen = _session.OpenConversationId == message.ConversationId;
            bool isFromOther = message.SenderUserId != _session.CurrentUser.Id;
            existing.ApplyIncomingMessage(message, _session.CurrentUser.Id, incrementUnread: isFromOther && !isOpen);

            int index = _items.IndexOf(existing);
            if (index > 0)
            {
                _items.Move(index, 0);
            }
        });
    }

    private void OnConversationEvent(WsEnvelope env)
    {
        _ = RefreshAsync();
    }

    private void OnPresenceChanged(Guid userId, bool isOnline)
    {
        MainThread.BeginInvokeOnMainThread(() =>
        {
            foreach (ConversationListItem item in _items.Where(i => !i.IsGroup))
            {
                if (item.Dto.Members.Any(m => m.UserId == userId))
                {
                    item.IsPeerOnline = isOnline;
                }
            }
        });
    }

    private async Task OpenConversationAsync(ConversationListItem item)
    {
        item.UnreadCount = 0;
        await Navigation.PushAsync(new ChatPage(_session, item.Dto));
    }

    private async Task LogoutAsync()
    {
        _session.ConnectionStateChanged -= OnConnectionStateChanged;
        _session.MessageReceived -= OnMessageReceived;
        _session.ConversationEvent -= OnConversationEvent;
        _session.PresenceChanged -= OnPresenceChanged;

        await _session.LogoutAsync();
        Navigation.InsertPageBefore(new AuthPage(), this);
        await Navigation.PopAsync();
    }

    private View BuildConversationTemplate()
    {
        var avatarLabel = new Label
        {
            TextColor = Colors.White,
            FontAttributes = FontAttributes.Bold,
            FontSize = 18,
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center,
        };
        avatarLabel.SetBinding(Label.TextProperty, nameof(ConversationListItem.AvatarLetter));

        var avatar = new Border
        {
            WidthRequest = 46,
            HeightRequest = 46,
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 23 },
            Content = avatarLabel,
        };
        avatar.SetBinding(Border.BackgroundColorProperty, nameof(ConversationListItem.AvatarColor));

        var onlineDot = new Border
        {
            WidthRequest = 12,
            HeightRequest = 12,
            BackgroundColor = Color.FromArgb("#22C55E"),
            Stroke = Colors.White,
            StrokeThickness = 2,
            StrokeShape = new RoundRectangle { CornerRadius = 6 },
            HorizontalOptions = LayoutOptions.End,
            VerticalOptions = LayoutOptions.End,
        };
        onlineDot.SetBinding(IsVisibleProperty, nameof(ConversationListItem.IsPeerOnline));

        var avatarHost = new Grid { WidthRequest = 48, HeightRequest = 48, Children = { avatar, onlineDot } };

        var titleLabel = new Label
        {
            FontSize = 16,
            FontAttributes = FontAttributes.Bold,
            LineBreakMode = LineBreakMode.TailTruncation,
        };
        titleLabel.SetBinding(Label.TextProperty, nameof(ConversationListItem.Title));

        var timeLabel = new Label
        {
            FontSize = 12,
            TextColor = Color.FromArgb("#64748B"),
            HorizontalOptions = LayoutOptions.End,
        };
        timeLabel.SetBinding(Label.TextProperty, nameof(ConversationListItem.TimeText));

        var previewLabel = new Label
        {
            FontSize = 13,
            TextColor = Color.FromArgb("#64748B"),
            LineBreakMode = LineBreakMode.TailTruncation,
            MaxLines = 1,
        };
        previewLabel.SetBinding(Label.TextProperty, nameof(ConversationListItem.LastMessagePreview));

        var badgeText = new Label
        {
            FontSize = 11,
            FontAttributes = FontAttributes.Bold,
            TextColor = Colors.White,
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center,
        };
        badgeText.SetBinding(Label.TextProperty, nameof(ConversationListItem.UnreadBadgeText));

        var badge = new Border
        {
            BackgroundColor = Color.FromArgb("#2563EB"),
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 10 },
            Padding = new Thickness(7, 2),
            MinimumWidthRequest = 22,
            HorizontalOptions = LayoutOptions.End,
            Content = badgeText,
        };
        badge.SetBinding(IsVisibleProperty, nameof(ConversationListItem.HasUnread));

        var topRow = new Grid
        {
            ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) },
            ColumnSpacing = 8,
        };
        topRow.Add(titleLabel, 0);
        topRow.Add(timeLabel, 1);

        var bottomRow = new Grid
        {
            ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) },
            ColumnSpacing = 8,
        };
        bottomRow.Add(previewLabel, 0);
        bottomRow.Add(badge, 1);

        var row = new Grid
        {
            Padding = new Thickness(14, 10),
            ColumnSpacing = 12,
            ColumnDefinitions = { new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star) },
        };
        row.Add(avatarHost, 0);
        row.Add(new VerticalStackLayout { Spacing = 3, VerticalOptions = LayoutOptions.Center, Children = { topRow, bottomRow } }, 1);

        var tap = new TapGestureRecognizer();
        tap.Tapped += async (sender, _) =>
        {
            if (sender is BindableObject bo && bo.BindingContext is ConversationListItem item)
            {
                await OpenConversationAsync(item);
            }
        };
        row.GestureRecognizers.Add(tap);

        return row;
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
