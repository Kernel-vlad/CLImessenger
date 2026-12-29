using System.Text;
using CliMessenger.V2;

namespace CliMessenger.Ui;

public static class V2ConsoleClient
{
    public static async Task<int> RunAsync(Uri serverUri, CancellationToken ct)
    {
        Uri httpBase = MessengerApiClient.NormalizeHttpBaseUri(serverUri);
        Console.WriteLine($"* CLImessenger v2 -> {httpBase}");
        Console.Write("[L]ogin or [R]egister? ");
        string? choice = Console.ReadLine()?.Trim().ToLowerInvariant();
        if (choice is null)
        {
            return 0;
        }

        bool isRegister = choice.StartsWith('r');
        Console.Write("Username: ");
        string? username = Console.ReadLine()?.Trim();
        string? displayName = null;
        if (isRegister)
        {
            Console.Write("Display name: ");
            displayName = Console.ReadLine()?.Trim();
        }

        string? password = ReadMaskedPassword("Password: ");
        if (string.IsNullOrEmpty(username) || password is null)
        {
            Console.WriteLine("* Cancelled.");
            return 0;
        }

        using var api = new MessengerApiClient(httpBase);
        AuthResponse auth;
        try
        {
            auth = isRegister
                ? await api.RegisterAsync(new RegisterRequest(username, displayName ?? username, password, "CLI"), ct).ConfigureAwait(false)
                : await api.LoginAsync(new LoginRequest(username, password, "CLI"), ct).ConfigureAwait(false);
        }
        catch (ApiException ex)
        {
            Console.Error.WriteLine($"Error: {ex.Message}");
            return 1;
        }

        Console.WriteLine($"* Signed in as {auth.User.DisplayName} (@{auth.User.Username}).");
        Console.WriteLine("* Type /help for commands.");

        await using var ws = new MessengerSocketClient(httpBase, auth.AccessToken);
        List<ConversationDto> conversations = await api.GetConversationsAsync(ct).ConfigureAwait(false);
        ConversationDto? active = null;
        var outputLock = new object();

        ws.MessageReceived += msg =>
        {
            lock (outputLock)
            {
                if (active is not null && msg.ConversationId == active.Id)
                {
                    string who = msg.SenderUserId == auth.User.Id ? "You" : msg.SenderDisplayName;
                    Console.WriteLine($"[{msg.CreatedAtUtc.ToLocalTime():HH:mm}] {who}: {msg.Text}");
                }
                else if (msg.SenderUserId != auth.User.Id)
                {
                    Console.WriteLine($"* New message from @{msg.SenderUsername}: {msg.Text}");
                }
            }
        };

        ws.Disconnected += reason =>
        {
            lock (outputLock)
            {
                Console.WriteLine($"* Disconnected: {reason}");
            }
        };

        await ws.ConnectAsync(ct).ConfigureAwait(false);
        PrintConversations(conversations);

        while (!ct.IsCancellationRequested)
        {
            string? line = Console.ReadLine();
            if (line is null)
            {
                break;
            }

            string trimmed = line.Trim();
            if (trimmed.Length == 0)
            {
                continue;
            }

            if (trimmed.StartsWith('/'))
            {
                bool shouldQuit = await HandleCommandAsync(trimmed, api, auth.User, () => active, c => active = c, () => conversations, list => conversations = list, ct)
                    .ConfigureAwait(false);
                if (shouldQuit)
                {
                    break;
                }

                continue;
            }

            if (active is null)
            {
                Console.WriteLine("* No active chat. Use /chats, /open <n>, /dm <username>, or /group <title>.");
                continue;
            }

            try
            {
                await ws.SendMessageAsync(active.Id, Guid.NewGuid().ToString("N"), trimmed, ct).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"* Failed to send: {ex.Message}");
            }
        }

        try
        {
            await api.LogoutAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch
        {
        }

        return 0;
    }

