using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using CliMessenger.Protocol;

namespace CliMessenger.Chat;

public sealed record HistoryLoadResult(IReadOnlyList<ChatMessage> Messages, int SkippedLines)
{
    public static HistoryLoadResult Empty { get; } = new(Array.Empty<ChatMessage>(), 0);
}

public sealed class HistoryStore
{
    private static readonly JsonSerializerOptions JsonOptions = CreateJsonOptions();
    private static readonly HistoryJsonContext JsonContext = new(JsonOptions);
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    private readonly object _gate = new();
    private readonly string _dataDirectory;
    private readonly string _filePath;

    public HistoryStore(string? dataDirectory, string localNick)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(localNick);
        _dataDirectory = string.IsNullOrWhiteSpace(dataDirectory)
            ? GetDefaultDataDirectory()
            : Path.GetFullPath(dataDirectory);
        _filePath = Path.Combine(_dataDirectory, $"history-{BuildFileStem(localNick)}.jsonl");
    }

    public string FilePath => _filePath;

    public void Append(ChatMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);
        string line = JsonSerializer.Serialize(message, JsonContext.ChatMessage);

        lock (_gate)
        {
            Directory.CreateDirectory(_dataDirectory);
            File.AppendAllText(_filePath, line + "\n", Utf8NoBom);
        }
    }

    public HistoryLoadResult LoadForPeer(string peerNick, int limit = ProtocolConstants.HistoryLimit)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(peerNick);
        if (limit <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(limit));
        }

        lock (_gate)
        {
            if (!File.Exists(_filePath))
            {
                return HistoryLoadResult.Empty;
            }

            var messages = new List<ChatMessage>();
            int skipped = 0;

            foreach (string line in File.ReadLines(_filePath))
            {
                if (string.IsNullOrWhiteSpace(line))
                {
                    continue;
                }

                ChatMessage? message;
                try
                {
                    message = JsonSerializer.Deserialize(line, JsonContext.ChatMessage);
                }
                catch (JsonException)
                {
                    skipped++;
                    continue;
                }

                if (message is null
                    || message.Text is null
                    || message.From is null
                    || message.Peer is null
                    || message.TimestampUtc == default)
                {
                    skipped++;
                    continue;
                }

                if (!string.Equals(message.Peer, peerNick, StringComparison.Ordinal))
                {
                    continue;
                }

                messages.Add(message);
            }

            if (messages.Count > limit)
            {
                messages = messages.GetRange(messages.Count - limit, limit);
            }

            return new HistoryLoadResult(messages, skipped);
        }
    }

    private static JsonSerializerOptions CreateJsonOptions()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            WriteIndented = false,
        };
        options.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false));
        return options;
    }

    private static string BuildFileStem(string nick)
    {
        var builder = new StringBuilder(48);
        foreach (char c in nick)
        {
            if (char.IsLetterOrDigit(c) || c is '-' or '_')
            {
                builder.Append(c);
            }
            else
            {
                builder.Append('_');
            }

            if (builder.Length >= 40)
            {
                break;
            }
        }

        if (builder.Length == 0)
        {
            builder.Append("user");
        }

        string hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(nick)))[..8].ToLowerInvariant();
        return $"{builder}-{hash}";
    }

    private static string GetDefaultDataDirectory()
    {
        if (!OperatingSystem.IsWindows())
        {
            string? xdg = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
            if (!string.IsNullOrWhiteSpace(xdg))
            {
                return Path.Combine(xdg, "cli-messenger");
            }

            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (!string.IsNullOrWhiteSpace(home))
            {
                return Path.Combine(home, ".local", "share", "cli-messenger");
            }
        }

        string appData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(appData))
        {
            appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        }

        if (string.IsNullOrWhiteSpace(appData))
        {
            appData = Directory.GetCurrentDirectory();
        }

        return Path.Combine(appData, "CliMessenger");
    }
}

[JsonSerializable(typeof(ChatMessage))]
internal sealed partial class HistoryJsonContext : JsonSerializerContext
{
}
