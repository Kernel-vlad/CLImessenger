using CliMessenger.Relay.Data;
using CliMessenger.V2;
using Microsoft.EntityFrameworkCore;

namespace CliMessenger.Relay.Services;

public sealed record ServiceResult<T>(bool Succeeded, T? Value, string? Error, int StatusCode = 200);

public sealed record SendMessageOutcome(MessageDto Message, IReadOnlyList<Guid> MemberIds, bool WasDuplicate);

public sealed class MessengerService
{
    private readonly MessengerDbContext _db;
    private readonly ConnectionHub _hub;

    public MessengerService(MessengerDbContext db, ConnectionHub hub)
    {
        _db = db;
        _hub = hub;
    }

    public async Task<List<UserDto>> SearchUsersAsync(string query, Guid currentUserId, CancellationToken ct)
    {
        string normalized = (query ?? string.Empty).Trim().TrimStart('@').ToLowerInvariant();
        if (normalized.Length == 0)
        {
            return new List<UserDto>();
        }

        List<UserEntity> users = await _db.Users
            .Where(u => u.Id != currentUserId
                && (u.Username.Contains(normalized) || u.DisplayName.ToLower().Contains(normalized)))
            .OrderBy(u => u.Username)
            .Take(20)
            .ToListAsync(ct)
            .ConfigureAwait(false);

        return users
            .Select(u => new UserDto(u.Id, u.Username, u.DisplayName, _hub.IsOnline(u.Id)))
            .ToList();
    }

    public async Task<List<ConversationDto>> GetConversationsAsync(Guid userId, CancellationToken ct)
    {
        List<Guid> conversationIds = await _db.ConversationMembers
            .Where(m => m.UserId == userId)
            .Select(m => m.ConversationId)
            .ToListAsync(ct)
            .ConfigureAwait(false);

        var result = new List<ConversationDto>(conversationIds.Count);
        foreach (Guid conversationId in conversationIds)
        {
            ConversationDto? dto = await BuildConversationDtoAsync(conversationId, userId, ct).ConfigureAwait(false);
            if (dto is not null)
            {
                result.Add(dto);
            }
        }

        return result
            .OrderByDescending(c => c.LastMessage?.CreatedAtUtc ?? c.CreatedAtUtc)
            .ToList();
    }

    public async Task<ServiceResult<ConversationDto>> CreateOrOpenDirectAsync(
        Guid currentUserId,
        Guid targetUserId,
        CancellationToken ct)
    {
        if (targetUserId == Guid.Empty || targetUserId == currentUserId)
        {
            return new ServiceResult<ConversationDto>(false, null, "Choose another user to message.", StatusCodes.Status400BadRequest);
        }

        bool targetExists = await _db.Users.AnyAsync(u => u.Id == targetUserId, ct).ConfigureAwait(false);
        if (!targetExists)
        {
            return new ServiceResult<ConversationDto>(false, null, "User not found.", StatusCodes.Status404NotFound);
        }

        List<Guid> myDirectIds = await _db.ConversationMembers
            .Where(m => m.UserId == currentUserId && m.Conversation.Type == ConversationTypes.Direct)
            .Select(m => m.ConversationId)
            .ToListAsync(ct)
            .ConfigureAwait(false);

        if (myDirectIds.Count > 0)
        {
            Guid existingId = await _db.ConversationMembers
                .Where(m => myDirectIds.Contains(m.ConversationId) && m.UserId == targetUserId)
                .Select(m => m.ConversationId)
                .FirstOrDefaultAsync(ct)
                .ConfigureAwait(false);

            if (existingId != Guid.Empty)
            {
                ConversationDto existingDto = (await BuildConversationDtoAsync(existingId, currentUserId, ct).ConfigureAwait(false))!;
                return new ServiceResult<ConversationDto>(true, existingDto, null, StatusCodes.Status200OK);
            }
        }

        DateTimeOffset now = DateTimeOffset.UtcNow;
        var conversation = new ConversationEntity
        {
            Id = Guid.NewGuid(),
            Type = ConversationTypes.Direct,
            Title = string.Empty,
            CreatedByUserId = currentUserId,
            CreatedAtUtc = now,
        };

        _db.Conversations.Add(conversation);
        _db.ConversationMembers.AddRange(
            new ConversationMemberEntity { ConversationId = conversation.Id, UserId = currentUserId, Role = MemberRoles.Member, JoinedAtUtc = now },
            new ConversationMemberEntity { ConversationId = conversation.Id, UserId = targetUserId, Role = MemberRoles.Member, JoinedAtUtc = now });
        await _db.SaveChangesAsync(ct).ConfigureAwait(false);

        ConversationDto dto = (await BuildConversationDtoAsync(conversation.Id, currentUserId, ct).ConfigureAwait(false))!;
        await _hub.BroadcastToUsersAsync(
            new[] { currentUserId, targetUserId },
            new WsEnvelope { Type = WsEventTypes.ConversationCreated, ConversationId = conversation.Id, Conversation = dto },
            ct: ct).ConfigureAwait(false);

        return new ServiceResult<ConversationDto>(true, dto, null, StatusCodes.Status201Created);
    }

