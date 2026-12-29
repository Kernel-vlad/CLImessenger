using System.Net;
using CliMessenger.Maui.Services;
using CliMessenger.V2;
using Microsoft.Maui.Controls.Shapes;

namespace CliMessenger.Maui.Views;

public sealed class AuthPage : ContentPage
{
    private readonly Entry _serverEntry;
    private readonly Entry _usernameEntry;
    private readonly Entry _displayNameEntry;
    private readonly Label _displayNameLabel;
    private readonly Entry _passwordEntry;
    private readonly Button _loginTab;
    private readonly Button _registerTab;
    private readonly Button _submitButton;
    private readonly ActivityIndicator _spinner;
    private readonly Label _statusLabel;
    private readonly Label _errorLabel;

    private bool _isRegisterMode;
    private bool _isBusy;
    private bool _autoLoginAttempted;

    public AuthPage()
    {
        Title = "CLImessenger";
        NavigationPage.SetHasNavigationBar(this, false);

        _loginTab = BuildSegmentButton("Вхід", () => SetMode(false));
        _registerTab = BuildSegmentButton("Реєстрація", () => SetMode(true));

        _serverEntry = BuildEntry("https://climessenger.onrender.com");
        _serverEntry.Keyboard = Keyboard.Url;
        _serverEntry.Text = AppSettings.ServerUrl;

        _usernameEntry = BuildEntry("username (латиницею, наприклад alice)");
        _usernameEntry.Text = AppSettings.LastUsername;

        _displayNameLabel = BuildFieldLabel("Ім'я (як бачитимуть інші)");
        _displayNameEntry = BuildEntry("Наприклад, Аліса");

        _passwordEntry = BuildEntry("Пароль (мін. 6 символів)");
        _passwordEntry.IsPassword = true;
        _passwordEntry.ReturnType = ReturnType.Go;
        _passwordEntry.Completed += async (_, _) => await SubmitAsync();

        _errorLabel = new Label
        {
            TextColor = Color.FromArgb("#DC2626"),
            FontSize = 13,
            HorizontalTextAlignment = TextAlignment.Center,
            IsVisible = false,
        };

        _spinner = new ActivityIndicator
        {
            Color = Color.FromArgb("#2563EB"),
            HorizontalOptions = LayoutOptions.Center,
            IsVisible = false,
        };

        _statusLabel = new Label
        {
            FontSize = 13,
            TextColor = Color.FromArgb("#64748B"),
            HorizontalTextAlignment = TextAlignment.Center,
            IsVisible = false,
        };

        _submitButton = new Button
        {
            Text = "Увійти",
            BackgroundColor = Color.FromArgb("#2563EB"),
            TextColor = Colors.White,
            FontAttributes = FontAttributes.Bold,
            HeightRequest = 48,
            CornerRadius = 12,
        };
        _submitButton.Clicked += async (_, _) => await SubmitAsync();

        var modeGrid = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Star),
            },
            ColumnSpacing = 8,
        };
        modeGrid.Add(_loginTab, 0);
        modeGrid.Add(_registerTab, 1);

        var card = new Border
        {
            StrokeThickness = 1,
            Stroke = Color.FromArgb("#CBD5E1"),
            BackgroundColor = Application.Current?.RequestedTheme == AppTheme.Dark
                ? Color.FromArgb("#18181B")
                : Colors.White,
            StrokeShape = new RoundRectangle { CornerRadius = 16 },
            Padding = new Thickness(20),
            MaximumWidthRequest = 440,
            HorizontalOptions = LayoutOptions.Fill,
            Content = new VerticalStackLayout
            {
                Spacing = 12,
                Children =
                {
                    new Label
                    {
                        Text = "CLImessenger",
                        FontSize = 30,
                        FontAttributes = FontAttributes.Bold,
                        HorizontalOptions = LayoutOptions.Center,
                        TextColor = Color.FromArgb("#1D4ED8"),
                    },
                    new Label
                    {
                        Text = "Особисті та групові чати · ПК і Android",
                        FontSize = 13,
                        HorizontalOptions = LayoutOptions.Center,
                        TextColor = Color.FromArgb("#64748B"),
                        Margin = new Thickness(0, 0, 0, 8),
                    },
                    modeGrid,
                    BuildFieldLabel("Сервер"),
                    _serverEntry,
                    BuildFieldLabel("Username"),
                    _usernameEntry,
                    _displayNameLabel,
                    _displayNameEntry,
                    BuildFieldLabel("Пароль"),
                    _passwordEntry,
                    _errorLabel,
                    _spinner,
                    _statusLabel,
                    _submitButton,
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

        SetMode(false);
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (_autoLoginAttempted)
        {
            return;
        }

        _autoLoginAttempted = true;
        await TryAutoLoginAsync();
    }

    private void SetMode(bool registerMode)
    {
        _isRegisterMode = registerMode;
        _displayNameLabel.IsVisible = registerMode;
        _displayNameEntry.IsVisible = registerMode;
        _submitButton.Text = registerMode ? "Створити акаунт" : "Увійти";
        _errorLabel.IsVisible = false;

        _loginTab.BackgroundColor = !registerMode ? Color.FromArgb("#1D4ED8") : Color.FromArgb("#E2E8F0");
        _loginTab.TextColor = !registerMode ? Colors.White : Color.FromArgb("#1E293B");
        _registerTab.BackgroundColor = registerMode ? Color.FromArgb("#1D4ED8") : Color.FromArgb("#E2E8F0");
        _registerTab.TextColor = registerMode ? Colors.White : Color.FromArgb("#1E293B");
    }

    private async Task TryAutoLoginAsync()
    {
        string? savedToken = await AppSettings.GetAccessTokenAsync();
        if (string.IsNullOrWhiteSpace(savedToken))
        {
            return;
        }

        if (!TryParseServerUri(_serverEntry.Text, out Uri? serverUri, out _))
        {
            return;
        }

        SetBusy(true, "Перевірка збереженої сесії...");
        try
        {
            using var api = new MessengerApiClient(serverUri!);
            api.SetAccessToken(savedToken);
            UserDto me = await api.GetMeAsync();
            await EnterAppAsync(serverUri!, me, savedToken);
        }
        catch (ApiException ex) when (ex.StatusCode == HttpStatusCode.Unauthorized)
        {
            AppSettings.ClearAccessToken();
            ShowStatus(string.Empty);
        }
        catch (Exception ex)
        {
            ShowError($"Не вдалося відновити сесію: {ex.Message}");
        }
        finally
        {
            SetBusy(false);
        }
    }

    private async Task SubmitAsync()
    {
        if (_isBusy)
        {
            return;
        }

        ShowError(string.Empty);

        if (!TryParseServerUri(_serverEntry.Text, out Uri? serverUri, out string urlError))
        {
            ShowError(urlError);
            return;
        }

        if (!V2Validators.TryNormalizeUsername(_usernameEntry.Text, out string username, out string userError))
        {
            ShowError(userError);
            return;
        }

        string password = _passwordEntry.Text ?? string.Empty;
        if (!V2Validators.IsValidPassword(password, out string passError))
        {
            ShowError(passError);
            return;
        }

        string displayName = string.Empty;
        if (_isRegisterMode)
        {
            if (!V2Validators.TryNormalizeDisplayName(_displayNameEntry.Text, out displayName, out string nameError))
            {
                ShowError(nameError);
                return;
            }
        }

        AppSettings.ServerUrl = serverUri!.ToString().TrimEnd('/');
        AppSettings.LastUsername = username;

        string deviceName = DeviceInfo.Current.Platform == DevicePlatform.Android ? "Android" : "Windows";
        SetBusy(true, _isRegisterMode
            ? "Створення акаунта (якщо сервер спав — до 30 с)..."
            : "Вхід (якщо сервер спав — до 30 с)...");

        try
        {
            using var api = new MessengerApiClient(serverUri);
            AuthResponse response = _isRegisterMode
                ? await api.RegisterAsync(new RegisterRequest(username, displayName, password, deviceName))
                : await api.LoginAsync(new LoginRequest(username, password, deviceName));

            await AppSettings.SetAccessTokenAsync(response.AccessToken);
            _passwordEntry.Text = string.Empty;
            await EnterAppAsync(serverUri, response.User, response.AccessToken);
        }
        catch (ApiException ex)
        {
            ShowError(ex.Message);
        }
        catch (Exception ex)
        {
            ShowError($"Помилка підключення: {ex.Message}");
        }
        finally
        {
            SetBusy(false);
        }
    }

    private async Task EnterAppAsync(Uri serverUri, UserDto user, string accessToken)
    {
        var session = new V2ClientSession(serverUri, user, accessToken);
        _ = session.StartSocketAsync();

        var chatsPage = new ChatsPage(session);
        Navigation.InsertPageBefore(chatsPage, this);
        await Navigation.PopAsync();
    }

    private void SetBusy(bool busy, string status = "")
    {
        _isBusy = busy;
        _submitButton.IsEnabled = !busy;
        _loginTab.IsEnabled = !busy;
        _registerTab.IsEnabled = !busy;
        _spinner.IsRunning = busy;
        _spinner.IsVisible = busy;
        ShowStatus(status);
    }

    private void ShowStatus(string text)
    {
        _statusLabel.Text = text;
        _statusLabel.IsVisible = !string.IsNullOrWhiteSpace(text);
    }

    private void ShowError(string text)
    {
        _errorLabel.Text = text;
        _errorLabel.IsVisible = !string.IsNullOrWhiteSpace(text);
    }

    private static bool TryParseServerUri(string? raw, out Uri? uri, out string error)
    {
        uri = null;
        if (string.IsNullOrWhiteSpace(raw))
        {
            error = "Вкажіть адресу сервера.";
            return false;
        }

        string trimmed = raw.Trim();
        if (!trimmed.Contains("://", StringComparison.Ordinal))
        {
            trimmed = "https://" + trimmed;
        }

        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out Uri? parsed))
        {
            error = $"Невірний URL сервера: '{trimmed}'.";
            return false;
        }

        try
        {
            uri = MessengerApiClient.NormalizeHttpBaseUri(parsed);
            error = string.Empty;
            return true;
        }
        catch (ArgumentException ex)
        {
            error = ex.Message;
            return false;
        }
    }

    private static Button BuildSegmentButton(string text, Action onClick)
    {
        var btn = new Button
        {
            Text = text,
            FontSize = 13,
            HeightRequest = 40,
            CornerRadius = 10,
        };
        btn.Clicked += (_, _) => onClick();
        return btn;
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
