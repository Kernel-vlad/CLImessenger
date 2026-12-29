using CliMessenger.Protocol;

namespace CliMessenger.Maui.Services;

public static class AppSettings
{
    public const string DefaultServerUrl = "https://climessenger.onrender.com";

    private const string KeyServerUrl = "climes.v2.serverUrl";
    private const string KeyLastUsername = "climes.v2.lastUsername";
    private const string KeyAccessTokenFallback = "climes.v2.tokenFallback";
    private const string SecureTokenKey = "climes.v2.accessToken";

    public static string ServerUrl
    {
        get => Preferences.Default.Get(KeyServerUrl, DefaultServerUrl);
        set => Preferences.Default.Set(KeyServerUrl, value);
    }

    public static string LastUsername
    {
        get => Preferences.Default.Get(KeyLastUsername, string.Empty);
        set => Preferences.Default.Set(KeyLastUsername, value);
    }

    public static async Task<string?> GetAccessTokenAsync()
    {
        try
        {
            string? token = await SecureStorage.Default.GetAsync(SecureTokenKey);
            if (!string.IsNullOrWhiteSpace(token))
            {
                return token;
            }
        }
        catch
        {
            // Unpackaged Windows builds can throw when SecureStorage requires package identity.
        }

        string fallback = Preferences.Default.Get(KeyAccessTokenFallback, string.Empty);
        return string.IsNullOrWhiteSpace(fallback) ? null : fallback;
    }

    public static async Task SetAccessTokenAsync(string? token)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            ClearAccessToken();
            return;
        }

        try
        {
            await SecureStorage.Default.SetAsync(SecureTokenKey, token);
            Preferences.Default.Remove(KeyAccessTokenFallback);
            return;
        }
        catch
        {
            // Fallback for unpackaged Windows only.
            Preferences.Default.Set(KeyAccessTokenFallback, token);
        }
    }

    public static void ClearAccessToken()
    {
        try
        {
            SecureStorage.Default.Remove(SecureTokenKey);
        }
        catch
        {
        }

        Preferences.Default.Remove(KeyAccessTokenFallback);
    }
}