    public async Task<ServiceResult<ConversationDto>> CreateGroupAsync(
        Guid currentUserId,
        CreateGroupRequest request,
        CancellationToken ct)
    {
        if (!V2Validators.TryNormalizeGroupTitle(request.Title, out string title, out string titleError))
        {
            return new ServiceResult<ConversationDto>(false, null, titleError, StatusCodes.Status400BadRequest);
        }

        var memberIds = (request.MemberUserIds ?? Array.Empty<Guid>())
            .Where(id => id != Guid.Empty && id != currentUserId)
            .Distinct()
            .ToList();

        if (memberIds.Count > 0)
        {
            int foundCount = await _db.Users.CountAsync(u => memberIds.Contains(u.Id), ct).ConfigureAwait(false);
            if (foundCount != memberIds.Count)
            {
                return new ServiceResult<ConversationDto>(false, null, "One or more selected users do not exist.", StatusCodes.Status400BadRequest);
            }
        }

        DateTimeOffset now = DateTimeOffset.UtcNow;
        var conversation = new ConversationEntity
        {
            Id = Guid.NewGuid(),
            Type = ConversationTypes.Group,
            Title = title,
            CreatedByUserId = currentUserId,
            CreatedAtUtc = now,
        };

        _db.Conversations.Add(conversation);
        _db.ConversationMembers.Add(new ConversationMemberEntity
        {
            ConversationId = conversation.Id,
            UserId = currentUserId,
            Role = MemberRoles.Owner,
            JoinedAtUtc = now,
        });

        foreach (Guid memberId in memberIds)
        {
            _db.ConversationMembers.Add(new ConversationMemberEntity
            {
                ConversationId = conversation.Id,
                UserId = memberId,
                Role = MemberRoles.Member,
                JoinedAtUtc = now,
            });
        }

        await _db.SaveChangesAsync(ct).ConfigureAwait(false);

        ConversationDto dto = (await BuildConversationDtoAsync(conversation.Id, currentUserId, ct).ConfigureAwait(false))!;
        var allMembers = memberIds.Append(currentUserId).ToList();
        await _hub.BroadcastToUsersAsync(
            allMembers,
            new WsEnvelope { Type = WsEventTypes.ConversationCreated, ConversationId = conversation.Id, Conversation = dto },
            ct: ct).ConfigureAwait(false);

        return new ServiceResult<ConversationDto>(true, dto, null, StatusCodes.Status201Created);
    }

    public async Task<ServiceResult<List<ConversationMemberDto>>> GetMembersAsync(
        Guid conversationId,
        Guid currentUserId,
        CancellationToken ct)
    {
        bool isMember = await _db.ConversationMembers
            .AnyAsync(m => m.ConversationId == conversationId && m.UserId == currentUserId, ct)
            .ConfigureAwait(false);

        if (!isMember)
        {
            return new ServiceResult<List<ConversationMemberDto>>(false, null, "Access denied.", StatusCodes.Status403Forbidden);
        }

        List<ConversationMemberEntity> members = await _db.ConversationMembers
            .Include(m => m.User)
            .Where(m => m.ConversationId == conversationId)
            .OrderBy(m => m.User.Username)
            .ToListAsync(ct)
            .ConfigureAwait(false);

        List<ConversationMemberDto> dtos = members
            .Select(m => new ConversationMemberDto(
                m.UserId,
                m.User.Username,
                m.User.DisplayName,
                m.Role,
                _hub.IsOnline(m.UserId),
                m.LastReadMessageId))
            .ToList();

        return new ServiceResult<List<ConversationMemberDto>>(true, dtos, null);
    }

