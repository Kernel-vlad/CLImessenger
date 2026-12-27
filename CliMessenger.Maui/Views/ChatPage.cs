using CliMessenger.Maui.Models;
using CliMessenger.Maui.ViewModels;
using Microsoft.Maui.Controls.Shapes;

namespace CliMessenger.Maui.Views;

public sealed class ChatPage : ContentPage
{
    private readonly ChatViewModel _vm;
    private readonly CollectionView _messagesView;
    private readonly Entry _messageEntry;

    public ChatPage(ChatLaunchArgs args)
    {
        NavigationPage.SetHasNavigationBar(this, false);

        _vm = new ChatViewModel(args, () => Navigation.PopAsync());
        BindingContext = _vm;

        var peerLabel = new Label
        {
            Text = _vm.PeerNick,
            FontSize = 18,
            FontAttributes = FontAttributes.Bold,
            TextColor = Colors.White,
            LineBreakMode = LineBreakMode.TailTruncation,
        };

        var subtitleLabel = new Label
        {
            Text = _vm.Subtitle,
            FontSize = 12,
            TextColor = Color.FromArgb("#DBEAFE"),
            LineBreakMode = LineBreakMode.TailTruncation,
        };

        var statusPillLabel = new Label
        {
            FontSize = 11,
            TextColor = Colors.White,
            VerticalOptions = LayoutOptions.Center,
        };
        statusPillLabel.SetBinding(Label.TextProperty, nameof(ChatViewModel.PeerStatus));

        var leaveButton = new Button
        {
            Text = "Вийти",
            BackgroundColor = Color.FromArgb("#1E3A8A"),
            TextColor = Colors.White,
            FontSize = 13,
            HeightRequest = 34,
            CornerRadius = 8,
            Padding = new Thickness(12, 0),
            Command = _vm.LeaveCommand,
        };

        var headerGrid = new Grid
        {
            BackgroundColor = Color.FromArgb("#1D4ED8"),
            Padding = new Thickness(16, 12),
            ColumnSpacing = 12,
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto),
                new ColumnDefinition(GridLength.Auto),
            },
        };
        headerGrid.Add(new VerticalStackLayout
        {
            Spacing = 2,
            VerticalOptions = LayoutOptions.Center,
            Children = { peerLabel, subtitleLabel },
        }, 0);
        headerGrid.Add(statusPillLabel, 1);
        headerGrid.Add(leaveButton, 2);

        // Disconnect banner
        var disconnectLabel = new Label
        {
            FontSize = 13,
            TextColor = Color.FromArgb("#991B1B"),
            VerticalOptions = LayoutOptions.Center,
        };
        disconnectLabel.SetBinding(Label.TextProperty, nameof(ChatViewModel.DisconnectReason));

        var returnButton = new Button
        {
            Text = "Назад",
            BackgroundColor = Color.FromArgb("#DC2626"),
            TextColor = Colors.White,
            FontSize = 12,
            HeightRequest = 32,
            CornerRadius = 8,
            Padding = new Thickness(10, 0),
            Command = _vm.LeaveCommand,
        };

        var disconnectBanner = new Grid
        {
            BackgroundColor = Color.FromArgb("#FEE2E2"),
            Padding = new Thickness(16, 8),
            ColumnSpacing = 12,
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto),
            },
        };
        disconnectBanner.Add(disconnectLabel, 0);
        disconnectBanner.Add(returnButton, 1);
        disconnectBanner.SetBinding(IsVisibleProperty, nameof(ChatViewModel.IsDisconnected));

        // Message list
        _messagesView = new CollectionView
        {
            ItemsSource = _vm.Messages,
            SelectionMode = SelectionMode.None,
            ItemsLayout = new LinearItemsLayout(ItemsLayoutOrientation.Vertical) { ItemSpacing = 6 },
            ItemTemplate = new DataTemplate(BuildMessageTemplate),
            Margin = new Thickness(12, 8),
        };

        var typingLabel = new Label
        {
            FontSize = 12,
            FontAttributes = FontAttributes.Italic,
            TextColor = Color.FromArgb("#64748B"),
            Margin = new Thickness(16, 0, 16, 4),
        };
        typingLabel.SetBinding(Label.TextProperty, nameof(ChatViewModel.TypingText));
        typingLabel.SetBinding(IsVisibleProperty, nameof(ChatViewModel.HasTyping));

        _messageEntry = new Entry
        {
            Placeholder = "Повідомлення...",
            ReturnType = ReturnType.Send,
            HeightRequest = 44,
        };
        _messageEntry.SetBinding(Entry.TextProperty, nameof(ChatViewModel.DraftText));
        _messageEntry.SetBinding(IsEnabledProperty, nameof(ChatViewModel.IsConnected));
        _messageEntry.SetBinding(Entry.ReturnCommandProperty, nameof(ChatViewModel.SendCommand));

        var sendButton = new Button
        {
            Text = "Надіслати",
            BackgroundColor = Color.FromArgb("#2563EB"),
            TextColor = Colors.White,
            FontAttributes = FontAttributes.Bold,
            HeightRequest = 44,
            CornerRadius = 10,
            Padding = new Thickness(16, 0),
        };
        sendButton.SetBinding(Button.CommandProperty, nameof(ChatViewModel.SendCommand));

        var composerGrid = new Grid
        {
            Padding = new Thickness(12, 8, 12, 12),
            ColumnSpacing = 8,
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto),
            },
        };
        composerGrid.Add(_messageEntry, 0);
        composerGrid.Add(sendButton, 1);

        var chatBody = new Grid
        {
            MaximumWidthRequest = 860,
            HorizontalOptions = LayoutOptions.Fill,
            RowDefinitions =
            {
                new RowDefinition(GridLength.Auto),
                new RowDefinition(GridLength.Star),
                new RowDefinition(GridLength.Auto),
                new RowDefinition(GridLength.Auto),
            },
        };
        chatBody.Add(disconnectBanner, 0, 0);
        chatBody.Add(_messagesView, 0, 1);
        chatBody.Add(typingLabel, 0, 2);
        chatBody.Add(composerGrid, 0, 3);

        var root = new Grid
        {
            RowDefinitions =
            {
                new RowDefinition(GridLength.Auto),
                new RowDefinition(GridLength.Star),
            },
        };
        root.Add(headerGrid, 0, 0);
        root.Add(chatBody, 0, 1);

        Content = root;

        _vm.MessageAdded += ScrollToLastMessage;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await _vm.StartAsync();
    }

    protected override bool OnBackButtonPressed()
    {
        _ = _vm.LeaveAsync().ContinueWith(_ =>
            MainThread.BeginInvokeOnMainThread(async () => await Navigation.PopAsync()));
        return true;
    }

    protected override async void OnDisappearing()
    {
        base.OnDisappearing();
        await _vm.LeaveAsync();
    }

    private void ScrollToLastMessage()
    {
        if (_vm.Messages.Count == 0)
        {
            return;
        }

        MainThread.BeginInvokeOnMainThread(() =>
        {
            if (_vm.Messages.Count > 0)
            {
                _messagesView.ScrollTo(_vm.Messages.Count - 1, position: ScrollToPosition.End, animate: false);
            }
        });
    }

    private static View BuildMessageTemplate()
    {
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
                Children = { bubbleText, metaLabel },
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
}
