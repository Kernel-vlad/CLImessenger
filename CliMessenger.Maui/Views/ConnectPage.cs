using CliMessenger.Maui.ViewModels;
using Microsoft.Maui.Controls.Shapes;

namespace CliMessenger.Maui.Views;

public sealed class ConnectPage : ContentPage
{
    private readonly ConnectViewModel _vm;
    private readonly Button _relayTabButton;
    private readonly Button _directTabButton;
    private readonly Button _hostModeButton;
    private readonly Button _clientModeButton;

    public ConnectPage()
    {
        Title = "CLImessenger";
        NavigationPage.SetHasNavigationBar(this, false);

        _vm = new ConnectViewModel(OpenChatAsync);
        BindingContext = _vm;

        _relayTabButton = BuildSegmentButton("Інтернет (Relay)", _vm.SelectRelayCommand);
        _directTabButton = BuildSegmentButton("Локальна (TCP)", _vm.SelectDirectCommand);
        _hostModeButton = BuildSegmentButton("Host (чекати)", _vm.SelectDirectHostCommand);
        _clientModeButton = BuildSegmentButton("Connect (увійти)", _vm.SelectDirectClientCommand);

        var titleLabel = new Label
        {
            Text = "CLImessenger",
            FontSize = 30,
            FontAttributes = FontAttributes.Bold,
            HorizontalOptions = LayoutOptions.Center,
            TextColor = Color.FromArgb("#1D4ED8"),
        };

        var subtitleLabel = new Label
        {
            Text = "1-на-1 чат для ПК і Android",
            FontSize = 14,
            HorizontalOptions = LayoutOptions.Center,
            TextColor = Color.FromArgb("#64748B"),
            Margin = new Thickness(0, 0, 0, 12),
        };

        var nickEntry = BuildEntry("Ваш нік (наприклад, Alice)");
        nickEntry.SetBinding(Entry.TextProperty, nameof(ConnectViewModel.Nick));
        nickEntry.SetBinding(IsEnabledProperty, nameof(ConnectViewModel.IsNotBusy));

        var modeGrid = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Star),
            },
            ColumnSpacing = 8,
        };
        modeGrid.Add(_relayTabButton, 0);
        modeGrid.Add(_directTabButton, 1);

        // Relay fields
        var relayUrlEntry = BuildEntry("wss://your-relay.example.com");
        relayUrlEntry.Keyboard = Keyboard.Url;
        relayUrlEntry.SetBinding(Entry.TextProperty, nameof(ConnectViewModel.RelayUrl));
        relayUrlEntry.SetBinding(IsEnabledProperty, nameof(ConnectViewModel.IsNotBusy));

        var roomEntry = BuildEntry("Назва кімнати (зберігається)");
        roomEntry.SetBinding(Entry.TextProperty, nameof(ConnectViewModel.RoomName));
        roomEntry.SetBinding(IsEnabledProperty, nameof(ConnectViewModel.IsNotBusy));

        var passwordEntry = BuildEntry("Пароль кімнати (вводиться щоразу)");
        passwordEntry.IsPassword = true;
        passwordEntry.SetBinding(Entry.TextProperty, nameof(ConnectViewModel.RoomPassword));
        passwordEntry.SetBinding(IsEnabledProperty, nameof(ConnectViewModel.IsNotBusy));
        passwordEntry.ReturnType = ReturnType.Go;
        passwordEntry.SetBinding(Entry.ReturnCommandProperty, nameof(ConnectViewModel.ConnectCommand));

        var relayNote = new Label
        {
            Text = "Пароль не зберігається на пристрої і не передається на сервер у відкритому вигляді.",
            FontSize = 12,
            TextColor = Color.FromArgb("#64748B"),
        };

        var relaySection = new VerticalStackLayout
        {
            Spacing = 10,
            Children =
            {
                BuildFieldLabel("Relay-сервер (wss://)"),
                relayUrlEntry,
                BuildFieldLabel("Назва кімнати"),
                roomEntry,
                BuildFieldLabel("Пароль кімнати"),
                passwordEntry,
                relayNote,
            },
        };
        relaySection.SetBinding(IsVisibleProperty, nameof(ConnectViewModel.UseRelay));

        // Direct TCP fields
        var directRoleGrid = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Star),
            },
            ColumnSpacing = 8,
        };
        directRoleGrid.Add(_hostModeButton, 0);
        directRoleGrid.Add(_clientModeButton, 1);

        var directHostEntry = BuildEntry("127.0.0.1 або IP хоста");
        directHostEntry.SetBinding(Entry.TextProperty, nameof(ConnectViewModel.DirectHost));
        directHostEntry.SetBinding(IsEnabledProperty, nameof(ConnectViewModel.IsNotBusy));

        var directPortEntry = BuildEntry("5050");
        directPortEntry.Keyboard = Keyboard.Numeric;
        directPortEntry.SetBinding(Entry.TextProperty, nameof(ConnectViewModel.DirectPortText));
        directPortEntry.SetBinding(IsEnabledProperty, nameof(ConnectViewModel.IsNotBusy));

        var lanHintLabel = new Label
        {
            FontSize = 12,
            TextColor = Color.FromArgb("#64748B"),
        };
        lanHintLabel.SetBinding(Label.TextProperty, nameof(ConnectViewModel.LanHint));
        lanHintLabel.SetBinding(IsVisibleProperty, nameof(ConnectViewModel.HasLanHint));

        var directSection = new VerticalStackLayout
        {
            Spacing = 10,
            Children =
            {
                directRoleGrid,
                BuildFieldLabel("IP-адреса / хост"),
                directHostEntry,
                BuildFieldLabel("Порт"),
                directPortEntry,
                lanHintLabel,
            },
        };
        directSection.SetBinding(IsVisibleProperty, nameof(ConnectViewModel.UseDirect));

        var errorLabel = new Label
        {
            TextColor = Color.FromArgb("#DC2626"),
            FontSize = 13,
            HorizontalTextAlignment = TextAlignment.Center,
        };
        errorLabel.SetBinding(Label.TextProperty, nameof(ConnectViewModel.ErrorMessage));
        errorLabel.SetBinding(IsVisibleProperty, nameof(ConnectViewModel.HasError));

        var statusSpinner = new ActivityIndicator
        {
            Color = Color.FromArgb("#2563EB"),
            HorizontalOptions = LayoutOptions.Center,
        };
        statusSpinner.SetBinding(ActivityIndicator.IsRunningProperty, nameof(ConnectViewModel.IsBusy));
        statusSpinner.SetBinding(IsVisibleProperty, nameof(ConnectViewModel.IsBusy));

        var statusLabel = new Label
        {
            FontSize = 13,
            TextColor = Color.FromArgb("#475569"),
            HorizontalTextAlignment = TextAlignment.Center,
        };
        statusLabel.SetBinding(Label.TextProperty, nameof(ConnectViewModel.StatusMessage));
        statusLabel.SetBinding(IsVisibleProperty, nameof(ConnectViewModel.HasStatus));

        var connectButton = new Button
        {
            BackgroundColor = Color.FromArgb("#2563EB"),
            TextColor = Colors.White,
            FontAttributes = FontAttributes.Bold,
            HeightRequest = 48,
            CornerRadius = 12,
        };
        connectButton.SetBinding(Button.TextProperty, nameof(ConnectViewModel.PrimaryButtonText));
        connectButton.SetBinding(Button.CommandProperty, nameof(ConnectViewModel.ConnectCommand));
        connectButton.SetBinding(IsVisibleProperty, nameof(ConnectViewModel.IsNotBusy));

        var cancelButton = new Button
        {
            Text = "Скасувати",
            BackgroundColor = Color.FromArgb("#E2E8F0"),
            TextColor = Color.FromArgb("#0F172A"),
            HeightRequest = 44,
            CornerRadius = 12,
        };
        cancelButton.SetBinding(Button.CommandProperty, nameof(ConnectViewModel.CancelCommand));
        cancelButton.SetBinding(IsVisibleProperty, nameof(ConnectViewModel.IsBusy));

        var card = new Border
        {
            StrokeThickness = 1,
            Stroke = Color.FromArgb("#CBD5E1"),
            BackgroundColor = Application.Current?.RequestedTheme == AppTheme.Dark
                ? Color.FromArgb("#18181B")
                : Colors.White,
            StrokeShape = new RoundRectangle { CornerRadius = 16 },
            Padding = new Thickness(20),
            MaximumWidthRequest = 460,
            HorizontalOptions = LayoutOptions.Fill,
            Content = new VerticalStackLayout
            {
                Spacing = 12,
                Children =
                {
                    titleLabel,
                    subtitleLabel,
                    BuildFieldLabel("Нікнейм"),
                    nickEntry,
                    modeGrid,
                    relaySection,
                    directSection,
                    errorLabel,
                    statusSpinner,
                    statusLabel,
                    connectButton,
                    cancelButton,
                },
            },
        };

        Content = new ScrollView
        {
            Content = new Grid
            {
                Padding = new Thickness(20, 32),
                VerticalOptions = LayoutOptions.Center,
                HorizontalOptions = LayoutOptions.Fill,
                Children = { card },
            },
        };

        _vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(ConnectViewModel.UseRelay) or nameof(ConnectViewModel.DirectIsHost))
            {
                UpdateSegmentStyles();
            }
        };
        UpdateSegmentStyles();
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        _vm.ClearPassword();
    }

    private async Task OpenChatAsync(ChatLaunchArgs args)
    {
        var chatPage = new ChatPage(args);
        await Navigation.PushAsync(chatPage);
    }

    private void UpdateSegmentStyles()
    {
        StyleSegment(_relayTabButton, _vm.UseRelay);
        StyleSegment(_directTabButton, !_vm.UseRelay);
        StyleSegment(_hostModeButton, _vm.DirectIsHost);
        StyleSegment(_clientModeButton, !_vm.DirectIsHost);
    }

    private static void StyleSegment(Button button, bool selected)
    {
        button.BackgroundColor = selected ? Color.FromArgb("#1D4ED8") : Color.FromArgb("#E2E8F0");
        button.TextColor = selected ? Colors.White : Color.FromArgb("#1E293B");
    }

    private static Button BuildSegmentButton(string text, Command command)
    {
        return new Button
        {
            Text = text,
            Command = command,
            FontSize = 13,
            HeightRequest = 40,
            CornerRadius = 10,
            Padding = new Thickness(8, 0),
        };
    }

    private static Label BuildFieldLabel(string text)
    {
        return new Label
        {
            Text = text,
            FontSize = 13,
            FontAttributes = FontAttributes.Bold,
            TextColor = Color.FromArgb("#475569"),
            Margin = new Thickness(0, 2, 0, -6),
        };
    }

    private static Entry BuildEntry(string placeholder)
    {
        return new Entry
        {
            Placeholder = placeholder,
            HeightRequest = 44,
            ClearButtonVisibility = ClearButtonVisibility.WhileEditing,
        };
    }
}
