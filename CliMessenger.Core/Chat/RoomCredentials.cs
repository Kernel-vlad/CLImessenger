using System.Security.Cryptography;
using System.Text;
using CliMessenger.Protocol;

namespace CliMessenger.Chat;

public static class RoomCredentials
{
    private const string SaltPrefix = "climes-room-v1:";

    public static bool TryNormalizeRoomName(string? rawName, out string normalized, out string error)
    {
        normalized = string.Empty;
        if (string.IsNullOrWhiteSpace(rawName))
        {
            error = "Room name must not be empty.";
            return false;
        }

        string candidate = rawName.Trim().ToLowerInvariant();
        if (candidate.Length < ProtocolConstants.MinRoomNameLength)
        {
            error = $"Room name must be at least {ProtocolConstants.MinRoomNameLength} characters long.";
            return false;
        }

        if (candidate.Length > ProtocolConstants.MaxRoomNameLength)
        {
            error = $"Room name must be at most {ProtocolConstants.MaxRoomNameLength} characters long.";
            return false;
        }

        foreach (char c in candidate)
        {
            if (char.IsControl(c))
            {
                error = "Room name must not contain control characters.";
                return false;
            }
        }

        normalized = candidate;
        error = string.Empty;
        return true;
    }

    public static bool IsValidPassword(string? password, out string error)
    {
        if (string.IsNullOrEmpty(password))
        {
            error = "Room password must not be empty.";
            return false;
        }

        if (password.Length < ProtocolConstants.MinRoomPasswordLength)
        {
            error = $"Room password must be at least {ProtocolConstants.MinRoomPasswordLength} characters long.";
            return false;
        }

        if (password.Length > ProtocolConstants.MaxRoomPasswordLength)
        {
            error = $"Room password must be at most {ProtocolConstants.MaxRoomPasswordLength} characters long.";
            return false;
        }

        error = string.Empty;
        return true;
    }

    public static string DeriveAuthToken(string normalizedRoomName, string password)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(normalizedRoomName);
        ArgumentException.ThrowIfNullOrEmpty(password);

        byte[] passwordBytes = Encoding.UTF8.GetBytes(password);
        byte[] saltBytes = Encoding.UTF8.GetBytes(SaltPrefix + normalizedRoomName);
        byte[] derived = Rfc2898DeriveBytes.Pbkdf2(
            passwordBytes,
            saltBytes,
            ProtocolConstants.RoomKeyIterations,
            HashAlgorithmName.SHA256,
            ProtocolConstants.RoomAuthTokenBytes);

        return Base64UrlEncode(derived);
    }

    public static bool IsValidAuthToken(string? authToken)
    {
        if (string.IsNullOrEmpty(authToken) || authToken.Length != 43)
        {
            return false;
        }

        foreach (char c in authToken)
        {
            bool valid = (c >= 'A' && c <= 'Z')
                || (c >= 'a' && c <= 'z')
                || (c >= '0' && c <= '9')
                || c == '-'
                || c == '_';
            if (!valid)
            {
                return false;
            }
        }

        return true;
    }

    public static byte[] ComputeAuthTokenHash(string authToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(authToken);
        return SHA256.HashData(Encoding.UTF8.GetBytes(authToken));
    }

    public static bool TryNormalizeRelayUri(string? rawUri, out Uri? uri, out string error)
    {
        uri = null;
        if (string.IsNullOrWhiteSpace(rawUri))
        {
            error = "Relay server URL must not be empty.";
            return false;
        }

        string trimmed = rawUri.Trim();
        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out Uri? parsed))
        {
            error = $"Invalid relay URL: '{trimmed}'.";
            return false;
        }

        string scheme = parsed.Scheme.ToLowerInvariant() switch
        {
            "wss" => "wss",
            "https" => "wss",
            "ws" => "ws",
            "http" => "ws",
            _ => string.Empty,
        };

        if (scheme.Length == 0)
        {
            error = "Relay URL must use wss:// (or ws:// for local testing).";
            return false;
        }

        var builder = new UriBuilder(parsed)
        {
            Scheme = scheme,
        };

        if (string.IsNullOrEmpty(builder.Path) || builder.Path == "/")
        {
            builder.Path = ProtocolConstants.RelayWebSocketPath;
        }

        uri = builder.Uri;
        error = string.Empty;
        return true;
    }

    private static string Base64UrlEncode(byte[] bytes)
    {
        return Convert.ToBase64String(bytes)
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');
    }
}
