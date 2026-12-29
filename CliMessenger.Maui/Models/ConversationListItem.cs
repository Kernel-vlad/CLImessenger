using CliMessenger.Maui.ViewModels;
using CliMessenger.V2;

namespace CliMessenger.Maui.Models;

public sealed class ConversationListItem : ObservableBase
{
    private string _title;
    private string _lastMessagePreview;
    private string _timeText;
    private int _unreadCount;
    private bool _isPeerOnline;

    public ConversationListItem(ConversationDto dto, Guid currentUserId)
    {
        Id = dto.Id;
        Type = dto.Type;
        _title = dto.Title;
        MemberCount = dto.MemberCount;
        Dto = dto;
        _unreadCount = dto.UnreadCount;
        _isPeerOnline = Type == ConversationTypes.Direct
            && dto.Members.Any(m => m.UserId != currentUserId && m.IsOnline);
        (_lastMessagePreview, _timeText) = FormatPreview(dto, currentUserId);
    }

    public Guid Id { get; }
    public string Type { get; }
    public int MemberCount { get; private set; }
    public ConversationDto Dto { get; private set; }
    public bool IsGroup => Type == ConversationTypes.Group;

    public string AvatarLetter => string.IsNullOrWhiteSpace(_title) ? "?" : _title.Trim()[..1].ToUpperInvariant();
    public Color AvatarColor => IsGroup ? Color.FromArgb("#059669") : Color.FromArgb("#2563EB");

    public string Title
    {
        get => _title;
        private set
        {
            if (SetProperty(ref _title, value))
            {
                OnPropertyChanged(nameof(AvatarLetter));
            }
        }
    }

    public string LastMessagePreview
    {
        get => _lastMessagePreview;
        private set => SetProperty(ref _lastMessagePreview, value);
    }

    public string TimeText
    {
        get => _timeText;
        private set => SetProperty(ref _timeText, value);
    }

    public int UnreadCount
    {
        get => _unreadCount;
        set
        {
            if (SetProperty(ref _unreadCount, Math.Max(0, value)))
            {
                OnPropertyChanged(nameof(HasUnread));
                OnPropertyChanged(nameof(UnreadBadgeText));
            }
        }
    }

    public bool HasUnread => _unreadCount > 0;
    public string UnreadBadgeText => _unreadCount > 99 ? "99+" : _unreadCount.ToString();

    public bool IsPeerOnline
    {
        get => _isPeerOnline;
        set => SetProperty(ref _isPeerOnline, value);
    }

    public void UpdateFromDto(ConversationDto dto, Guid currentUserId)
    {
        Dto = dto;
        MemberCount = dto.MemberCount;
        Title = dto.Title;
        UnreadCount = dto.UnreadCount;
        IsPeerOnline = Type == ConversationTypes.Direct
            && dto.Members.Any(m => m.UserId != currentUserId && m.IsOnline);
        (string preview, string time) = FormatPreview(dto, currentUserId);
        LastMessagePreview = preview;
        TimeText = time;
    }

    public void ApplyIncomingMessage(MessageDto msg, Guid currentUserId, bool incrementUnread)
    {
        string sender = msg.SenderUserId == currentUserId ? "Ви" : msg.SenderDisplayName;
        LastMessagePreview = IsGroup || msg.SenderUserId == currentUserId
            ? $"{sender}: {msg.Text}"
            : msg.Text;
        TimeText = FormatTimestamp(msg.CreatedAtUtc);
        if (incrementUnread)
        {
            UnreadCount++;
        }
    }

    private static (string Preview, string Time) FormatPreview(ConversationDto dto, Guid currentUserId)
    {
        if (dto.LastMessage is null)
        {
            string fallback = dto.Type == ConversationTypes.Group
                ? $"{dto.MemberCount} учасників"
                : "Ще немає повідомлень";
            return (fallback, FormatTimestamp(dto.CreatedAtUtc));
        }

        string sender = dto.LastMessage.SenderUserId == currentUserId ? "Ви" : dto.LastMessage.SenderDisplayName;
        string preview = dto.Type == ConversationTypes.Group || dto.LastMessage.SenderUserId == currentUserId
            ? $"{sender}: {dto.LastMessage.Text}"
            : dto.LastMessage.Text;
        return (preview, FormatTimestamp(dto.LastMessage.CreatedAtUtc));
    }

    private static string FormatTimestamp(DateTimeOffset timestamp)
    {
        DateTimeOffset local = timestamp.ToLocalTime();
        return local.Date == DateTimeOffset.Now.Date
            ? local.ToString("HH:mm")
            : local.ToString("dd.MM");
    }
}
