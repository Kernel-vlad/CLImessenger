using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace CliMessenger.Protocol;

public static class ProtocolJson
{
    public static readonly JsonSerializerOptions Options = CreateOptions();
    private static readonly ProtocolJsonContext Context = new(Options);

    private static JsonSerializerOptions CreateOptions()
    {
        return new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            WriteIndented = false,
            PropertyNameCaseInsensitive = true,
            AllowTrailingCommas = false,
            ReadCommentHandling = JsonCommentHandling.Disallow,
        };
    }

    public static ChatEnvelope Deserialize(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            throw new ProtocolException("Empty message frame.");
        }

        ChatEnvelope? envelope;
        try
        {
            envelope = JsonSerializer.Deserialize(json, Context.ChatEnvelope);
        }
        catch (JsonException ex)
        {
            throw new ProtocolException("Malformed JSON message.", ex);
        }

        if (envelope is null || string.IsNullOrWhiteSpace(envelope.Type))
        {
            throw new ProtocolException("Message is missing a type.");
        }

        return envelope;
    }

    public static byte[] SerializeUtf8Bytes(ChatEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(envelope);

        byte[] json;
        try
        {
            json = JsonSerializer.SerializeToUtf8Bytes(envelope, Context.ChatEnvelope);
        }
        catch (NotSupportedException ex)
        {
            throw new ProtocolException("Could not serialize message.", ex);
        }

        if (json.Length > ProtocolConstants.MaxFrameBytes)
        {
            throw new ProtocolException($"Message exceeds {ProtocolConstants.MaxFrameBytes} bytes.");
        }

        return json;
    }

    public static byte[] SerializeFrame(ChatEnvelope envelope)
    {
        byte[] json = SerializeUtf8Bytes(envelope);
        byte[] frame = new byte[json.Length + 1];
        Buffer.BlockCopy(json, 0, frame, 0, json.Length);
        frame[^1] = (byte)'\n';
        return frame;
    }

    public static RelayEnvelope DeserializeRelay(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            throw new ProtocolException("Empty relay frame.");
        }

        RelayEnvelope? envelope;
        try
        {
            envelope = JsonSerializer.Deserialize(json, Context.RelayEnvelope);
        }
        catch (JsonException ex)
        {
            throw new ProtocolException("Malformed relay JSON message.", ex);
        }

        if (envelope is null || string.IsNullOrWhiteSpace(envelope.Type))
        {
            throw new ProtocolException("Relay message is missing a type.");
        }

        return envelope;
    }

    public static byte[] SerializeRelayUtf8Bytes(RelayEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(envelope);

        byte[] json;
        try
        {
            json = JsonSerializer.SerializeToUtf8Bytes(envelope, Context.RelayEnvelope);
        }
        catch (NotSupportedException ex)
        {
            throw new ProtocolException("Could not serialize relay message.", ex);
        }

        if (json.Length > ProtocolConstants.MaxFrameBytes)
        {
            throw new ProtocolException($"Relay message exceeds {ProtocolConstants.MaxFrameBytes} bytes.");
        }

        return json;
    }
}

[JsonSerializable(typeof(ChatEnvelope))]
[JsonSerializable(typeof(RelayEnvelope))]
internal sealed partial class ProtocolJsonContext : JsonSerializerContext
{
}
