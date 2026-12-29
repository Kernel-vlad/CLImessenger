using System.Collections.ObjectModel;
using CliMessenger.Maui.Services;
using CliMessenger.V2;

namespace CliMessenger.Maui.Views;

public sealed class NewChatPage : ContentPage
{
    private readonly V2ClientSession _session;
    private readonly Entry _searchEntry;
    private readonly Label _statusLabel;
    private readonly ObservableCollection<UserDto> _results = new();

    public NewChatPage(V2ClientSession session)
    {
        _session = session;
        Title = "Новий чат";
        NavigationPage.SetHasNavigationBar(this, true);

        _searchEntry = new Entry
        {
            Placeholder = "Пошук за @username або ім'ям",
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
            Padding = new Thickness(16, 0),
        };
        searchButton.Clicked += async (_, _) => await SearchAsync();

        var searchBar = new Grid
        {
            ColumnSpacing = 8,
            ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) },
        };
        searchBar.Add(_searchEntry, 0);
        searchBar.Add(searchButton, 1);

        _statusLabel = new Label
        {
            Text = "Введіть мінімум 1 символ для пошуку.",
            FontSize = 13,
            TextColor = Color.FromArgb("#64748B"),
        };

        var listView = new CollectionView
        {
            ItemsSource = _results,
            SelectionMode = SelectionMode.None,
            ItemTemplate = new DataTemplate(() =>
            {
                var nameLabel = new Label { FontSize = 16, FontAttributes = FontAttributes.Bold };
                nameLabel.SetBinding(Label.TextProperty, nameof(UserDto.DisplayName));

                var usernameLabel = new Label { FontSize = 13, TextColor = Color.FromArgb("#64748B") };
                usernameLabel.SetBinding(Label.TextProperty, new Binding(nameof(UserDto.Username), stringFormat: "@{0}"));

                var row = new VerticalStackLayout
                {
                    Padding = new Thickness(12, 10),
                    Spacing = 2,
                    Children = { nameLabel, usernameLabel },
                };

                var tap = new TapGestureRecognizer();
                tap.Tapped += async (sender, _) =>
                {
                    if (sender is BindableObject bo && bo.BindingContext is UserDto user)
                    {
                        await StartDirectChatAsync(user);
                    }
                };
                row.GestureRecognizers.Add(tap);
                return row;
            }),
        };

        Content = new Grid
        {
            MaximumWidthRequest = 600,
            HorizontalOptions = LayoutOptions.Fill,
            Padding = new Thickness(16),
            RowSpacing = 12,
            RowDefinitions =
            {
                new RowDefinition(GridLength.Auto),
                new RowDefinition(GridLength.Auto),
                new RowDefinition(GridLength.Star),
            },
            Children = { searchBar },
        };
        ((Grid)Content).Add(_statusLabel, 0, 1);
        ((Grid)Content).Add(listView, 0, 2);
    }

    private async Task SearchAsync()
    {
        string query = _searchEntry.Text?.Trim() ?? string.Empty;
        if (query.Length == 0)
        {
            return;
        }

        _statusLabel.Text = "Пошук...";
        try
        {
            List<UserDto> users = await _session.Api.SearchUsersAsync(query);
            _results.Clear();
            foreach (UserDto u in users)
            {
                _results.Add(u);
            }

            _statusLabel.Text = users.Count == 0
                ? "Нікого не знайдено."
                : $"Знайдено: {users.Count}. Натисни, щоб почати чат.";
        }
        catch (Exception ex)
        {
            _statusLabel.Text = $"Помилка: {ex.Message}";
        }
    }

    private async Task StartDirectChatAsync(UserDto target)
    {
        try
        {
            ConversationDto dto = await _session.Api.CreateOrOpenDirectAsync(target.Id);
            var chatPage = new ChatPage(_session, dto);
            Navigation.InsertPageBefore(chatPage, this);
            await Navigation.PopAsync();
        }
        catch (Exception ex)
        {
            _statusLabel.Text = $"Помилка: {ex.Message}";
        }
    }
}