    public async Task<ServiceResult<ConversationMemberDto>> AddMemberAsync(
        Guid conversationId,
        Guid currentUserId,
        Guid targetUserId,
        CancellationToken ct)
    {
        ConversationEntity? conversation = await _db.Conversations
            .Include(c => c.Members)
            .FirstOrDefaultAsync(c => c.Id == conversationId, ct)
            .ConfigureAwait(false);

        if (conversation is null)
        {
            return new ServiceResult<ConversationMemberDto>(false, null, "Conversation not found.", StatusCodes.Status404NotFound);
        }

        if (conversation.Type != ConversationTypes.Group)
        {
            return new ServiceResult<ConversationMemberDto>(false, null, "Cannot add members to a direct chat.", StatusCodes.Status400BadRequest);
        }

        ConversationMemberEntity? actor = conversation.Members.FirstOrDefault(m => m.UserId == currentUserId);
        if (actor is null || actor.Role is not (MemberRoles.Owner or MemberRoles.Admin))
        {
            return new ServiceResult<ConversationMemberDto>(false, null, "Only group owners or admins can add members.", StatusCodes.Status403Forbidden);
        }

        if (conversation.Members.Any(m => m.UserId == targetUserId))
        {
            return new ServiceResult<ConversationMemberDto>(false, null, "User is already a member.", StatusCodes.Status409Conflict);
        }

        UserEntity? targetUser = await _db.Users.FirstOrDefaultAsync(u => u.Id == targetUserId, ct).ConfigureAwait(false);
        if (targetUser is null)
        {
            return new ServiceResult<ConversationMemberDto>(false, null, "User not found.", StatusCodes.Status404NotFound);
        }

        var member = new ConversationMemberEntity
        {
            ConversationId = conversationId,
            UserId = targetUserId,
            Role = MemberRoles.Member,
            JoinedAtUtc = DateTimeOffset.UtcNow,
        };
        _db.ConversationMembers.Add(member);
        await _db.SaveChangesAsync(ct).ConfigureAwait(false);

        var dto = new ConversationMemberDto(
            targetUser.Id,
            targetUser.Username,
            targetUser.DisplayName,
            member.Role,
            _hub.IsOnline(targetUser.Id),
            0);

        List<Guid> notifyIds = conversation.Members.Select(m => m.UserId).Append(targetUserId).Distinct().ToList();
        await _hub.BroadcastToUsersAsync(
            notifyIds,
            new WsEnvelope { Type = WsEventTypes.MemberJoined, ConversationId = conversationId, UserId = targetUserId, Member = dto },
            ct: ct).ConfigureAwait(false);

        return new ServiceResult<ConversationMemberDto>(true, dto, null, StatusCodes.Status201Created);
    }

    public async Task<ServiceResult<bool>> RemoveMemberAsync(
        Guid conversationId,
        Guid currentUserId,
        Guid targetUserId,
        CancellationToken ct)
    {
        ConversationEntity? conversation = await _db.Conversations
            .Include(c => c.Members)
            .FirstOrDefaultAsync(c => c.Id == conversationId, ct)
            .ConfigureAwait(false);

        if (conversation is null)
        {
            return new ServiceResult<bool>(false, false, "Conversation not found.", StatusCodes.Status404NotFound);
        }

        ConversationMemberEntity? actor = conversation.Members.FirstOrDefault(m => m.UserId == currentUserId);
        if (actor is null)
        {
            return new ServiceResult<bool>(false, false, "Access denied.", StatusCodes.Status403Forbidden);
        }

        bool isSelfLeave = currentUserId == targetUserId;
        if (!isSelfLeave && (conversation.Type != ConversationTypes.Group || actor.Role is not (MemberRoles.Owner or MemberRoles.Admin)))
        {
            return new ServiceResult<bool>(false, false, "Not allowed to remove this member.", StatusCodes.Status403Forbidden);
        }

        ConversationMemberEntity? target = conversation.Members.FirstOrDefault(m => m.UserId == targetUserId);
        if (target is null)
        {
            return new ServiceResult<bool>(false, false, "Member not found.", StatusCodes.Status404NotFound);
        }

        List<Guid> notifyIds = conversation.Members.Select(m => m.UserId).ToList();
        _db.ConversationMembers.Remove(target);

        if (conversation.Type == ConversationTypes.Group && target.Role == MemberRoles.Owner)
        {
            ConversationMemberEntity? nextOwner = conversation.Members
                .Where(m => m.UserId != targetUserId)
                .OrderBy(m => m.JoinedAtUtc)
                .FirstOrDefault();

            if (nextOwner is not null)
            {
                nextOwner.Role = MemberRoles.Owner;
            }
            else
            {
                _db.Conversations.Remove(conversation);
            }
        }

        await _db.SaveChangesAsync(ct).ConfigureAwait(false);

        await _hub.BroadcastToUsersAsync(
            notifyIds,
            new WsEnvelope { Type = WsEventTypes.MemberLeft, ConversationId = conversationId, UserId = targetUserId },
            ct: ct).ConfigureAwait(false);

        return new ServiceResult<bool>(true, true, null);
    }

