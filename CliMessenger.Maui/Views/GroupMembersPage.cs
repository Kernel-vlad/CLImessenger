using System.Collections.ObjectModel;
using CliMessenger.Maui.Services;
using CliMessenger.V2;

namespace CliMessenger.Maui.Views;

public sealed class GroupMembersPage : ContentPage
{
    private readonly V2ClientSession _session;
    private readonly ConversationDto _conversation;
    private readonly ObservableCollection<ConversationMemberDto> _members = new();
    private readonly ObservableCollection<UserDto> _searchResults = new();
    private readonly Entry _addEntry;
    private readonly Label _statusLabel;
    private bool _canManage;

    public GroupMembersPage(V2ClientSession session, ConversationDto conversation)
    {
        _session = session;
        _conversation = conversation;
        Title = $"Учасники: {conversation.Title}";
        NavigationPage.SetHasNavigationBar(this, true);

        _addEntry = new Entry
        {
            Placeholder = "Додати за @username",
            HeightRequest = 42,
            ReturnType = ReturnType.Search,
        };
        _addEntry.Completed += async (_, _) => await SearchToAddAsync();

        var searchButton = new Button
        {
            Text = "Знайти",
            BackgroundColor = Color.FromArgb("#2563EB"),
            TextColor = Colors.White,
            HeightRequest = 42,
            CornerRadius = 10,
            Padding = new Thickness(12, 0),
        };
        searchButton.Clicked += async (_, _) => await SearchToAddAsync();

        var addRow = new Grid
        {
            ColumnSpacing = 8,
            ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) },
        };
        addRow.Add(_addEntry, 0);
        addRow.Add(searchButton, 1);

        _statusLabel = new Label
        {
            FontSize = 13,
            TextColor = Color.FromArgb("#64748B"),
            IsVisible = false,
        };

        var membersView = new CollectionView
        {
            ItemsSource = _members,
            SelectionMode = SelectionMode.None,
            ItemTemplate = new DataTemplate(() =>
            {
                var nameLabel = new Label { FontSize = 15, FontAttributes = FontAttributes.Bold };
                nameLabel.SetBinding(Label.TextProperty, nameof(ConversationMemberDto.DisplayName));
                var metaLabel = new Label { FontSize = 12, TextColor = Color.FromArgb("#64748B") };
                metaLabel.SetBinding(Label.TextProperty, new Binding(nameof(ConversationMemberDto.Username), stringFormat: "@{0}"));
                var roleLabel = new Label
                {
                    FontSize = 11,
                    TextColor = Color.FromArgb("#059669"),
                    VerticalOptions = LayoutOptions.Center,
                };
                roleLabel.SetBinding(Label.TextProperty, nameof(ConversationMemberDto.Role));

                var row = new Grid
                {
                    Padding = new Thickness(10, 8),
                    ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) },
                };
                row.Add(new VerticalStackLayout { Spacing = 2, Children = { nameLabel, metaLabel } }, 0);
                row.Add(roleLabel, 1);
                return row;
            }),
        };

        var searchResultsView = new CollectionView
        {
            ItemsSource = _searchResults,
            SelectionMode = SelectionMode.None,
            HeightRequest = 140,
            IsVisible = false,
            ItemTemplate = new DataTemplate(() =>
            {
                var nameLabel = new Label { FontSize = 14, FontAttributes = FontAttributes.Bold };
                nameLabel.SetBinding(Label.TextProperty, nameof(UserDto.DisplayName));
                var userLabel = new Label { FontSize = 12, TextColor = Color.FromArgb("#64748B") };
                userLabel.SetBinding(Label.TextProperty, new Binding(nameof(UserDto.Username), stringFormat: "Натисни, щоб додати @{0}"));

                var row = new VerticalStackLayout { Padding = new Thickness(10, 6), Children = { nameLabel, userLabel } };
                var tap = new TapGestureRecognizer();
                tap.Tapped += async (sender, _) =>
                {
                    if (sender is BindableObject bo && bo.BindingContext is UserDto user)
                    {
                        await AddMemberAsync(user);
                    }
                };
                row.GestureRecognizers.Add(tap);
                return row;
            }),
        };
        _searchResults.CollectionChanged += (_, _) => searchResultsView.IsVisible = _searchResults.Count > 0;

        var leaveButton = new Button
        {
            Text = "Вийти з групи",
            BackgroundColor = Color.FromArgb("#DC2626"),
            TextColor = Colors.White,
            HeightRequest = 44,
            CornerRadius = 10,
        };
        leaveButton.Clicked += async (_, _) => await LeaveGroupAsync();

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
                new RowDefinition(GridLength.Star),
                new RowDefinition(GridLength.Auto),
            },
        };
        root.Add(addRow, 0, 0);
        root.Add(_statusLabel, 0, 1);
        root.Add(searchResultsView, 0, 2);
        root.Add(membersView, 0, 3);
        root.Add(leaveButton, 0, 4);
        Content = root;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await LoadMembersAsync();
    }

    private async Task LoadMembersAsync()
    {
        try
        {
            List<ConversationMemberDto> members = await _session.Api.GetMembersAsync(_conversation.Id);
            _members.Clear();
            foreach (ConversationMemberDto m in members)
            {
                _members.Add(m);
            }

            ConversationMemberDto? me = members.FirstOrDefault(m => m.UserId == _session.CurrentUser.Id);
            _canManage = me?.Role is MemberRoles.Owner or MemberRoles.Admin;
            _addEntry.IsEnabled = _canManage;
        }
        catch (Exception ex)
        {
            ShowStatus($"Помилка: {ex.Message}");
        }
    }

    private async Task SearchToAddAsync()
    {
        if (!_canManage)
        {
            ShowStatus("Лише власник або адмін може додавати учасників.");
            return;
        }

        string query = _addEntry.Text?.Trim() ?? string.Empty;
        if (query.Length == 0)
        {
            return;
        }

        try
        {
            List<UserDto> found = await _session.Api.SearchUsersAsync(query);
            _searchResults.Clear();
            foreach (UserDto u in found.Where(u => _members.All(m => m.UserId != u.Id)))
            {
                _searchResults.Add(u);
            }

            ShowStatus(_searchResults.Count == 0 ? "Нових користувачів не знайдено." : string.Empty);
        }
        catch (Exception ex)
        {
            ShowStatus($"Помилка: {ex.Message}");
        }
    }

    private async Task AddMemberAsync(UserDto user)
    {
        try
        {
            await _session.Api.AddMemberAsync(_conversation.Id, user.Id);
            _searchResults.Clear();
            _addEntry.Text = string.Empty;
            ShowStatus($"Додано @{user.Username}.");
            await LoadMembersAsync();
        }
        catch (Exception ex)
        {
            ShowStatus($"Помилка: {ex.Message}");
        }
    }

    private async Task LeaveGroupAsync()
    {
        bool confirm = await DisplayAlertAsync("Вихід із групи", $"Точно вийти з «{_conversation.Title}»?", "Вийти", "Скасувати");
        if (!confirm)
        {
            return;
        }

        try
        {
            await _session.Api.RemoveMemberAsync(_conversation.Id, _session.CurrentUser.Id);
            await Navigation.PopToRootAsync();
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
