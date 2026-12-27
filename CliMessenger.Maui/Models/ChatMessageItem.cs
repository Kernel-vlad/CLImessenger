namespace CliMessenger.Maui.Models;

public enum ChatItemKind
{
    Incoming,
    Outgoing,
    System,
}

public sealed class ChatMessageItem
{
    public ChatMessageItem(ChatItemKind kind, string text, string metaText)
    {
        Kind = kind;
        Text = text;
        MetaText = metaText;
    }

    public ChatItemKind Kind { get; }
    public string Text { get; }
    public string MetaText { get; }

    public bool IsSystem => Kind == ChatItemKind.System;
    public bool IsBubble => Kind != ChatItemKind.System;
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

    public Color MetaTextColor => Kind switch
    {
        ChatItemKind.Outgoing => Color.FromArgb("#DBEAFE"),
        _ => Color.FromArgb("#64748B"),
    };
}
