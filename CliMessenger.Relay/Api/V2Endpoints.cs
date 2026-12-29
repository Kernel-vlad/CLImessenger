using System.Net.WebSockets;
using System.Text;
using CliMessenger.Relay.Data;
using CliMessenger.Relay.Services;
using CliMessenger.V2;

namespace CliMessenger.Relay.Api;

public static class V2Endpoints
{
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    public static WebApplication MapMessengerV2(this WebApplication app)
    {
        RouteGroupBuilder api = app.MapGroup("/api");

        api.MapPost("/auth/register", async (
            RegisterRequest request,
            HttpContext http,
            AuthService auth,
            AuthRateLimiter rateLimiter,
            CancellationToken ct) =>
        {
            string ip = http.Connection.RemoteIpAddress?.ToString() ?? "unknown";
            if (!rateLimiter.Allow($"reg|{ip}"))
            {
                return Results.Json(new ErrorResponse("Too many requests. Try again in a minute."), statusCode: StatusCodes.Status429TooManyRequests);
            }

            AuthResult result = await auth.RegisterAsync(request, ct).ConfigureAwait(false);
            return result.Succeeded
                ? Results.Json(result.Response, statusCode: result.StatusCode)
                : Results.Json(new ErrorResponse(result.Error!), statusCode: result.StatusCode);
        });

        api.MapPost("/auth/login", async (
            LoginRequest request,
            HttpContext http,
            AuthService auth,
            AuthRateLimiter rateLimiter,
            CancellationToken ct) =>
        {
            string ip = http.Connection.RemoteIpAddress?.ToString() ?? "unknown";
            if (!rateLimiter.Allow($"login|{ip}"))
            {
                return Results.Json(new ErrorResponse("Too many login attempts. Try again in a minute."), statusCode: StatusCodes.Status429TooManyRequests);
            }

            AuthResult result = await auth.LoginAsync(request, ct).ConfigureAwait(false);
            return result.Succeeded
                ? Results.Json(result.Response, statusCode: result.StatusCode)
                : Results.Json(new ErrorResponse(result.Error!), statusCode: result.StatusCode);
        });

        api.MapPost("/auth/logout", async (HttpContext http, AuthService auth, CancellationToken ct) =>
        {
            string? token = ExtractBearerToken(http);
            await auth.LogoutAsync(token, ct).ConfigureAwait(false);
            return Results.Ok();
        });

        api.MapGet("/auth/me", async (HttpContext http, AuthService auth, ConnectionHub hub, CancellationToken ct) =>
        {
            UserEntity? user = await AuthenticateHttpAsync(http, auth, ct).ConfigureAwait(false);
            if (user is null)
            {
                return Results.Json(new ErrorResponse("Unauthorized."), statusCode: StatusCodes.Status401Unauthorized);
            }

            return Results.Ok(new UserDto(user.Id, user.Username, user.DisplayName, hub.IsOnline(user.Id)));
        });

        api.MapGet("/users/search", async (string? q, HttpContext http, AuthService auth, MessengerService messenger, CancellationToken ct) =>
        {
            UserEntity? user = await AuthenticateHttpAsync(http, auth, ct).ConfigureAwait(false);
            if (user is null)
            {
                return Results.Json(new ErrorResponse("Unauthorized."), statusCode: StatusCodes.Status401Unauthorized);
            }

            List<UserDto> users = await messenger.SearchUsersAsync(q ?? string.Empty, user.Id, ct).ConfigureAwait(false);
            return Results.Ok(users);
        });

        api.MapGet("/conversations", async (HttpContext http, AuthService auth, MessengerService messenger, CancellationToken ct) =>
        {
            UserEntity? user = await AuthenticateHttpAsync(http, auth, ct).ConfigureAwait(false);
            if (user is null)
            {
                return Results.Json(new ErrorResponse("Unauthorized."), statusCode: StatusCodes.Status401Unauthorized);
            }

            List<ConversationDto> list = await messenger.GetConversationsAsync(user.Id, ct).ConfigureAwait(false);
            return Results.Ok(list);
        });

        api.MapPost("/conversations/direct", async (CreateDirectRequest request, HttpContext http, AuthService auth, MessengerService messenger, CancellationToken ct) =>
        {
            UserEntity? user = await AuthenticateHttpAsync(http, auth, ct).ConfigureAwait(false);
            if (user is null)
            {
                return Results.Json(new ErrorResponse("Unauthorized."), statusCode: StatusCodes.Status401Unauthorized);
            }

            ServiceResult<ConversationDto> result = await messenger.CreateOrOpenDirectAsync(user.Id, request.TargetUserId, ct).ConfigureAwait(false);
            return result.Succeeded
                ? Results.Json(result.Value, statusCode: result.StatusCode)
                : Results.Json(new ErrorResponse(result.Error!), statusCode: result.StatusCode);
        });

        api.MapPost("/conversations/group", async (CreateGroupRequest request, HttpContext http, AuthService auth, MessengerService messenger, CancellationToken ct) =>
        {
            UserEntity? user = await AuthenticateHttpAsync(http, auth, ct).ConfigureAwait(false);
            if (user is null)
            {
                return Results.Json(new ErrorResponse("Unauthorized."), statusCode: StatusCodes.Status401Unauthorized);
            }

            ServiceResult<ConversationDto> result = await messenger.CreateGroupAsync(user.Id, request, ct).ConfigureAwait(false);
            return result.Succeeded
                ? Results.Json(result.Value, statusCode: result.StatusCode)
                : Results.Json(new ErrorResponse(result.Error!), statusCode: result.StatusCode);
        });

        api.MapGet("/conversations/{id:guid}/members", async (Guid id, HttpContext http, AuthService auth, MessengerService messenger, CancellationToken ct) =>
        {
            UserEntity? user = await AuthenticateHttpAsync(http, auth, ct).ConfigureAwait(false);
            if (user is null)
            {
                return Results.Json(new ErrorResponse("Unauthorized."), statusCode: StatusCodes.Status401Unauthorized);
            }

            ServiceResult<List<ConversationMemberDto>> result = await messenger.GetMembersAsync(id, user.Id, ct).ConfigureAwait(false);
            return result.Succeeded
                ? Results.Json(result.Value, statusCode: result.StatusCode)
                : Results.Json(new ErrorResponse(result.Error!), statusCode: result.StatusCode);
        });

        api.MapPost("/conversations/{id:guid}/members", async (Guid id, AddMemberRequest request, HttpContext http, AuthService auth, MessengerService messenger, CancellationToken ct) =>
        {
            UserEntity? user = await AuthenticateHttpAsync(http, auth, ct).ConfigureAwait(false);
            if (user is null)
            {
                return Results.Json(new ErrorResponse("Unauthorized."), statusCode: StatusCodes.Status401Unauthorized);
            }

            ServiceResult<ConversationMemberDto> result = await messenger.AddMemberAsync(id, user.Id, request.UserId, ct).ConfigureAwait(false);
            return result.Succeeded
                ? Results.Json(result.Value, statusCode: result.StatusCode)
                : Results.Json(new ErrorResponse(result.Error!), statusCode: result.StatusCode);
        });

        api.MapDelete("/conversations/{id:guid}/members/{targetUserId:guid}", async (Guid id, Guid targetUserId, HttpContext http, AuthService auth, MessengerService messenger, CancellationToken ct) =>
        {
            UserEntity? user = await AuthenticateHttpAsync(http, auth, ct).ConfigureAwait(false);
            if (user is null)
            {
                return Results.Json(new ErrorResponse("Unauthorized."), statusCode: StatusCodes.Status401Unauthorized);
            }

            ServiceResult<bool> result = await messenger.RemoveMemberAsync(id, user.Id, targetUserId, ct).ConfigureAwait(false);
            return result.Succeeded
                ? Results.NoContent()
                : Results.Json(new ErrorResponse(result.Error!), statusCode: result.StatusCode);
        });

        api.MapGet("/conversations/{id:guid}/messages", async (Guid id, long? before, int? limit, HttpContext http, AuthService auth, MessengerService messenger, CancellationToken ct) =>
        {
            UserEntity? user = await AuthenticateHttpAsync(http, auth, ct).ConfigureAwait(false);
            if (user is null)
            {
                return Results.Json(new ErrorResponse("Unauthorized."), statusCode: StatusCodes.Status401Unauthorized);
            }

            ServiceResult<MessagePageResponse> result = await messenger.GetMessagesAsync(id, user.Id, before, limit ?? V2Constants.DefaultPageSize, ct).ConfigureAwait(false);
            return result.Succeeded
                ? Results.Json(result.Value, statusCode: result.StatusCode)
                : Results.Json(new ErrorResponse(result.Error!), statusCode: result.StatusCode);
        });

        api.MapPost("/conversations/{id:guid}/read", async (Guid id, MarkReadRequest request, HttpContext http, AuthService auth, MessengerService messenger, ConnectionHub hub, CancellationToken ct) =>
        {
            UserEntity? user = await AuthenticateHttpAsync(http, auth, ct).ConfigureAwait(false);
            if (user is null)
            {
                return Results.Json(new ErrorResponse("Unauthorized."), statusCode: StatusCodes.Status401Unauthorized);
            }

            ServiceResult<List<Guid>> result = await messenger.MarkReadAsync(id, user.Id, request.MessageId, ct).ConfigureAwait(false);
            if (!result.Succeeded)
            {
                return Results.Json(new ErrorResponse(result.Error!), statusCode: result.StatusCode);
            }

            await hub.BroadcastToUsersAsync(
                result.Value!,
                new WsEnvelope { Type = WsEventTypes.ReadUpdated, ConversationId = id, UserId = user.Id, MessageId = request.MessageId },
                excludeUserId: user.Id,
                ct: ct).ConfigureAwait(false);

            return Results.Ok();
        });

        // Multiplexed WebSocket endpoint for v2 clients.
        app.Map(V2Constants.WebSocketPath, async (HttpContext http, IServiceScopeFactory scopeFactory, ConnectionHub hub) =>
        {
            if (!http.WebSockets.IsWebSocketRequest)
            {
                http.Response.StatusCode = StatusCodes.Status400BadRequest;
                await http.Response.WriteAsync("WebSocket connection required.").ConfigureAwait(false);
                return;
            }

            using WebSocket socket = await http.WebSockets.AcceptWebSocketAsync().ConfigureAwait(false);
            await HandleUserSocketAsync(socket, http.RequestAborted, scopeFactory, hub).ConfigureAwait(false);
        });

        return app;
    }

