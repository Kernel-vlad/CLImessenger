using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace CliMessenger.V2;

public sealed class ApiException : Exception
{
    public ApiException(HttpStatusCode statusCode, string message) : base(message)
    {
        StatusCode = statusCode;
    }

    public HttpStatusCode StatusCode { get; }
}

public sealed class MessengerApiClient : IDisposable
{
    private readonly HttpClient _http;
    private readonly bool _ownsClient;
    private string? _accessToken;

    public MessengerApiClient(Uri baseUri, HttpClient? httpClient = null)
    {
        ArgumentNullException.ThrowIfNull(baseUri);
        _ownsClient = httpClient is null;
        _http = httpClient ?? new HttpClient { Timeout = TimeSpan.FromSeconds(45) };
        _http.BaseAddress = NormalizeHttpBaseUri(baseUri);
    }

    public string? AccessToken => _accessToken;

    public void SetAccessToken(string? token)
    {
        _accessToken = string.IsNullOrWhiteSpace(token) ? null : token;
    }

    public async Task<AuthResponse> RegisterAsync(RegisterRequest request, CancellationToken ct = default)
    {
        AuthResponse response = await SendJsonAsync(
            HttpMethod.Post,
            "/api/auth/register",
            request,
            V2Json.Context.RegisterRequest,
            V2Json.Context.AuthResponse,
            authenticated: false,
            ct).ConfigureAwait(false);
        SetAccessToken(response.AccessToken);
        return response;
    }

    public async Task<AuthResponse> LoginAsync(LoginRequest request, CancellationToken ct = default)
    {
        AuthResponse response = await SendJsonAsync(
            HttpMethod.Post,
            "/api/auth/login",
            request,
            V2Json.Context.LoginRequest,
            V2Json.Context.AuthResponse,
            authenticated: false,
            ct).ConfigureAwait(false);
        SetAccessToken(response.AccessToken);
        return response;
    }

    public async Task LogoutAsync(CancellationToken ct = default)
    {
        try
        {
            using var req = CreateRequest(HttpMethod.Post, "/api/auth/logout", authenticated: true);
            using HttpResponseMessage resp = await _http.SendAsync(req, ct).ConfigureAwait(false);
        }
        finally
        {
            SetAccessToken(null);
        }
    }

    public Task<UserDto> GetMeAsync(CancellationToken ct = default)
    {
        return GetAsync("/api/auth/me", V2Json.Context.UserDto, ct);
    }

    public Task<List<UserDto>> SearchUsersAsync(string query, CancellationToken ct = default)
    {
        string encoded = Uri.EscapeDataString(query ?? string.Empty);
        return GetAsync($"/api/users/search?q={encoded}", V2Json.Context.ListUserDto, ct);
    }

    public Task<List<ConversationDto>> GetConversationsAsync(CancellationToken ct = default)
    {
        return GetAsync("/api/conversations", V2Json.Context.ListConversationDto, ct);
    }

    public Task<ConversationDto> CreateOrOpenDirectAsync(Guid targetUserId, CancellationToken ct = default)
    {
        return SendJsonAsync(
            HttpMethod.Post,
            "/api/conversations/direct",
            new CreateDirectRequest(targetUserId),
            V2Json.Context.CreateDirectRequest,
            V2Json.Context.ConversationDto,
            authenticated: true,
            ct);
    }

    public Task<ConversationDto> CreateGroupAsync(string title, IReadOnlyList<Guid> memberUserIds, CancellationToken ct = default)
    {
        return SendJsonAsync(
            HttpMethod.Post,
            "/api/conversations/group",
            new CreateGroupRequest(title, memberUserIds),
            V2Json.Context.CreateGroupRequest,
            V2Json.Context.ConversationDto,
            authenticated: true,
            ct);
    }

    public Task<List<ConversationMemberDto>> GetMembersAsync(Guid conversationId, CancellationToken ct = default)
    {
        return GetAsync($"/api/conversations/{conversationId}/members", V2Json.Context.ListConversationMemberDto, ct);
    }

    public Task<ConversationMemberDto> AddMemberAsync(Guid conversationId, Guid userId, CancellationToken ct = default)
    {
        return SendJsonAsync(
            HttpMethod.Post,
            $"/api/conversations/{conversationId}/members",
            new AddMemberRequest(userId),
            V2Json.Context.AddMemberRequest,
            V2Json.Context.ConversationMemberDto,
            authenticated: true,
            ct);
    }

    public async Task RemoveMemberAsync(Guid conversationId, Guid userId, CancellationToken ct = default)
    {
        using var req = CreateRequest(HttpMethod.Delete, $"/api/conversations/{conversationId}/members/{userId}", authenticated: true);
        using HttpResponseMessage resp = await _http.SendAsync(req, ct).ConfigureAwait(false);
        await EnsureSuccessAsync(resp, ct).ConfigureAwait(false);
    }

