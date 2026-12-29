using System.Net;
using System.Threading.Channels;
using CliMessenger.Relay.Api;
using CliMessenger.Relay.Data;
using CliMessenger.Relay.Services;
using CliMessenger.V2;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CliMessenger.Tests;

public class V2MessengerTests : IAsyncLifetime
{
    private WebApplication? _app;
    private SqliteConnection? _sqliteConnection;
    private Uri _baseUri = null!;

    public async Task InitializeAsync()
    {
        _sqliteConnection = new SqliteConnection("Data Source=:memory:");
        await _sqliteConnection.OpenAsync();

        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        builder.WebHost.ConfigureKestrel(options => options.Listen(IPAddress.Loopback, 0));
        builder.Services.AddDbContext<MessengerDbContext>(options => options.UseSqlite(_sqliteConnection));
        builder.Services.AddSingleton<ConnectionHub>();
        builder.Services.AddSingleton<AuthRateLimiter>();
        builder.Services.AddScoped<AuthService>();
        builder.Services.AddScoped<MessengerService>();

        _app = builder.Build();
        using (IServiceScope scope = _app.Services.CreateScope())
        {
            MessengerDbContext db = scope.ServiceProvider.GetRequiredService<MessengerDbContext>();
            await db.Database.EnsureCreatedAsync();
        }

        _app.UseWebSockets(new WebSocketOptions { KeepAliveInterval = TimeSpan.FromSeconds(10) });
        _app.MapMessengerV2();

        await _app.StartAsync();
        string address = _app.Services.GetRequiredService<IServer>()
            .Features.Get<IServerAddressesFeature>()!
            .Addresses.Single();
        _baseUri = new Uri(address);
    }

    public async Task DisposeAsync()
    {
        if (_app is not null)
        {
            await _app.StopAsync();
            await _app.DisposeAsync();
        }

        if (_sqliteConnection is not null)
        {
            await _sqliteConnection.DisposeAsync();
        }
    }

    [Theory]
    [InlineData("  @Alice_1  ", "alice_1")]
    [InlineData("Bob.Dev", "bob.dev")]
    public void TryNormalizeUsername_AcceptsValid(string input, string expected)
    {
        Assert.True(V2Validators.TryNormalizeUsername(input, out string normalized, out string error), error);
        Assert.Equal(expected, normalized);
    }

    [Theory]
    [InlineData("")]
    [InlineData("ab")]
    [InlineData(".alice")]
    [InlineData("alice.")]
    [InlineData("аліса")]
    public void TryNormalizeUsername_RejectsInvalid(string input)
    {
        Assert.False(V2Validators.TryNormalizeUsername(input, out _, out _));
    }

    [Fact]
    public void DatabaseUrlHelper_ConvertsNeonPostgresUri()
    {
        string result = DatabaseUrlHelper.ToNpgsqlConnectionString(
            "postgresql://alice:p%40ssword@ep-cool.eu-central-1.aws.neon.tech/neondb?sslmode=require");

        Assert.Contains("Host=ep-cool.eu-central-1.aws.neon.tech", result);
        Assert.Contains("Database=neondb", result);
        Assert.Contains("Username=alice", result);
        Assert.Contains("Password=p@ssword", result);
        Assert.Contains("SSL Mode=Require", result);
    }

    [Fact]
    public async Task EndToEnd_Auth_GroupChat_OfflineDelivery_AccessControl_AndLogout()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        using var aliceApi = new MessengerApiClient(_baseUri);
        using var bobApi = new MessengerApiClient(_baseUri);
        using var carolApi = new MessengerApiClient(_baseUri);
        using var eveApi = new MessengerApiClient(_baseUri);

        AuthResponse aliceAuth = await aliceApi.RegisterAsync(new RegisterRequest("Alice", "Аліса", "secret123", "Windows"), cts.Token);
        AuthResponse bobAuth = await bobApi.RegisterAsync(new RegisterRequest("Bob", "Боб", "secret123", "Android"), cts.Token);
        AuthResponse carolAuth = await carolApi.RegisterAsync(new RegisterRequest("Carol", "Керол", "secret123", "CLI"), cts.Token);
        await eveApi.RegisterAsync(new RegisterRequest("Eve", "Єва", "secret123", "Unknown"), cts.Token);

        // Duplicate username -> 409
        ApiException dupEx = await Assert.ThrowsAsync<ApiException>(() =>
            aliceApi.RegisterAsync(new RegisterRequest("alice", "Dup", "secret123"), cts.Token));
        Assert.Equal(HttpStatusCode.Conflict, dupEx.StatusCode);