    public static async Task HandleUserSocketAsync(
        WebSocket socket,
        CancellationToken ct,
        IServiceScopeFactory scopeFactory,
        ConnectionHub hub)
    {
        WsEnvelope? authMsg;
        using (var authCts = CancellationTokenSource.CreateLinkedTokenSource(ct))
        {
            authCts.CancelAfter(TimeSpan.FromSeconds(15));
            authMsg = await ReceiveWsEnvelopeAsync(socket, authCts.Token).ConfigureAwait(false);
        }

        if (authMsg is null || authMsg.Type != WsEventTypes.Auth || string.IsNullOrWhiteSpace(authMsg.Token))
        {
            await SendAndCloseAsync(socket, new WsEnvelope { Type = WsEventTypes.AuthError, Error = "Authentication required." }).ConfigureAwait(false);
            return;
        }

        UserEntity? user;
        using (IServiceScope scope = scopeFactory.CreateScope())
        {
            AuthService auth = scope.ServiceProvider.GetRequiredService<AuthService>();
            user = await auth.ValidateTokenAsync(authMsg.Token, ct).ConfigureAwait(false);
        }

        if (user is null)
        {
            await SendAndCloseAsync(socket, new WsEnvelope { Type = WsEventTypes.AuthError, Error = "Invalid or expired session token." }).ConfigureAwait(false);
            return;
        }

        var client = new ActiveClientSocket(user.Id, socket);
        bool becameOnline = hub.Add(client);
        try
        {
            await client.TrySendAsync(
                V2Json.SerializeWsBytes(new WsEnvelope { Type = WsEventTypes.AuthOk, UserId = user.Id }),
                ct).ConfigureAwait(false);

            if (becameOnline)
            {
                using IServiceScope scope = scopeFactory.CreateScope();
                MessengerService messenger = scope.ServiceProvider.GetRequiredService<MessengerService>();
                List<Guid> peers = await messenger.GetRelatedOnlineUsersAsync(user.Id, ct).ConfigureAwait(false);
                await hub.BroadcastToUsersAsync(
                    peers,
                    new WsEnvelope { Type = WsEventTypes.Presence, UserId = user.Id, IsOnline = true },
                    ct: ct).ConfigureAwait(false);
            }

            while (!ct.IsCancellationRequested && socket.State == WebSocketState.Open)
            {
                WsEnvelope? env = await ReceiveWsEnvelopeAsync(socket, ct).ConfigureAwait(false);
                if (env is null)
                {
                    break;
                }

                await HandleIncomingEventAsync(client, env, scopeFactory, hub, ct).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (WebSocketException)
        {
        }
        finally
        {
            bool wentOffline = hub.Remove(client);
            if (wentOffline)
            {
                try
                {
                    using IServiceScope scope = scopeFactory.CreateScope();
                    MessengerService messenger = scope.ServiceProvider.GetRequiredService<MessengerService>();
                    List<Guid> peers = await messenger.GetRelatedOnlineUsersAsync(user.Id, CancellationToken.None).ConfigureAwait(false);
                    await hub.BroadcastToUsersAsync(
                        peers,
                        new WsEnvelope { Type = WsEventTypes.Presence, UserId = user.Id, IsOnline = false },
                        ct: CancellationToken.None).ConfigureAwait(false);
                }
                catch
                {
                }
            }

            try
            {
                if (socket.State is WebSocketState.Open or WebSocketState.CloseReceived)
                {
                    using var closeCts = new CancellationTokenSource(TimeSpan.FromSeconds(1));
                    await socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "closed", closeCts.Token).ConfigureAwait(false);
                }
            }
            catch
            {
            }
        }
    }

    private static async Task HandleIncomingEventAsync(
        ActiveClientSocket client,
        WsEnvelope env,
        IServiceScopeFactory scopeFactory,
        ConnectionHub hub,
        CancellationToken ct)
    {
        switch (env.Type)
        {
            case WsEventTypes.MessageSend when env.ConversationId.HasValue:
            {
                using IServiceScope scope = scopeFactory.CreateScope();
                MessengerService messenger = scope.ServiceProvider.GetRequiredService<MessengerService>();
                ServiceResult<SendMessageOutcome> result = await messenger.SendMessageAsync(
                    env.ConversationId.Value,
                    client.UserId,
                    env.ClientMessageId ?? string.Empty,
                    env.Text ?? string.Empty,
                    ct).ConfigureAwait(false);

                if (!result.Succeeded)
                {
                    await client.TrySendAsync(
                        V2Json.SerializeWsBytes(new WsEnvelope
                        {
                            Type = WsEventTypes.Error,
                            ConversationId = env.ConversationId,
                            ClientMessageId = env.ClientMessageId,
                            Error = result.Error,
                        }),
                        ct).ConfigureAwait(false);
                    return;
                }

                SendMessageOutcome outcome = result.Value!;
                await client.TrySendAsync(
                    V2Json.SerializeWsBytes(new WsEnvelope
                    {
                        Type = WsEventTypes.MessageAck,
                        ConversationId = outcome.Message.ConversationId,
                        ClientMessageId = outcome.Message.ClientMessageId,
                        MessageId = outcome.Message.Id,
                        TimestampUtc = outcome.Message.CreatedAtUtc,
                    }),
                    ct).ConfigureAwait(false);

                if (!outcome.WasDuplicate)
                {
                    await hub.BroadcastToUsersAsync(
                        outcome.MemberIds,
                        new WsEnvelope
                        {
                            Type = WsEventTypes.MessageNew,
                            ConversationId = outcome.Message.ConversationId,
                            Message = outcome.Message,
                        },
                        ct: ct).ConfigureAwait(false);
                }

                break;
            }

            case WsEventTypes.Typing when env.ConversationId.HasValue:
            {
                using IServiceScope scope = scopeFactory.CreateScope();
                MessengerService messenger = scope.ServiceProvider.GetRequiredService<MessengerService>();
                List<Guid> members = await messenger.GetMemberIdsAsync(env.ConversationId.Value, ct).ConfigureAwait(false);
                if (!members.Contains(client.UserId))
                {
                    return;
                }

                await hub.BroadcastToUsersAsync(
                    members,
                    new WsEnvelope
                    {
                        Type = WsEventTypes.Typing,
                        ConversationId = env.ConversationId.Value,
                        UserId = client.UserId,
                        IsTyping = env.IsTyping == true,
                    },
                    excludeUserId: client.UserId,
                    ct: ct).ConfigureAwait(false);
                break;
            }
        }
    }

    private static async Task<WsEnvelope?> ReceiveWsEnvelopeAsync(WebSocket socket, CancellationToken ct)
    {
        byte[] buffer = new byte[4096];
        using var stream = new MemoryStream();
        while (true)
        {
            ValueWebSocketReceiveResult result = await socket.ReceiveAsync(buffer.AsMemory(), ct).ConfigureAwait(false);
            if (result.MessageType == WebSocketMessageType.Close)
            {
                return null;
            }

            if (result.MessageType != WebSocketMessageType.Text || stream.Length + result.Count > V2Constants.MaxFrameBytes)
            {
                return null;
            }

            if (result.Count > 0)
            {
                stream.Write(buffer, 0, result.Count);
            }

            if (result.EndOfMessage)
            {
                try
                {
                    string json = StrictUtf8.GetString(stream.GetBuffer(), 0, (int)stream.Length);
                    return V2Json.DeserializeWs(json);
                }
                catch
                {
                    return null;
                }
            }
        }
    }

    private static async Task SendAndCloseAsync(WebSocket socket, WsEnvelope envelope)
    {
        try
        {
            if (socket.State == WebSocketState.Open)
            {
                byte[] payload = V2Json.SerializeWsBytes(envelope);
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                await socket.SendAsync(payload.AsMemory(), WebSocketMessageType.Text, endOfMessage: true, cts.Token).ConfigureAwait(false);
                await socket.CloseOutputAsync(WebSocketCloseStatus.PolicyViolation, "unauthorized", cts.Token).ConfigureAwait(false);
            }
        }
        catch
        {
        }
    }

    private static async Task<UserEntity?> AuthenticateHttpAsync(HttpContext http, AuthService auth, CancellationToken ct)
    {
        return await auth.ValidateTokenAsync(ExtractBearerToken(http), ct).ConfigureAwait(false);
    }

    private static string? ExtractBearerToken(HttpContext http)
    {
        string header = http.Request.Headers.Authorization.ToString();
        if (header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
        {
            return header["Bearer ".Length..].Trim();
        }

        return null;
    }
}
