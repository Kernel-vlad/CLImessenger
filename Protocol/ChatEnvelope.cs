namespace CliMessenger.Protocol;

public sealed class ChatEnvelope
{
    public string Type { get; set; } = string.Empty;
    public int? ProtocolVersion { get; set; }
    public string? Id { get; set; }
    public string? From { get; set; }
    public string? Text { get; set; }
    public DateTimeOffset? TimestampUtc { get; set; }
    public bool? IsTyping { get; set; }
    public string? Status { get; set; }
    public string? Error { get; set; }
}
