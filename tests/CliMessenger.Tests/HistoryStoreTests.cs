using System.Text.Json;
using CliMessenger.Chat;

namespace CliMessenger.Tests;

public class HistoryStoreTests : IDisposable
{
    private readonly string _directory;
    private readonly DateTimeOffset _timestamp = new(2026, 12, 24, 20, 15, 30, TimeSpan.Zero);

    public HistoryStoreTests()
    {
        _directory = Path.Combine(Path.GetTempPath(), "climes-tests-" + Guid.NewGuid().ToString("N"));
    }

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    [Fact]
    public void MissingFile_ReturnsEmptyResult()
    {
        var store = new HistoryStore(_directory, "Alice");

        HistoryLoadResult result = store.LoadForPeer("Bob");

        Assert.Empty(result.Messages);
        Assert.Equal(0, result.SkippedLines);
        Assert.False(File.Exists(store.FilePath));
    }

    [Fact]
    public void AppendAndLoad_FiltersByPeer_AndAppliesLimit()
    {
        var store = new HistoryStore(_directory, "Alice");
        var sent = new ChatMessage(_timestamp, ChatDirection.Sent, "Bob", "Alice", "Привіт, Бобе!");
        var received = new ChatMessage(_timestamp.AddMinutes(1), ChatDirection.Received, "Bob", "Bob", "Привіт, Алісо!");
        var otherPeer = new ChatMessage(_timestamp.AddMinutes(2), ChatDirection.Received, "Carol", "Carol", "Інше");

        store.Append(sent);
        store.Append(received);
        store.Append(otherPeer);

        HistoryLoadResult allForBob = store.LoadForPeer("Bob");
        Assert.Equal(0, allForBob.SkippedLines);
        Assert.Equal(new[] { sent, received }, allForBob.Messages);

        HistoryLoadResult limited = store.LoadForPeer("Bob", limit: 1);
        Assert.Equal(new[] { received }, limited.Messages);

        Assert.Equal(new[] { otherPeer }, store.LoadForPeer("Carol", limit: 1).Messages);
        Assert.Empty(store.LoadForPeer("Unknown").Messages);
    }

    [Fact]
    public void Append_WritesJsonLinesWithStringDirections()
    {
        var store = new HistoryStore(_directory, "Alice");
        store.Append(new ChatMessage(_timestamp, ChatDirection.Sent, "Bob", "Alice", "one"));
        store.Append(new ChatMessage(_timestamp.AddSeconds(1), ChatDirection.Received, "Bob", "Bob", "two"));

        string[] lines = File.ReadAllLines(store.FilePath);
        Assert.Equal(2, lines.Length);

        using JsonDocument first = JsonDocument.Parse(lines[0]);
        Assert.Equal("sent", first.RootElement.GetProperty("direction").GetString());
        Assert.Equal("Bob", first.RootElement.GetProperty("peer").GetString());
        Assert.Equal("Alice", first.RootElement.GetProperty("from").GetString());
        Assert.Equal("one", first.RootElement.GetProperty("text").GetString());

        using JsonDocument second = JsonDocument.Parse(lines[1]);
        Assert.Equal("received", second.RootElement.GetProperty("direction").GetString());
    }

    [Fact]
    public void LoadForPeer_SkipsCorruptedAndIncompleteLines()
    {
        var store = new HistoryStore(_directory, "Alice");
        var valid = new ChatMessage(_timestamp, ChatDirection.Received, "Bob", "Bob", "добре");
        store.Append(valid);

        File.AppendAllText(
            store.FilePath,
            "{not valid json\n"
            + "\n"
            + "{\"timestampUtc\":\"2026-01-01T00:00:00+00:00\",\"direction\":\"sent\",\"peer\":\"Bob\",\"from\":\"Alice\",\"text\":null}\n"
            + "{\"timestampUtc\":\"2026-01-01T00:00:00+00:00\",\"direction\":\"unknown\",\"peer\":\"Bob\",\"from\":\"Alice\",\"text\":\"x\"}\n");

        HistoryLoadResult result = store.LoadForPeer("Bob");

        Assert.Equal(new[] { valid }, result.Messages);
        Assert.Equal(3, result.SkippedLines);
    }

    [Fact]
    public void FilePath_IsDeterministic_AndStaysInsideDataDirectory()
    {
        var first = new HistoryStore(_directory, "../../evil nick/Боб");
        var second = new HistoryStore(_directory, "../../evil nick/Боб");

        Assert.Equal(first.FilePath, second.FilePath);
        Assert.Equal(Path.GetFullPath(_directory), Path.GetDirectoryName(first.FilePath));
        Assert.StartsWith("history-", Path.GetFileName(first.FilePath));
        Assert.EndsWith(".jsonl", first.FilePath);
        Assert.DoesNotContain("..", Path.GetFileName(first.FilePath));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    public void LoadForPeer_RejectsNonPositiveLimit(int limit)
    {
        var store = new HistoryStore(_directory, "Alice");
        Assert.Throws<ArgumentOutOfRangeException>(() => store.LoadForPeer("Bob", limit));
    }
}