    public async Task<ServiceResult<SendMessageOutcome>> SendMessageAsync(
        Guid conversationId,
        Guid senderUserId,
        string clientMessageId,
        string text,
        CancellationToken ct)
    {
        string normalizedText = (text ?? string.Empty).Trim();
        if (normalizedText.Length == 0 || normalizedText.Length > V2Constants.MaxMessageLength)
        {
            return new ServiceResult<SendMessageOutcome>(
                false,
                null,
                $"Message must be between 1 and {V2Constants.MaxMessageLength} characters.",
                StatusCodes.Status400BadRequest);
        }

        string safeClientId = string.IsNullOrWhiteSpace(clientMessageId)
            ? Guid.NewGuid().ToString("N")
            : clientMessageId.Trim();
        if (safeClientId.Length > V2Constants.MaxClientMessageIdLength)
        {
            safeClientId = safeClientId[..V2Constants.MaxClientMessageIdLength];
        }

        List<Guid> memberIds = await _db.ConversationMembers
            .Where(m => m.ConversationId == conversationId)
            .Select(m => m.UserId)
            .ToListAsync(ct)
            .ConfigureAwait(false);

        if (!memberIds.Contains(senderUserId))
        {
            return new ServiceResult<SendMessageOutcome>(false, null, "Access denied.", StatusCodes.Status403Forbidden);
        }

        MessageEntity? existing = await _db.Messages
            .Include(m => m.Sender)
            .FirstOrDefaultAsync(m => m.ConversationId == conversationId && m.ClientMessageId == safeClientId, ct)
            .ConfigureAwait(false);

        if (existing is not null)
        {
            return new ServiceResult<SendMessageOutcome>(
                true,
                new SendMessageOutcome(ToMessageDto(existing), memberIds, WasDuplicate: true),
                null);
        }

        UserEntity sender = await _db.Users.FirstAsync(u => u.Id == senderUserId, ct).ConfigureAwait(false);
        var message = new MessageEntity
        {
            ConversationId = conversationId,
            SenderUserId = senderUserId,
            Sender = sender,
            ClientMessageId = safeClientId,
            Text = normalizedText,
            CreatedAtUtc = DateTimeOffset.UtcNow,
        };

        _db.Messages.Add(message);
        await _db.SaveChangesAsync(ct).ConfigureAwait(false);

        ConversationMemberEntity senderMember = await _db.ConversationMembers
            .FirstAsync(m => m.ConversationId == conversationId && m.UserId == senderUserId, ct)
            .ConfigureAwait(false);
        if (senderMember.LastReadMessageId < message.Id)
        {
            senderMember.LastReadMessageId = message.Id;
            await _db.SaveChangesAsync(ct).ConfigureAwait(false);
        }

        return new ServiceResult<SendMessageOutcome>(
            true,
            new SendMessageOutcome(ToMessageDto(message), memberIds, WasDuplicate: false),
            null);
    }

    public async Task<ServiceResult<MessagePageResponse>> GetMessagesAsync(
        Guid conversationId,
        Guid currentUserId,
        long? beforeMessageId,
        int limit,
        CancellationToken ct)
    {
        bool isMember = await _db.ConversationMembers
            .AnyAsync(m => m.ConversationId == conversationId && m.UserId == currentUserId, ct)
            .ConfigureAwait(false);

        if (!isMember)
        {
            return new ServiceResult<MessagePageResponse>(false, null, "Access denied.", StatusCodes.Status403Forbidden);
        }

        int pageSize = Math.Clamp(limit <= 0 ? V2Constants.DefaultPageSize : limit, 1, V2Constants.MaxPageSize);

        IQueryable<MessageEntity> query = _db.Messages
            .Include(m => m.Sender)
            .Where(m => m.ConversationId == conversationId);

        if (beforeMessageId.HasValue && beforeMessageId.Value > 0)
        {
            query = query.Where(m => m.Id < beforeMessageId.Value);
        }

        List<MessageEntity> rows = await query
            .OrderByDescending(m => m.Id)
            .Take(pageSize + 1)
            .ToListAsync(ct)
            .ConfigureAwait(false);

        bool hasMore = rows.Count > pageSize;
        if (hasMore)
        {
            rows.RemoveAt(rows.Count - 1);
        }

        rows.Reverse();
        List<MessageDto> dtos = rows.Select(ToMessageDto).ToList();
        return new ServiceResult<MessagePageResponse>(true, new MessagePageResponse(dtos, hasMore), null);
    }