    private static async Task<bool> HandleCommandAsync(
        string input,
        MessengerApiClient api,
        UserDto me,
        Func<ConversationDto?> getActive,
        Action<ConversationDto?> setActive,
        Func<List<ConversationDto>> getConversations,
        Action<List<ConversationDto>> setConversations,
        CancellationToken ct)
    {
        string[] parts = input.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
        string cmd = parts[0].ToLowerInvariant();
        string arg = parts.Length > 1 ? parts[1].Trim() : string.Empty;

        try
        {
            switch (cmd)
            {
                case "/help":
                    Console.WriteLine("""
                        Commands:
                          /chats           List your conversations
                          /open <number>   Open conversation by number from /chats
                          /dm <username>   Start or open a direct chat
                          /group <title>   Create a new group chat
                          /add <username>  Add a user to the active group
                          /members         List members of the active chat
                          /leave           Leave the active chat
                          /quit            Logout and exit
                        """);
                    return false;

                case "/chats":
                {
                    List<ConversationDto> list = await api.GetConversationsAsync(ct).ConfigureAwait(false);
                    setConversations(list);
                    PrintConversations(list);
                    return false;
                }

                case "/open":
                {
                    List<ConversationDto> list = getConversations();
                    if (!int.TryParse(arg, out int index) || index < 1 || index > list.Count)
                    {
                        Console.WriteLine("* Invalid chat number. Use /chats first.");
                        return false;
                    }

                    ConversationDto selected = list[index - 1];
                    setActive(selected);
                    await ShowRecentHistoryAsync(api, selected, me.Id, ct).ConfigureAwait(false);
                    return false;
                }

                case "/dm":
                {
                    if (string.IsNullOrWhiteSpace(arg))
                    {
                        Console.WriteLine("* Usage: /dm <username>");
                        return false;
                    }

                    List<UserDto> users = await api.SearchUsersAsync(arg, ct).ConfigureAwait(false);
                    string targetName = arg.TrimStart('@').ToLowerInvariant();
                    UserDto? target = users.FirstOrDefault(u => u.Username == targetName) ?? users.FirstOrDefault();
                    if (target is null)
                    {
                        Console.WriteLine($"* User '{arg}' not found.");
                        return false;
                    }

                    ConversationDto dm = await api.CreateOrOpenDirectAsync(target.Id, ct).ConfigureAwait(false);
                    setActive(dm);
                    await ShowRecentHistoryAsync(api, dm, me.Id, ct).ConfigureAwait(false);
                    return false;
                }

                case "/group":
                {
                    if (string.IsNullOrWhiteSpace(arg))
                    {
                        Console.WriteLine("* Usage: /group <title>");
                        return false;
                    }

                    ConversationDto group = await api.CreateGroupAsync(arg, Array.Empty<Guid>(), ct).ConfigureAwait(false);
                    setActive(group);
                    Console.WriteLine($"* Created group '{group.Title}'. Add people with /add <username>.");
                    return false;
                }

                case "/add":
                {
                    ConversationDto? active = getActive();
                    if (active is null || active.Type != ConversationTypes.Group)
                    {
                        Console.WriteLine("* Open a group chat first.");
                        return false;
                    }

                    List<UserDto> users = await api.SearchUsersAsync(arg, ct).ConfigureAwait(false);
                    string targetName = arg.TrimStart('@').ToLowerInvariant();
                    UserDto? target = users.FirstOrDefault(u => u.Username == targetName) ?? users.FirstOrDefault();
                    if (target is null)
                    {
                        Console.WriteLine($"* User '{arg}' not found.");
                        return false;
                    }

                    await api.AddMemberAsync(active.Id, target.Id, ct).ConfigureAwait(false);
                    Console.WriteLine($"* Added @{target.Username} to '{active.Title}'.");
                    return false;
                }

                case "/members":
                {
                    ConversationDto? active = getActive();
                    if (active is null)
                    {
                        Console.WriteLine("* No active chat.");
                        return false;
                    }

                    List<ConversationMemberDto> members = await api.GetMembersAsync(active.Id, ct).ConfigureAwait(false);
                    foreach (ConversationMemberDto m in members)
                    {
                        Console.WriteLine($"  - {m.DisplayName} (@{m.Username}) [{m.Role}] {(m.IsOnline ? "online" : "offline")}");
                    }

                    return false;
                }

                case "/leave":
                {
                    ConversationDto? active = getActive();
                    if (active is null)
                    {
                        Console.WriteLine("* No active chat.");
                        return false;
                    }

                    await api.RemoveMemberAsync(active.Id, me.Id, ct).ConfigureAwait(false);
                    Console.WriteLine($"* Left '{active.Title}'.");
                    setActive(null);
                    return false;
                }

                case "/quit":
                case "/exit":
                case "/logout":
                    return true;

                default:
                    Console.WriteLine($"* Unknown command '{cmd}'. Type /help.");
                    return false;
            }
        }
        catch (ApiException ex)
        {
            Console.WriteLine($"* Error: {ex.Message}");
            return false;
        }
    }

    private static void PrintConversations(IReadOnlyList<ConversationDto> conversations)
    {
        if (conversations.Count == 0)
        {
            Console.WriteLine("* No chats yet. Use /dm <username> or /group <title>.");
            return;
        }

        Console.WriteLine("* Chats:");
        for (int i = 0; i < conversations.Count; i++)
        {
            ConversationDto c = conversations[i];
            string kind = c.Type == ConversationTypes.Group ? "Group" : "DM";
            string unread = c.UnreadCount > 0 ? $" ({c.UnreadCount} unread)" : string.Empty;
            Console.WriteLine($"  [{i + 1}] {c.Title} [{kind}]{unread}");
        }
    }

    private static async Task ShowRecentHistoryAsync(MessengerApiClient api, ConversationDto conversation, Guid myId, CancellationToken ct)
    {
        Console.WriteLine($"* Opened '{conversation.Title}'.");
        MessagePageResponse page = await api.GetMessagesAsync(conversation.Id, ct: ct).ConfigureAwait(false);
        foreach (MessageDto m in page.Messages)
        {
            string who = m.SenderUserId == myId ? "You" : m.SenderDisplayName;
            Console.WriteLine($"[{m.CreatedAtUtc.ToLocalTime():HH:mm}] {who}: {m.Text}");
        }

        if (page.Messages.Count > 0)
        {
            await api.MarkReadAsync(conversation.Id, page.Messages[^1].Id, ct).ConfigureAwait(false);
        }
    }

    private static string? ReadMaskedPassword(string prompt)
    {
        Console.Write(prompt);
        if (Console.IsInputRedirected)
        {
            return Console.In.ReadLine();
        }

        var buffer = new StringBuilder();
        while (true)
        {
            ConsoleKeyInfo key = Console.ReadKey(intercept: true);
            if (key.Key == ConsoleKey.Enter)
            {
                Console.WriteLine();
                return buffer.ToString();
            }

            if (key.Key == ConsoleKey.Backspace && buffer.Length > 0)
            {
                buffer.Length--;
                continue;
            }

            if ((key.Key == ConsoleKey.C && (key.Modifiers & ConsoleModifiers.Control) != 0) || key.KeyChar == '\u0003')
            {
                Console.WriteLine();
                return null;
            }

            if (key.KeyChar != '\0' && !char.IsControl(key.KeyChar))
            {
                buffer.Append(key.KeyChar);
            }
        }
    }
}
