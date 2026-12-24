using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace CliMessenger.Protocol;

public static class ProtocolJson
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        WriteIndented = false,
        PropertyNameCaseInsensitive = true,
        AllowTrailingCommas = false,
        ReadCommentHandling = JsonCommentHandling.Disallow,
    };

    public static ChatEnvelope Deserialize(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            throw new ProtocolException("Empty message frame.");
        }

        ChatEnvelope? envelope;
        try
        {
            envelope = JsonSerializer.Deserialize<ChatEnvelope>(json, Options);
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

    public static byte[] SerializeFrame(ChatEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(envelope);

        byte[] json;
        try
        {
            json = JsonSerializer.SerializeToUtf8Bytes(envelope, Options);
        }
        catch (NotSupportedException ex)
        {
            throw new ProtocolException("Could not serialize message.", ex);
        }

        if (json.Length > ProtocolConstants.MaxFrameBytes)
        {
            throw new ProtocolException($"Message exceeds {ProtocolConstants.MaxFrameBytes} bytes.");
        }

        byte[] frame = new byte[json.Length + 1];
        Buffer.BlockCopy(json, 0, frame, 0, json.Length);
        frame[^1] = (byte)'\n';
        return frame;
    }
}
