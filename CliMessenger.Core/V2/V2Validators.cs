namespace CliMessenger.V2;

public static class V2Validators
{
    public static bool TryNormalizeUsername(string? raw, out string normalized, out string error)
    {
        normalized = string.Empty;
        if (string.IsNullOrWhiteSpace(raw))
        {
            error = "Username must not be empty.";
            return false;
        }

        string candidate = raw.Trim();
        if (candidate.StartsWith('@'))
        {
            candidate = candidate[1..];
        }

        candidate = candidate.ToLowerInvariant();
        if (candidate.Length < V2Constants.MinUsernameLength)
        {
            error = $"Username must be at least {V2Constants.MinUsernameLength} characters long.";
            return false;
        }

        if (candidate.Length > V2Constants.MaxUsernameLength)
        {
            error = $"Username must be at most {V2Constants.MaxUsernameLength} characters long.";
            return false;
        }

        if (candidate[0] == '.' || candidate[^1] == '.')
        {
            error = "Username cannot start or end with a dot.";
            return false;
        }

        foreach (char c in candidate)
        {
            bool allowed = (c >= 'a' && c <= 'z')
                || (c >= '0' && c <= '9')
                || c == '_'
                || c == '.';
            if (!allowed)
            {
                error = "Username can only contain lowercase Latin letters, digits, '_' and '.'.";
                return false;
            }
        }

        normalized = candidate;
        error = string.Empty;
        return true;
    }

    public static bool TryNormalizeDisplayName(string? raw, out string normalized, out string error)
    {
        normalized = string.Empty;
        if (string.IsNullOrWhiteSpace(raw))
        {
            error = "Display name must not be empty.";
            return false;
        }

        string candidate = raw.Trim();
        if (candidate.Length > V2Constants.MaxDisplayNameLength)
        {
            error = $"Display name must be at most {V2Constants.MaxDisplayNameLength} characters long.";
            return false;
        }

        foreach (char c in candidate)
        {
            if (char.IsControl(c))
            {
                error = "Display name must not contain control characters.";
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
            error = "Password must not be empty.";
            return false;
        }

        if (password.Length < V2Constants.MinPasswordLength)
        {
            error = $"Password must be at least {V2Constants.MinPasswordLength} characters long.";
            return false;
        }

        if (password.Length > V2Constants.MaxPasswordLength)
        {
            error = $"Password must be at most {V2Constants.MaxPasswordLength} characters long.";
            return false;
        }

        error = string.Empty;
        return true;
    }

    public static bool TryNormalizeGroupTitle(string? raw, out string normalized, out string error)
    {
        normalized = string.Empty;
        if (string.IsNullOrWhiteSpace(raw))
        {
            error = "Group title must not be empty.";
            return false;
        }

        string candidate = raw.Trim();
        if (candidate.Length > V2Constants.MaxGroupTitleLength)
        {
            error = $"Group title must be at most {V2Constants.MaxGroupTitleLength} characters long.";
            return false;
        }

        foreach (char c in candidate)
        {
            if (char.IsControl(c))
            {
                error = "Group title must not contain control characters.";
                return false;
            }
        }

        normalized = candidate;
        error = string.Empty;
        return true;
    }
}