        // Wrong password -> 401
        ApiException badPassEx = await Assert.ThrowsAsync<ApiException>(() =>
            bobApi.LoginAsync(new LoginRequest("bob", "wrongpass"), cts.Token));
        Assert.Equal(HttpStatusCode.Unauthorized, badPassEx.StatusCode);

        // User search
        List<UserDto> found = await aliceApi.SearchUsersAsync("@bo", cts.Token);
        Assert.Single(found);
        Assert.Equal("bob", found[0].Username);

        // Direct chat is idempotent
        ConversationDto dm1 = await aliceApi.CreateOrOpenDirectAsync(bobAuth.User.Id, cts.Token);
        ConversationDto dm2 = await bobApi.CreateOrOpenDirectAsync(aliceAuth.User.Id, cts.Token);
        Assert.Equal(dm1.Id, dm2.Id);

        // Group chat with 3 members (Carol stays offline!)
        ConversationDto group = await aliceApi.CreateGroupAsync(
            "Команда",
            new[] { bobAuth.User.Id, carolAuth.User.Id },
            cts.Token);
        Assert.Equal(ConversationTypes.Group, group.Type);
        Assert.Equal(3, group.MemberCount);

        // Connect Alice and Bob over multiplexed WS
        await using var aliceWs = new MessengerSocketClient(_baseUri, aliceAuth.AccessToken);
        await using var bobWs = new MessengerSocketClient(_baseUri, bobAuth.AccessToken);

        Channel<MessageDto> bobIncoming = Channel.CreateUnbounded<MessageDto>();
        Channel<WsEnvelope> aliceAcks = Channel.CreateUnbounded<WsEnvelope>();
        bobWs.MessageReceived += msg => bobIncoming.Writer.TryWrite(msg);
        aliceWs.MessageAcked += ack => aliceAcks.Writer.TryWrite(ack);

        await aliceWs.ConnectAsync(cts.Token);
        await bobWs.ConnectAsync(cts.Token);

        // Alice sends a group message + duplicate retry with same clientMessageId
        await aliceWs.SendMessageAsync(group.Id, "msg-1", "Привіт усім!", cts.Token);
        WsEnvelope ack1 = await aliceAcks.Reader.ReadAsync(cts.Token);
        Assert.Equal("msg-1", ack1.ClientMessageId);

        MessageDto bobReceived = await bobIncoming.Reader.ReadAsync(cts.Token);
        Assert.Equal("Привіт усім!", bobReceived.Text);
        Assert.Equal("alice", bobReceived.SenderUsername);

        await aliceWs.SendMessageAsync(group.Id, "msg-1", "Привіт усім!", cts.Token);
        WsEnvelope ackDup = await aliceAcks.Reader.ReadAsync(cts.Token);
        Assert.Equal(ack1.MessageId, ackDup.MessageId);

        // Carol (offline during send) fetches conversations & history via REST
        List<ConversationDto> carolChats = await carolApi.GetConversationsAsync(cts.Token);
        ConversationDto carolGroup = Assert.Single(carolChats);
        Assert.Equal(1, carolGroup.UnreadCount);

        MessagePageResponse page = await carolApi.GetMessagesAsync(group.Id, ct: cts.Token);
        MessageDto carolMsg = Assert.Single(page.Messages);
        Assert.Equal("Привіт усім!", carolMsg.Text);

        await carolApi.MarkReadAsync(group.Id, carolMsg.Id, cts.Token);
        Assert.Equal(0, (await carolApi.GetConversationsAsync(cts.Token)).Single().UnreadCount);

        // Outsider Eve cannot access the group messages -> 403
        ApiException forbiddenEx = await Assert.ThrowsAsync<ApiException>(() =>
            eveApi.GetMessagesAsync(group.Id, ct: cts.Token));
        Assert.Equal(HttpStatusCode.Forbidden, forbiddenEx.StatusCode);

        // Logout revokes token -> 401 on /api/auth/me
        await eveApi.LogoutAsync(cts.Token);
        eveApi.SetAccessToken("invalid-token");
        ApiException unauthEx = await Assert.ThrowsAsync<ApiException>(() => eveApi.GetMeAsync(cts.Token));
        Assert.Equal(HttpStatusCode.Unauthorized, unauthEx.StatusCode);
    }
}
