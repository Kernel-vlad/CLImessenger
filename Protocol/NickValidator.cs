namespace CliMessenger.Protocol;

public static class NickValidator
{
    public static bool IsValid(string? nick, out string error)
    {
        if (string.IsNullOrEmpty(nick))
        {
            error = "Nickname must not be empty.";
            return false;
        }

        if (nick.Length > ProtocolConstants.MaxNickLength)
        {
            error = $"Nickname must be at most {ProtocolConstants.MaxNickLength} characters long.";
            return false;
        }

        foreach (char c in nick)
        {
            if (char.IsControl(c))
            {
                error = "Nickname must not contain control characters.";
                return false;
            }
        }

        if (nick != nick.Trim())
        {
            error = "Nickname must not start or end with whitespace.";
            return false;
        }

        error = string.Empty;
        return true;
    }
}