    public Task<MessagePageResponse> GetMessagesAsync(
        Guid conversationId,
        long? beforeMessageId = null,
        int limit = V2Constants.DefaultPageSize,
        CancellationToken ct = default)
    {
        string path = beforeMessageId.HasValue
            ? $"/api/conversations/{conversationId}/messages?before={beforeMessageId.Value}&limit={limit}"
            : $"/api/conversations/{conversationId}/messages?limit={limit}";
        return GetAsync(path, V2Json.Context.MessagePageResponse, ct);
    }

    public async Task MarkReadAsync(Guid conversationId, long messageId, CancellationToken ct = default)
    {
        using var req = CreateRequest(HttpMethod.Post, $"/api/conversations/{conversationId}/read", authenticated: true);
        byte[] body = JsonSerializer.SerializeToUtf8Bytes(new MarkReadRequest(messageId), V2Json.Context.MarkReadRequest);
        req.Content = new ByteArrayContent(body);
        req.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        using HttpResponseMessage resp = await _http.SendAsync(req, ct).ConfigureAwait(false);
        await EnsureSuccessAsync(resp, ct).ConfigureAwait(false);
    }

    private async Task<TResponse> GetAsync<TResponse>(string path, JsonTypeInfo<TResponse> typeInfo, CancellationToken ct)
    {
        using var req = CreateRequest(HttpMethod.Get, path, authenticated: true);
        using HttpResponseMessage resp = await _http.SendAsync(req, ct).ConfigureAwait(false);
        await EnsureSuccessAsync(resp, ct).ConfigureAwait(false);
        string json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        return JsonSerializer.Deserialize(json, typeInfo)
            ?? throw new ApiException(resp.StatusCode, "Empty server response.");
    }

    private async Task<TResponse> SendJsonAsync<TRequest, TResponse>(
        HttpMethod method,
        string path,
        TRequest payload,
        JsonTypeInfo<TRequest> requestTypeInfo,
        JsonTypeInfo<TResponse> responseTypeInfo,
        bool authenticated,
        CancellationToken ct)
    {
        using var req = CreateRequest(method, path, authenticated);
        byte[] body = JsonSerializer.SerializeToUtf8Bytes(payload, requestTypeInfo);
        req.Content = new ByteArrayContent(body);
        req.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");

        using HttpResponseMessage resp = await _http.SendAsync(req, ct).ConfigureAwait(false);
        await EnsureSuccessAsync(resp, ct).ConfigureAwait(false);
        string json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        return JsonSerializer.Deserialize(json, responseTypeInfo)
            ?? throw new ApiException(resp.StatusCode, "Empty server response.");
    }

    private HttpRequestMessage CreateRequest(HttpMethod method, string path, bool authenticated)
    {
        var req = new HttpRequestMessage(method, path);
        if (authenticated && !string.IsNullOrEmpty(_accessToken))
        {
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _accessToken);
        }

        return req;
    }

    private static async Task EnsureSuccessAsync(HttpResponseMessage resp, CancellationToken ct)
    {
        if (resp.IsSuccessStatusCode)
        {
            return;
        }

        string message = $"{(int)resp.StatusCode} {resp.ReasonPhrase}";
        try
        {
            string raw = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(raw))
            {
                ErrorResponse? parsed = JsonSerializer.Deserialize(raw, V2Json.Context.ErrorResponse);
                if (!string.IsNullOrWhiteSpace(parsed?.Error))
                {
                    message = parsed.Error;
                }
            }
        }
        catch
        {
        }

        throw new ApiException(resp.StatusCode, message);
    }

    public static Uri NormalizeHttpBaseUri(Uri uri)
    {
        string scheme = uri.Scheme.ToLowerInvariant() switch
        {
            "wss" => "https",
            "https" => "https",
            "ws" => "http",
            "http" => "http",
            _ => throw new ArgumentException("Server URL must use https://, wss://, http://, or ws://.", nameof(uri)),
        };

        var builder = new UriBuilder(uri)
        {
            Scheme = scheme,
            Path = string.Empty,
            Query = string.Empty,
        };
        return builder.Uri;
    }

    public static Uri BuildWebSocketUri(Uri baseUri)
    {
        string scheme = baseUri.Scheme.ToLowerInvariant() switch
        {
            "https" or "wss" => "wss",
            "http" or "ws" => "ws",
            _ => throw new ArgumentException("Server URL must use https://, wss://, http://, or ws://.", nameof(baseUri)),
        };

        var builder = new UriBuilder(baseUri)
        {
            Scheme = scheme,
            Path = V2Constants.WebSocketPath,
            Query = string.Empty,
        };
        return builder.Uri;
    }

    public void Dispose()
    {
        if (_ownsClient)
        {
            _http.Dispose();
        }
    }
}
