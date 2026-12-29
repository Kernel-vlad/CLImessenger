using System.Collections.ObjectModel;
using CliMessenger.Maui.Services;
using CliMessenger.V2;

namespace CliMessenger.Maui.Views;

public sealed class CreateGroupPage : ContentPage
{
    private readonly V2ClientSession _session;
    private readonly Entry _titleEntry;
    private readonly Entry _searchEntry;
    private readonly Label _selectedLabel;
    private readonly Label _statusLabel;
    private readonly ObservableCollection<UserDto> _searchResults = new();
    private readonly List<UserDto> _selectedUsers = new();

    public CreateGroupPage(V2ClientSession session)
    {
        _session = session;
        Title = "Нова група";
        NavigationPage.SetHasNavigationBar(this, true);

        _titleEntry = new Entry
        {
            Placeholder = "Назва групи (наприклад, Команда)",
            HeightRequest = 44,
        };

        _searchEntry = new Entry
        {
            Placeholder = "Додати учасника (@username)",
            ReturnType = ReturnType.Search,
            HeightRequest = 44,
        };
        _searchEntry.Completed += async (_, _) => await SearchAsync();

        var searchButton = new Button
        {
            Text = "Знайти",
            BackgroundColor = Color.FromArgb("#2563EB"),
            TextColor = Colors.White,
            HeightRequest = 44,
            CornerRadius = 10,
            Padding = new Thickness(14, 0),
        };
        searchButton.Clicked += async (_, _) => await SearchAsync();

        var searchRow = new Grid
        {
            ColumnSpacing = 8,
            ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) },
        };
        searchRow.Add(_searchEntry, 0);
        searchRow.Add(searchButton, 1);

        _selectedLabel = new Label
        {
            Text = "Учасники: (лише ви)",
            FontSize = 13,
            TextColor = Color.FromArgb("#059669"),
        };

        _statusLabel = new Label
        {
            FontSize = 13,
            TextColor = Color.FromArgb("#64748B"),
            IsVisible = false,
        };

        var createButton = new Button
        {
            Text = "Створити групу",
            BackgroundColor = Color.FromArgb("#059669"),
            TextColor = Colors.White,
            FontAttributes = FontAttributes.Bold,
            HeightRequest = 48,
            CornerRadius = 12,
        };
        createButton.Clicked += async (_, _) => await CreateAsync();

        var resultsView = new CollectionView
        {
            ItemsSource = _searchResults,
            SelectionMode = SelectionMode.None,
            ItemTemplate = new DataTemplate(() =>
            {
                var nameLabel = new Label { FontSize = 15, FontAttributes = FontAttributes.Bold };
                nameLabel.SetBinding(Label.TextProperty, nameof(UserDto.DisplayName));
                var userLabel = new Label { FontSize = 12, TextColor = Color.FromArgb("#64748B") };
                userLabel.SetBinding(Label.TextProperty, new Binding(nameof(UserDto.Username), stringFormat: "@{0}"));

                var row = new VerticalStackLayout
                {
                    Padding = new Thickness(10, 8),
                    Spacing = 2,
                    Children = { nameLabel, userLabel },
                };
                var tap = new TapGestureRecognizer();
                tap.Tapped += (sender, _) =>
                {
                    if (sender is BindableObject bo && bo.BindingContext is UserDto user)
                    {
                        ToggleUser(user);
                    }
                };
                row.GestureRecognizers.Add(tap);
                return row;
            }),
        };

        var root = new Grid
        {
            MaximumWidthRequest = 600,
            HorizontalOptions = LayoutOptions.Fill,
            Padding = new Thickness(16),
            RowSpacing = 10,
            RowDefinitions =
            {
                new RowDefinition(GridLength.Auto),
                new RowDefinition(GridLength.Auto),
                new RowDefinition(GridLength.Auto),
                new RowDefinition(GridLength.Auto),
                new RowDefinition(GridLength.Star),
                new RowDefinition(GridLength.Auto),
            },
        };
        root.Add(_titleEntry, 0, 0);
        root.Add(searchRow, 0, 1);
        root.Add(_selectedLabel, 0, 2);
        root.Add(_statusLabel, 0, 3);
        root.Add(resultsView, 0, 4);
        root.Add(createButton, 0, 5);

        Content = root;
    }

    private async Task SearchAsync()
    {
        string query = _searchEntry.Text?.Trim() ?? string.Empty;
        if (query.Length == 0)
        {
            return;
        }

        try
        {
            List<UserDto> users = await _session.Api.SearchUsersAsync(query);
            _searchResults.Clear();
            foreach (UserDto u in users)
            {
                _searchResults.Add(u);
            }

            ShowStatus(users.Count == 0 ? "Нікого не знайдено." : "Натисни на користувача, щоб додати/прибрати.");
        }
        catch (Exception ex)
        {
            ShowStatus($"Помилка: {ex.Message}");
        }
    }

    private void ToggleUser(UserDto user)
    {
        int idx = _selectedUsers.FindIndex(u => u.Id == user.Id);
        if (idx >= 0)
        {
            _selectedUsers.RemoveAt(idx);
        }
        else
        {
            _selectedUsers.Add(user);
        }

        _selectedLabel.Text = _selectedUsers.Count == 0
            ? "Учасники: (лише ви)"
            : "Обрані: " + string.Join(", ", _selectedUsers.Select(u => $"@{u.Username}"));
    }

    private async Task CreateAsync()
    {
        if (!V2Validators.TryNormalizeGroupTitle(_titleEntry.Text, out string title, out string titleError))
        {
            ShowStatus(titleError);
            return;
        }

        try
        {
            var ids = _selectedUsers.Select(u => u.Id).ToList();
            ConversationDto dto = await _session.Api.CreateGroupAsync(title, ids);
            var chatPage = new ChatPage(_session, dto);
            Navigation.InsertPageBefore(chatPage, this);
            await Navigation.PopAsync();
        }
        catch (Exception ex)
        {
            ShowStatus($"Помилка: {ex.Message}");
        }
    }

    private void ShowStatus(string text)
    {
        _statusLabel.Text = text;
        _statusLabel.IsVisible = !string.IsNullOrWhiteSpace(text);
    }
}
