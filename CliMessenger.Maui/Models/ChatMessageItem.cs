using CliMessenger.Maui.ViewModels;

namespace CliMessenger.Maui.Models;

public enum ChatItemKind
{
    Incoming,
    Outgoing,
    System,
}

public sealed class ChatMessageItem : ObservableBase
{
    private long _messageId;
    private string _metaText;

    public ChatMessageItem(
        ChatItemKind kind,
        string text,
        string metaText,
        string? senderName = null,
        string? clientMessageId = null,
        long messageId = 0)
    {
        Kind = kind;
        Text = text;
        _metaText = metaText;
        SenderName = senderName ?? string.Empty;
        ClientMessageId = clientMessageId ?? string.Empty;
        _messageId = messageId;
    }

    public ChatItemKind Kind { get; }
    public string Text { get; }
    public string SenderName { get; }
    public string ClientMessageId { get; }

    public long MessageId
    {
        get => _messageId;
        set => SetProperty(ref _messageId, value);
    }

    public string MetaText
    {
        get => _metaText;
        set
        {
            if (SetProperty(ref _metaText, value))
            {
                OnPropertyChanged(nameof(HasMeta));
            }
        }
    }

    public bool IsSystem => Kind == ChatItemKind.System;
    public bool IsBubble => Kind != ChatItemKind.System;
    public bool HasSenderName => Kind == ChatItemKind.Incoming && !string.IsNullOrEmpty(SenderName);
    public bool HasMeta => !string.IsNullOrEmpty(MetaText);

    public LayoutOptions BubbleAlignment => Kind switch
    {
        ChatItemKind.Outgoing => LayoutOptions.End,
        ChatItemKind.Incoming => LayoutOptions.Start,
        _ => LayoutOptions.Center,
    };

    public Color BubbleBackground => Kind switch
    {
        ChatItemKind.Outgoing => Color.FromArgb("#2563EB"),
        ChatItemKind.Incoming => Application.Current?.RequestedTheme == AppTheme.Dark
            ? Color.FromArgb("#27272A")
            : Color.FromArgb("#F1F5F9"),
        _ => Colors.Transparent,
    };

    public Color BubbleTextColor => Kind switch
    {
        ChatItemKind.Outgoing => Colors.White,
        ChatItemKind.Incoming => Application.Current?.RequestedTheme == AppTheme.Dark
            ? Color.FromArgb("#F4F4F5")
            : Color.FromArgb("#0F172A"),
        _ => Color.FromArgb("#64748B"),
    };

    public Color SenderNameColor => Color.FromArgb("#2563EB");

    public Color MetaTextColor => Kind switch
    {
        ChatItemKind.Outgoing => Color.FromArgb("#DBEAFE"),
        _ => Color.FromArgb("#64748B"),
    };
}