    public async Task<ServiceResult<List<Guid>>> MarkReadAsync(
        Guid conversationId,
        Guid currentUserId,
        long messageId,
        CancellationToken ct)
    {
        ConversationMemberEntity? member = await _db.ConversationMembers
            .FirstOrDefaultAsync(m => m.ConversationId == conversationId && m.UserId == currentUserId, ct)
            .ConfigureAwait(false);

        if (member is null)
        {
            return new ServiceResult<List<Guid>>(false, null, "Access denied.", StatusCodes.Status403Forbidden);
        }

        if (messageId > member.LastReadMessageId)
        {
            member.LastReadMessageId = messageId;
            await _db.SaveChangesAsync(ct).ConfigureAwait(false);
        }

        List<Guid> memberIds = await _db.ConversationMembers
            .Where(m => m.ConversationId == conversationId)
            .Select(m => m.UserId)
            .ToListAsync(ct)
            .ConfigureAwait(false);

        return new ServiceResult<List<Guid>>(true, memberIds, null);
    }

    public async Task<List<Guid>> GetMemberIdsAsync(Guid conversationId, CancellationToken ct)
    {
        return await _db.ConversationMembers
            .Where(m => m.ConversationId == conversationId)
            .Select(m => m.UserId)
            .ToListAsync(ct)
            .ConfigureAwait(false);
    }

    public async Task<List<Guid>> GetRelatedOnlineUsersAsync(Guid userId, CancellationToken ct)
    {
        List<Guid> conversationIds = await _db.ConversationMembers
            .Where(m => m.UserId == userId)
            .Select(m => m.ConversationId)
            .ToListAsync(ct)
            .ConfigureAwait(false);

        if (conversationIds.Count == 0)
        {
            return new List<Guid>();
        }

        return await _db.ConversationMembers
            .Where(m => conversationIds.Contains(m.ConversationId) && m.UserId != userId)
            .Select(m => m.UserId)
            .Distinct()
            .ToListAsync(ct)
            .ConfigureAwait(false);
    }

    private async Task<ConversationDto?> BuildConversationDtoAsync(Guid conversationId, Guid viewerUserId, CancellationToken ct)
    {
        ConversationEntity? conversation = await _db.Conversations
            .Include(c => c.Members)
            .ThenInclude(m => m.User)
            .FirstOrDefaultAsync(c => c.Id == conversationId, ct)
            .ConfigureAwait(false);

        if (conversation is null)
        {
            return null;
        }

        ConversationMemberEntity? viewer = conversation.Members.FirstOrDefault(m => m.UserId == viewerUserId);
        if (viewer is null)
        {
            return null;
        }

        MessageEntity? lastMsg = await _db.Messages
            .Include(m => m.Sender)
            .Where(m => m.ConversationId == conversationId)
            .OrderByDescending(m => m.Id)
            .FirstOrDefaultAsync(ct)
            .ConfigureAwait(false);

        int unreadCount = await _db.Messages
            .CountAsync(
                m => m.ConversationId == conversationId
                    && m.Id > viewer.LastReadMessageId
                    && m.SenderUserId != viewerUserId,
                ct)
            .ConfigureAwait(false);

        List<ConversationMemberDto> members = conversation.Members
            .OrderBy(m => m.User.Username)
            .Select(m => new ConversationMemberDto(
                m.UserId,
                m.User.Username,
                m.User.DisplayName,
                m.Role,
                _hub.IsOnline(m.UserId),
                m.LastReadMessageId))
            .ToList();

        string title = conversation.Type == ConversationTypes.Direct
            ? members.FirstOrDefault(m => m.UserId != viewerUserId)?.DisplayName ?? "Direct chat"
            : conversation.Title;

        return new ConversationDto(
            conversation.Id,
            conversation.Type,
            title,
            members.Count,
            unreadCount,
            lastMsg is null ? null : ToMessageDto(lastMsg),
            members,
            conversation.CreatedAtUtc);
    }

    private static MessageDto ToMessageDto(MessageEntity message)
    {
        return new MessageDto(
            message.Id,
            message.ConversationId,
            message.SenderUserId,
            message.Sender.Username,
            message.Sender.DisplayName,
            message.ClientMessageId,
            message.Text,
            message.CreatedAtUtc);
    }
}
