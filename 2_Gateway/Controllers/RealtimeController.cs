using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using VanAn.CoreHub.Infrastructure;
using VanAn.CoreHub.Services;
using VanAn.Gateway.Hubs;
using VanAn.Gateway.Realtime;
using VanAn.Shared.Domain;

namespace VanAn.Gateway.Controllers;

/// <summary>
/// Realtime Platform P3 (2026-09-17): module-neutral HTTP surface for the realtime platform.
///
///   POST /api/realtime/conversations/messages                          — send a message
///   GET  /api/realtime/conversations/{subjectType}/{subjectId}         — conversation history
///   POST /api/realtime/location/ping                                   — record a GPS ping
///   GET  /api/realtime/location/{subjectType}/{subjectId}/latest       — latest ping
///
/// Where <c>/api/community/chat|location/*</c> is bound to orders and to the Shipper role, these
/// endpoints take the subject as a parameter and authorize through the module's registered
/// <see cref="IRealtimeParticipantAuthorizer"/>. That is what makes
/// <c>GET .../location/Order/{orderId}/latest</c> answerable for the customer who owns the order —
/// the shipper-only role check that broke the buyer map (D2) has no place here (GW-8).
///
/// Auth: any <see cref="IRealtimeTokenValidator"/> (customer token, guest device id, staff JWT).
/// Unknown subject types are denied, not defaulted.
/// </summary>
/// T-I5 (Interaction Ecosystem I2, 2026-11-29): whole-surface rate limit —
/// per-identity partition (device/token/bearer/IP fallback), 60 req/min.
[ApiController]
[Route("api/realtime")]
[EnableRateLimiting("realtime-public")]
public class RealtimeController(
    IRealtimeMessagingService messagingService,
    ILiveLocationService liveLocationService,
    IChatService chatService,
    IRealtimeSubjectResolver subjectResolver,
    RealtimeIdentityResolver identityResolver,
    IHubContext<MessagingHub> messagingHub,
    IHubContext<TrackingHub> trackingHub,
    IVanAnDbContext dbContext,
    IServiceProvider services,
    ILogger<RealtimeController> logger,
    Services.TenantAiForwarder? aiForwarder = null) : ControllerBase
{
    private const int MaxContentLength = 2000;
    private const int DefaultHistoryTake = 100;

    private readonly IRealtimeMessagingService _messaging = messagingService;
    private readonly ILiveLocationService _liveLocation = liveLocationService;
    private readonly IChatService _chatService = chatService;
    private readonly IRealtimeSubjectResolver _subjectResolver = subjectResolver;
    private readonly RealtimeIdentityResolver _identityResolver = identityResolver;
    private readonly IHubContext<MessagingHub> _messagingHub = messagingHub;
    private readonly IHubContext<TrackingHub> _trackingHub = trackingHub;
    private readonly IVanAnDbContext _dbContext = dbContext;
    private readonly IServiceProvider _services = services;
    private readonly ILogger<RealtimeController> _logger = logger;
    private readonly Services.TenantAiForwarder? _aiForwarder = aiForwarder;

    /// <summary>Send a message to the conversation of a subject.</summary>
    [HttpPost("conversations/messages")]
    public async Task<IActionResult> SendMessage([FromBody] SendRealtimeMessageRequest body, CancellationToken ct)
    {
        var identity = await ResolveIdentityAsync(ct);
        if (identity == null)
            return Unauthorized(new { error = "Cần X-Customer-Token, X-Customer-Device-Id hoặc Bearer token." });

        if (body == null || string.IsNullOrWhiteSpace(body.Content))
            return BadRequest(new { error = "Nội dung tin nhắn không được để trống." });

        if (body.Content.Length > MaxContentLength)
            return BadRequest(new { error = $"Nội dung tin nhắn không được vượt quá {MaxContentLength} ký tự." });

        if (!TryParseSubject(body.SubjectType, body.SubjectId.ToString(), out var subjectType, out var subjectId, out var parseError))
            return parseError!;

        // I3 handoff bridge: AiSessionId must be a real session id shape — it lands on
        // Conversation.ExternalRef verbatim (as "ai-session:{sid}"), so reject anything
        // that could smuggle marker text into the link column.
        if (body.AiSessionId != null && !IsValidAiSessionId(body.AiSessionId))
            return BadRequest(new { error = "AiSessionId không hợp lệ." });

        // P5 fix (P6): a fresh Shop chat has no anchor for the authorizer — the visitor creates
        // the conversation first (create-only — existing conversations are never joined here),
        // then the authorizer gates the result. Order keeps authorize-first semantics (an
        // unauthorized caller never touches the messaging service).
        Conversation? conversation;
        if (subjectType == RealtimeSubjectType.Shop)
        {
            conversation = await GetOrEnsureShopConversationAsync(subjectId, identity, body.PeerId, body.AiSessionId, ct);
            if (conversation == null)
                return NotFound(new { error = "Chưa có cuộc trò chuyện cho chủ thể này." });
            if (!await CanAccessAsync(subjectType, subjectId, identity, ct))
                return Forbidden(subjectType, subjectId);
        }
        else
        {
            if (!await CanAccessAsync(subjectType, subjectId, identity, ct))
                return Forbidden(subjectType, subjectId);
            conversation = await GetOrEnsureConversationAsync(subjectType, subjectId, identity, ct);
            if (conversation == null)
                return NotFound(new { error = "Chưa có cuộc trò chuyện cho chủ thể này." });
        }

        // P5/P6: the shop side is a tenant, not a user — a sender's id is not a conversation
        // party by default, so every Shop sender (staff AND customer) is added as a participant
        // before the sender check below. Access was already granted by the authorizer above,
        // so this never widens it.
        // 2026-11-13 (order chat parity): order conversations predate the participant table —
        // legacy ChatService only fills the CustomerId/ShipperId pair columns. Voice context
        // verification + counterpart resolution require active ConversationParticipants rows,
        // so every authorized party registers itself and the known counterpart on send.
        // Order takes the dedicated path (it also covers the caller — incl. guest devices).
        if (subjectType == RealtimeSubjectType.Order)
            await EnsureOrderParticipantsAsync(conversation, identity, ct);
        else if (subjectType == RealtimeSubjectType.Shop || subjectType == RealtimeSubjectType.Salesman
            || identity.Kind == RealtimeIdentityKind.Device)
            await _messaging.EnsureParticipantAsync(conversation, identity.UserId, identity.RoleCode, ct);

        try
        {
            var message = await _messaging.SendMessageAsync(conversation.Id, identity.UserId, body.Content, ct);
            if (message == null)
                return NotFound(new { error = "Không tìm thấy cuộc trò chuyện." });

            // P6: the shared group carries the thread to staff (inbox). For Shop subjects,
            // per-user groups carry it to customers — 2026-11-13 fix: previously only the
            // SENDER's own group was pushed, so a staff reply never reached any customer
            // (they had to F5). Shop-role messages are visible to every non-shop participant
            // per the history filter below, so staff pushes fan out to all Customer/Guest
            // participant groups; a customer/guest message still only echoes to its sender
            // (other customers must never see it).
            await _messagingHub.Clients.Group(RealtimeGroups.Messaging(subjectType, subjectId))
                .SendAsync("ReceiveMessage", message.Id.ToString(), message.SenderId.ToString(),
                    message.Content, message.SentAt.ToString("O"), ct);
            if (subjectType == RealtimeSubjectType.Shop)
            {
                var recipientIds = identity.Kind == RealtimeIdentityKind.Staff
                    ? await _dbContext.ConversationParticipants
                        .IgnoreQueryFilters()
                        .AsNoTracking()
                        .Where(p => p.ConversationId == conversation.Id && p.IsActive
                                 && p.RoleCode != RealtimeParticipantRole.Shop)
                        .Select(p => p.ParticipantId)
                        .ToListAsync(ct)
                    : new List<Guid> { message.SenderId };

                foreach (var recipientId in recipientIds)
                {
                    await _messagingHub.Clients.Group(RealtimeGroups.MessagingUser(subjectId, recipientId))
                        .SendAsync("ReceiveMessage", message.Id.ToString(), message.SenderId.ToString(),
                            message.Content, message.SentAt.ToString("O"), ct);
                }

                // 2026-11-13: per-customer threads — staff sit in the SHARED shop group and
                // receive every thread's messages, so pushes now also carry the conversation
                // id (ReceiveMessageThread) and the panel filters to its own thread.
                // ReceiveMessage (4-arg) stays for backward compatibility with stale clients.
                await _messagingHub.Clients.Group(RealtimeGroups.Messaging(subjectType, subjectId))
                    .SendAsync("ReceiveMessageThread", conversation.Id.ToString(), message.Id.ToString(),
                        message.SenderId.ToString(), message.Content, message.SentAt.ToString("O"), ct);
                foreach (var recipientId in recipientIds)
                {
                    await _messagingHub.Clients.Group(RealtimeGroups.MessagingUser(subjectId, recipientId))
                        .SendAsync("ReceiveMessageThread", conversation.Id.ToString(), message.Id.ToString(),
                            message.SenderId.ToString(), message.Content, message.SentAt.ToString("O"), ct);
                }
            }

            return Ok(new
            {
                conversationId = conversation.Id,
                messageId = message.Id,
                sentAt = message.SentAt.ToString("O")
            });
        }
        catch (UnauthorizedAccessException)
        {
            return Forbidden(subjectType, subjectId);
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { error = ex.Message });
        }
    }

    /// <summary>Conversation history for a subject, oldest first.</summary>
    [HttpGet("conversations/{subjectType}/{subjectId}")]
    public async Task<IActionResult> GetConversation(string subjectType, string subjectId, [FromQuery] int take = DefaultHistoryTake, [FromQuery] Guid? peerId = null, CancellationToken ct = default)
    {
        var identity = await ResolveIdentityAsync(ct);
        if (identity == null)
            return Unauthorized(new { error = "Cần X-Customer-Token, X-Customer-Device-Id hoặc Bearer token." });

        if (!TryParseSubject(subjectType, subjectId, out var type, out var id, out var parseError))
            return parseError!;

        // P5 fix (P6): see SendMessage — Shop ensures (create-only) before authorizing;
        // Order authorizes first (an unauthorized caller never touches the messaging service).
        Conversation? conversation;
        if (type == RealtimeSubjectType.Shop)
        {
            conversation = await GetOrEnsureShopConversationAsync(id, identity, peerId, aiSessionId: null, ct);
            if (conversation == null)
                return NotFound(new { error = "Chưa có cuộc trò chuyện cho chủ thể này." });
            if (!await CanAccessAsync(type, id, identity, ct))
                return Forbidden(type, id);
        }
        else
        {
            if (!await CanAccessAsync(type, id, identity, ct))
                return Forbidden(type, id);
            conversation = await GetOrEnsureConversationAsync(type, id, identity, ct);
            if (conversation == null)
                return NotFound(new { error = "Chưa có cuộc trò chuyện cho chủ thể này." });
        }

        // Voice (2026-11-12): the shop thread is shared — a staff member who opens it
        // becomes a participant so voice calls can reach them. The voice resolver and
        // context verification both require an active ConversationParticipants row;
        // previously only staff who SENT a message were participants, so an owner
        // viewing the inbox could never be rung.
        if (type == RealtimeSubjectType.Shop && identity.Kind == RealtimeIdentityKind.Staff)
            await _messaging.EnsureParticipantAsync(conversation, identity.UserId, identity.RoleCode, ct);

        // Same parity fix on read: merely OPENING the order chat (customer or shipper side)
        // registers the parties so an incoming voice call can resolve a counterpart.
        if (type == RealtimeSubjectType.Order)
            await EnsureOrderParticipantsAsync(conversation, identity, ct);

        var messages = await _messaging.GetHistoryAsync(conversation.Id, take, ct);

        // P6: the shop conversation is a shared thread — a customer only sees their own messages
        // plus the shop's replies (staff participants, role Shop); staff see the whole thread.
        if (type == RealtimeSubjectType.Shop && identity.Kind != RealtimeIdentityKind.Staff)
        {
            var shopSenderIds = await _dbContext.ConversationParticipants
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(p => p.ConversationId == conversation.Id
                         && p.RoleCode == RealtimeParticipantRole.Shop && p.IsActive)
                .Select(p => p.ParticipantId)
                .ToListAsync(ct);

            messages = messages
                .Where(m => m.SenderId == identity.UserId || shopSenderIds.Contains(m.SenderId))
                .ToList();
        }

        return Ok(new
        {
            conversationId = conversation.Id,
            subjectType = type.ToString(),
            subjectId = id,
            participantId = identity.UserId,
            messages = messages.Select(m => new
            {
                id = m.Id,
                senderId = m.SenderId,
                content = m.Content,
                sentAt = m.SentAt,
                isRead = m.IsRead
            })
        });
    }

    /// <summary>
    /// P5: GET /api/realtime/shop/conversations — the shop inbox. Lists every customer
    /// conversation of the caller's shop (staff JWT tenant_id claim), newest first, with a
    /// last-message preview + resolved customer name. Customers who never opened a conversation
    /// yet simply don't appear until the first message.
    /// </summary>
    [HttpGet("shop/conversations")]
    public async Task<IActionResult> GetShopConversations(CancellationToken ct = default)
    {
        var identity = await ResolveIdentityAsync(ct);
        if (identity == null)
            return Unauthorized(new { error = "Cần Bearer token (staff)." });

        if (identity.Kind != RealtimeIdentityKind.Staff || !identity.TenantId.HasValue || identity.TenantId.Value == Guid.Empty)
            return StatusCode(403, new { error = "Chỉ chủ shop mới xem được hộp thư." });

        var shopTenantId = identity.TenantId.Value;
        var conversations = await _messaging.GetConversationsAsync(RealtimeSubjectType.Shop, shopTenantId, 100, ct);

        // Resolve customer display names in one pass (guest device ids are not Customers).
        var customerIds = conversations
            .Where(c => c.CustomerId != Guid.Empty)
            .Select(c => c.CustomerId)
            .Distinct()
            .ToList();
        var names = new Dictionary<Guid, string>();
        if (customerIds.Count > 0)
        {
            // Scalar projection only — materializing the full Customer decrypts PII
            // (EncryptedStringConverter on PhoneNumber/Email) and throws
            // CryptographicException for rows written with a legacy key ring,
            // which would 500 /api/realtime/shop/conversations (inbox).
            names = await _dbContext.Customers
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(c => customerIds.Contains(c.Id))
                .Select(c => new { c.Id, c.FullName })
                .ToDictionaryAsync(x => x.Id, x => x.FullName, ct);
        }

        var items = new List<ShopConversationItem>();
        int totalUnread = 0;
        foreach (var c in conversations)
        {
            var last = (await _messaging.GetHistoryAsync(c.Id, 1, ct)).LastOrDefault();

            // Notification Hub (2026-10-15): unread = tin của KHÁCH (không phải shop/staff) chưa đọc.
            var shopSenderIds = await _dbContext.ConversationParticipants
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(p => p.ConversationId == c.Id && p.RoleCode == RealtimeParticipantRole.Shop && p.IsActive)
                .Select(p => p.ParticipantId)
                .ToListAsync(ct);
            int unreadCount = await _dbContext.Messages
                .IgnoreQueryFilters()
                .AsNoTracking()
                .CountAsync(m => m.ConversationId == c.Id && !m.IsRead
                              && m.SenderId != identity.UserId
                              && !shopSenderIds.Contains(m.SenderId), ct);
            totalUnread += unreadCount;

            items.Add(new ShopConversationItem
            {
                ConversationId = c.Id,
                SubjectId = c.SubjectId,
                CustomerId = c.CustomerId,
                CustomerName = c.CustomerId != Guid.Empty && names.TryGetValue(c.CustomerId, out var n) ? n : null,
                LastMessage = last?.Content,
                LastMessageAt = last?.SentAt,
                LastSenderId = last?.SenderId,
                UnreadCount = unreadCount,
                // I3: handoff link — staff UI shows "Xem lịch sử AI" expander on these rows.
                HasAiContext = c.ExternalRef != null,
                AiSessionRef = c.ExternalRef
            });
        }

        return Ok(new
        {
            tenantId = shopTenantId,
            totalUnread,
            conversations = items.OrderByDescending(i => i.LastMessageAt ?? DateTime.MinValue)
        });
    }

    /// <summary>
    /// Notification Hub (2026-10-15): POST /api/realtime/shop/conversations/{conversationId}/read —
    /// shop/staff đã mở hội thoại → đánh dấu tin của khách trong hội thoại là ĐÃ ĐỌC.
    /// (Message.IsRead từng được tạo nhưng chưa nơi nào wire — issue chat stats Q1.)
    /// </summary>
    [HttpPost("shop/conversations/{conversationId:guid}/read")]
    public async Task<IActionResult> MarkShopConversationRead(Guid conversationId, CancellationToken ct = default)
    {
        var identity = await ResolveIdentityAsync(ct);
        if (identity == null)
            return Unauthorized(new { error = "Cần Bearer token (staff)." });
        if (identity.Kind != RealtimeIdentityKind.Staff || !identity.TenantId.HasValue || identity.TenantId.Value == Guid.Empty)
            return StatusCode(403, new { error = "Chỉ chủ shop mới đánh dấu đã đọc." });

        // I3 fix (pre-existing gap): the conversation must belong to the caller's tenant —
        // without this check any staff JWT could mark another shop's messages read.
        var conv = await _dbContext.Conversations
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(c => c.Id == conversationId)
            .Select(c => new { c.TenantId })
            .FirstOrDefaultAsync(ct);
        if (conv == null || conv.TenantId.Value != identity.TenantId.Value)
            return NotFound(new { error = "Không tìm thấy hội thoại." });

        var shopSenderIds = await _dbContext.ConversationParticipants
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(p => p.ConversationId == conversationId && p.RoleCode == RealtimeParticipantRole.Shop && p.IsActive)
            .Select(p => p.ParticipantId)
            .ToListAsync(ct);

        var unread = await _dbContext.Messages
            .IgnoreQueryFilters()
            .Where(m => m.ConversationId == conversationId && !m.IsRead
                     && m.SenderId != identity.UserId
                     && !shopSenderIds.Contains(m.SenderId))
            .ToListAsync(ct);

        foreach (var m in unread)
            m.MarkAsRead();
        if (unread.Count > 0)
            await _dbContext.SaveChangesAsync(ct);

        return Ok(new { conversationId, markedRead = unread.Count });
    }

    /// <summary>
    /// Interaction Ecosystem I3 (2026-11-29): GET .../shop/conversations/{id}/ai-context —
    /// staff opens the AI session linked to a handoff conversation (ExternalRef="ai-session:{sid}").
    /// Link-not-copy (T-I6): nothing was pasted into the thread; this fetches the upstream
    /// session on demand under the conversation's OWN tenant ctx — vanan-ai enforces
    /// tenant-owns-session again on its side (returns empty for cross-tenant ids).
    /// </summary>
    [HttpGet("shop/conversations/{conversationId:guid}/ai-context")]
    public async Task<IActionResult> GetShopConversationAiContext(Guid conversationId, CancellationToken ct = default)
    {
        var identity = await ResolveIdentityAsync(ct);
        if (identity == null)
            return Unauthorized(new { error = "Cần Bearer token (staff)." });
        if (identity.Kind != RealtimeIdentityKind.Staff || !identity.TenantId.HasValue || identity.TenantId.Value == Guid.Empty)
            return StatusCode(403, new { error = "Chỉ chủ shop mới xem được ngữ cảnh AI." });

        var conv = await _dbContext.Conversations
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(c => c.Id == conversationId)
            .Select(c => new { c.TenantId, c.ExternalRef })
            .FirstOrDefaultAsync(ct);
        if (conv == null || conv.TenantId.Value != identity.TenantId.Value)
            return NotFound(new { error = "Không tìm thấy hội thoại." });

        if (conv.ExternalRef is not { } externalRef || !externalRef.StartsWith("ai-session:", StringComparison.Ordinal))
            return NoContent();

        var sessionId = externalRef["ai-session:".Length..];
        if (_aiForwarder == null || !_aiForwarder.IsEnabled)
            return StatusCode(503, new { error = "Dịch vụ AI tạm thời không khả dụng." });

        var result = await _aiForwarder.GetSessionMessagesAsync(conv.TenantId.Value, sessionId, ct);
        if (result == null)
            return StatusCode(503, new { error = "Dịch vụ AI tạm thời không khả dụng." });
        if (result.StatusCode != 200 || string.IsNullOrWhiteSpace(result.Body))
            return StatusCode(result.StatusCode == 404 ? 204 : result.StatusCode);

        // Map to the minimal staff view (seam doc §4) — role + text + time only; internal
        // fields (intent/confidence/productRefs) never leave the AI service boundary.
        try
        {
            var messages = ParseAiSessionMessages(result.Body);
            // Concierge handoffs link sessions owned by the platform pseudo-tenant
            // (cross-tenant concierge carries no shop ctx) — retry under that tenant
            // when the shop-tenant lookup returns an empty session.
            if (messages.Count == 0 && conv.TenantId.Value != ConciergeController.PlatformTenantId)
            {
                var platformResult = await _aiForwarder.GetSessionMessagesAsync(
                    ConciergeController.PlatformTenantId, sessionId, ct);
                if (platformResult is { StatusCode: 200 } && !string.IsNullOrWhiteSpace(platformResult.Body))
                    messages = ParseAiSessionMessages(platformResult.Body);
            }
            return Ok(new { conversationId, aiSessionLinked = true, messages });
        }
        catch (System.Text.Json.JsonException)
        {
            return StatusCode(502, new { error = "Phản hồi AI không hợp lệ." });
        }
    }

    /// <summary>Minimal staff view of an upstream AI session — role/text/time only.</summary>
    private static List<object> ParseAiSessionMessages(string body)
    {
        using var doc = System.Text.Json.JsonDocument.Parse(body);
        var messages = new List<object>();
        if (doc.RootElement.TryGetProperty("messages", out var arr))
        {
            foreach (var m in arr.EnumerateArray())
            {
                messages.Add(new
                {
                    role = m.TryGetProperty("role", out var r) ? r.GetString() : null,
                    text = m.TryGetProperty("content", out var c) ? c.GetString() : null,
                    sentAt = m.TryGetProperty("createdAtUtc", out var t) ? t.GetString() : null
                });
            }
        }
        return messages;
    }

    private sealed class ShopConversationItem
    {
        public Guid ConversationId { get; init; }
        public Guid SubjectId { get; init; }
        public Guid CustomerId { get; init; }
        public string? CustomerName { get; init; }
        public string? LastMessage { get; init; }
        public DateTime? LastMessageAt { get; init; }
        public Guid? LastSenderId { get; init; }
        public int UnreadCount { get; init; }
        /// <summary>I3: true when the conversation carries an ExternalRef handoff link.</summary>
        public bool HasAiContext { get; init; }
        /// <summary>I3: raw link ("ai-session:{sid}") — staff-of-tenant surface only.</summary>
        public string? AiSessionRef { get; init; }
    }

    /// <summary>
    /// Interaction Ecosystem I1 (2026-11-29): GET /api/realtime/my/conversations — the customer
    /// unified inbox. Every conversation the caller is a party of, across subjects (shop chats,
    /// order threads, delivery threads…), newest-activity first, with last-message preview and
    /// per-thread unread (counterpart messages only).
    ///
    /// Threat T-I2: membership is resolved strictly — a conversation qualifies iff the caller's
    /// id (or device id, for guest→login continuity) is the legacy CustomerId pair OR an active
    /// ConversationParticipants row. No peer-supplied id is ever trusted.
    ///
    /// Query shape (no N+1 — the shop inbox's per-conversation history call is not repeated):
    ///   Q1 conversations (member filter) · Q2 grouped max(SentAt) · Q3 last-message rows at those
    ///   timestamps · Q4 grouped unread count · Q5 tenant name/slug/logo for Shop counterparts.
    /// </summary>
    [HttpGet("my/conversations")]
    public async Task<IActionResult> GetMyConversations(CancellationToken ct = default)
    {
        var identity = await ResolveIdentityAsync(ct);
        if (identity == null)
            return Unauthorized(new { error = "Cần X-Customer-Token hoặc X-Customer-Device-Id." });
        if (identity.Kind == RealtimeIdentityKind.Staff)
            return StatusCode(403, new { error = "Tài khoản shop dùng hộp thư shop (shop/conversations)." });

        var myIds = MyIds(identity);
        var myConversations = await MyConversationsAsync(myIds, ct);
        if (myConversations.Count == 0)
            return Ok(new { totalUnread = 0, conversations = Array.Empty<MyConversationItem>() });

        var convIds = myConversations.Select(c => c.Id).ToList();

        var lastAtByConv = await _dbContext.Messages
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(m => convIds.Contains(m.ConversationId))
            .GroupBy(m => m.ConversationId)
            .Select(g => new { ConversationId = g.Key, LastAt = g.Max(m => m.SentAt) })
            .ToDictionaryAsync(x => x.ConversationId, x => x.LastAt, ct);

        // Last-message content: timestamps can collide across conversations, so fetch by the
        // timestamp set then re-match per conversation in memory (bounded: ≤ a few rows/conv).
        var lastTimes = lastAtByConv.Values.Distinct().ToList();
        var lastMessages = await _dbContext.Messages
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(m => convIds.Contains(m.ConversationId) && lastTimes.Contains(m.SentAt))
            .Select(m => new { m.ConversationId, m.SentAt, m.Content, m.SenderId })
            .ToListAsync(ct);
        var lastByConv = lastMessages
            .Where(m => lastAtByConv.TryGetValue(m.ConversationId, out var t) && m.SentAt == t)
            .GroupBy(m => m.ConversationId)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(m => m.SentAt).First());

        var unreadByConv = await _dbContext.Messages
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(m => convIds.Contains(m.ConversationId) && !m.IsRead && !myIds.Contains(m.SenderId))
            .GroupBy(m => m.ConversationId)
            .Select(g => new { ConversationId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.ConversationId, x => x.Count, ct);

        // Counterpart display: Shop subject → tenant name/slug/logo (one batch).
        // (Conversation.SubjectType is stored as the enum NAME string.)
        var shopTenantIds = myConversations
            .Where(c => c.SubjectType == ShopSubject)
            .Select(c => c.SubjectId)
            .Distinct()
            .ToList();
        var shops = new Dictionary<Guid, (string Name, string? Slug, string? LogoUrl)>();
        if (shopTenantIds.Count > 0)
        {
            // TenantId VO list — the Id converter translates Contains (same pattern as GetStoreInfoMapAsync).
            var shopIdVos = shopTenantIds.Select(id => new TenantId(id)).ToList();
            var shopRows = await _dbContext.Tenants
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(t => shopIdVos.Contains(t.Id))
                .Select(t => new { t.Id, t.Name, Slug = t.Settings.Slug, LogoUrl = t.Settings.LogoUrl })
                .ToListAsync(ct);
            shops = shopRows.ToDictionary(x => x.Id.Value, x => (x.Name, x.Slug, x.LogoUrl));
        }

        // Comms matrix card #2: Salesman subject → counterpart is the OTHER party of the referral
        // (customer sees the salesman's name, salesman sees the customer's name) — a flat
        // "Tư vấn viên" label would make every thread identical on the salesman's list.
        var salesmanReferralIds = myConversations
            .Where(c => c.SubjectType == SalesmanSubject)
            .Select(c => c.SubjectId)
            .Distinct()
            .ToList();
        var salesmanNames = new Dictionary<Guid, string>();
        if (salesmanReferralIds.Count > 0)
        {
            var parties = await _dbContext.SalesReferrals
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(r => salesmanReferralIds.Contains(r.Id))
                .Select(r => new { r.Id, r.SalesmanId, r.ReferredCustomerId })
                .ToDictionaryAsync(x => x.Id, ct);

            var partyIds = parties.Values
                .SelectMany(p => new[] { p.SalesmanId, p.ReferredCustomerId ?? Guid.Empty })
                .Where(id => id != Guid.Empty)
                .Distinct()
                .ToList();
            // Scalar projection only (PII-encrypted columns — same pattern as the shop inbox).
            var names = await _dbContext.Customers
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(c => partyIds.Contains(c.Id))
                .Select(c => new { c.Id, c.FullName })
                .ToDictionaryAsync(x => x.Id, x => x.FullName, ct);

            foreach (var (referralId, p) in parties)
            {
                var counterpartId = myIds.Contains(p.SalesmanId)
                    ? p.ReferredCustomerId ?? Guid.Empty   // viewer is the salesman → show the customer
                    : p.SalesmanId;                        // viewer is the customer → show the salesman
                salesmanNames[referralId] = counterpartId != Guid.Empty
                    && names.TryGetValue(counterpartId, out var n) ? n : "Tư vấn viên";
            }
        }

        var items = myConversations
            .Select(c =>
            {
                lastByConv.TryGetValue(c.Id, out var last);
                (string Name, string? Slug, string? LogoUrl) counterpart = (DefaultCounterpartLabel(c.SubjectType), null, null);
                if (c.SubjectType == ShopSubject && shops.TryGetValue(c.SubjectId, out var shop))
                    counterpart = shop;
                else if (c.SubjectType == SalesmanSubject && salesmanNames.TryGetValue(c.SubjectId, out var partyName))
                    counterpart = (partyName, null, null);
                return new MyConversationItem
                {
                    ConversationId = c.Id,
                    SubjectType = c.SubjectType,
                    SubjectId = c.SubjectId,
                    TenantId = c.SubjectType == ShopSubject ? c.SubjectId : (Guid?)null,
                    CounterpartName = counterpart.Name,
                    CounterpartSlug = counterpart.Slug,
                    CounterpartLogoUrl = counterpart.LogoUrl,
                    LastMessage = last?.Content,
                    LastMessageAt = last?.SentAt,
                    LastSenderId = last?.SenderId,
                    UnreadCount = unreadByConv.TryGetValue(c.Id, out var u) ? u : 0
                };
            })
            .OrderByDescending(i => i.LastMessageAt ?? DateTime.MinValue)
            .Take(50)
            .ToList();

        return Ok(new
        {
            totalUnread = items.Sum(i => i.UnreadCount),
            conversations = items
        });
    }

    /// <summary>
    /// Interaction Ecosystem I1: POST /api/realtime/my/conversations/{conversationId}/read —
    /// khách mở hội thoại → đánh dấu tin của BÊN KIA là đã đọc. Membership verified first —
    /// 404 (not 403) for non-parties so the endpoint can't be used to probe conversation ids.
    /// </summary>
    [HttpPost("my/conversations/{conversationId:guid}/read")]
    public async Task<IActionResult> MarkMyConversationRead(Guid conversationId, CancellationToken ct = default)
    {
        var identity = await ResolveIdentityAsync(ct);
        if (identity == null)
            return Unauthorized(new { error = "Cần X-Customer-Token hoặc X-Customer-Device-Id." });
        if (identity.Kind == RealtimeIdentityKind.Staff)
            return StatusCode(403, new { error = "Tài khoản shop dùng hộp thư shop (shop/conversations)." });

        var myIds = MyIds(identity);
        var isParty = await _dbContext.Conversations
            .IgnoreQueryFilters()
            .AsNoTracking()
            .AnyAsync(c => c.Id == conversationId
                && (myIds.Contains(c.CustomerId)
                    || _dbContext.ConversationParticipants.Any(p =>
                        p.ConversationId == c.Id && p.IsActive && myIds.Contains(p.ParticipantId))), ct);
        if (!isParty)
            return NotFound(new { error = "Không tìm thấy cuộc trò chuyện." });

        var unread = await _dbContext.Messages
            .IgnoreQueryFilters()
            .Where(m => m.ConversationId == conversationId && !m.IsRead && !myIds.Contains(m.SenderId))
            .ToListAsync(ct);

        foreach (var m in unread)
            m.MarkAsRead();
        if (unread.Count > 0)
            await _dbContext.SaveChangesAsync(ct);

        return Ok(new { conversationId, markedRead = unread.Count });
    }

    /// <summary>
    /// Interaction Ecosystem I4 (2026-11-29): POST /api/realtime/conversations/{id}/actions —
    /// record a conversation→action attribution link (v1 allowlist: "booking"). Participant-only
    /// (T-I2): the caller must be a party of the conversation, non-party → 404 without leaking
    /// existence. The actionRef is verify-exists'd against the conversation's tenant so fake
    /// refs cannot pollute the Conversation-to-Transaction KPI (Q-I4-4). Dedupe via unique
    /// (ConversationId, ActionType, ActionRef) → created=false without a second system message.
    /// </summary>
    [HttpPost("conversations/{conversationId:guid}/actions")]
    public async Task<IActionResult> CreateConversationAction(Guid conversationId,
        [FromBody] CreateConversationActionRequest body, CancellationToken ct = default)
    {
        var identity = await ResolveIdentityAsync(ct);
        if (identity == null)
            return Unauthorized(new { error = "Cần X-Customer-Token hoặc X-Customer-Device-Id." });
        if (identity.Kind == RealtimeIdentityKind.Staff)
            return StatusCode(403, new { error = "Tài khoản shop dùng hộp thư shop (shop/conversations)." });
        if (body == null)
            return BadRequest(new { error = "Thiếu nội dung." });

        var actionType = body.ActionType?.Trim().ToLowerInvariant();
        if (actionType != ConversationActionType.Booking)
            return BadRequest(new { error = $"actionType '{body.ActionType}' chưa được hỗ trợ." });
        var actionRef = body.ActionRef?.Trim();
        if (string.IsNullOrEmpty(actionRef) || !IsValidOpaqueRef(actionRef, 128))
            return BadRequest(new { error = "actionRef không hợp lệ." });
        var actionLabel = body.Label?.Trim();
        if (actionLabel is { Length: > 200 })
            return BadRequest(new { error = "label quá dài." });

        var myIds = MyIds(identity);
        var conv = await _dbContext.Conversations
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(c => c.Id == conversationId)
            .Select(c => new { c.Id, c.TenantId, c.SubjectType, c.SubjectId, c.CustomerId })
            .FirstOrDefaultAsync(ct);
        var isParty = conv != null && (myIds.Contains(conv.CustomerId)
            || await _dbContext.ConversationParticipants
                .IgnoreQueryFilters()
                .AsNoTracking()
                .AnyAsync(p => p.ConversationId == conversationId && p.IsActive
                    && myIds.Contains(p.ParticipantId), ct));
        if (!isParty)
            return NotFound(new { error = "Không tìm thấy cuộc trò chuyện." });

        // Q-I4-4 verify-exists: the booking ref must exist under the conversation's tenant.
        var bookingExists = await _dbContext.Bookings
            .IgnoreQueryFilters()
            .AsNoTracking()
            .AnyAsync(b => b.TenantId == conv!.TenantId && b.PublicBookingCode == actionRef, ct);
        if (!bookingExists)
            return NotFound(new { error = "Không tìm thấy đặt lịch tương ứng." });

        var result = await _messaging.RecordActionLinkAsync(
            conversationId, actionType, actionRef, actionLabel, identity.UserId, ct);
        if (result == null)
            return NotFound(new { error = "Không tìm thấy cuộc trò chuyện." });

        // Broadcast the auto-posted system message like a normal customer send — the shared
        // shop group carries it to staff, the sender's user group echoes it back.
        if (result is { Created: true, SystemMessage: not null }
            && Enum.TryParse<RealtimeSubjectType>(conv!.SubjectType, out var subjectType))
        {
            var message = result.SystemMessage;
            var subjectId = conv.SubjectId;
            var sentAt = message.SentAt.ToString("O");
            await _messagingHub.Clients.Group(RealtimeGroups.Messaging(subjectType, subjectId))
                .SendAsync("ReceiveMessage", message.Id.ToString(), message.SenderId.ToString(),
                    message.Content, sentAt, ct);
            await _messagingHub.Clients.Group(RealtimeGroups.Messaging(subjectType, subjectId))
                .SendAsync("ReceiveMessageThread", conversationId.ToString(), message.Id.ToString(),
                    message.SenderId.ToString(), message.Content, sentAt, ct);
            await _messagingHub.Clients.Group(RealtimeGroups.MessagingUser(subjectId, message.SenderId))
                .SendAsync("ReceiveMessage", message.Id.ToString(), message.SenderId.ToString(),
                    message.Content, sentAt, ct);
            await _messagingHub.Clients.Group(RealtimeGroups.MessagingUser(subjectId, message.SenderId))
                .SendAsync("ReceiveMessageThread", conversationId.ToString(), message.Id.ToString(),
                    message.SenderId.ToString(), message.Content, sentAt, ct);
        }

        return Ok(new
        {
            linkId = result.Link.Id,
            actionType = result.Link.ActionType,
            actionRef = result.Link.ActionRef,
            created = result.Created
        });
    }

    /// <summary>Ids that count as "me": user id + device id (guest→login continuity).</summary>
    private static List<Guid> MyIds(RealtimeIdentity identity)
    {
        var ids = new List<Guid> { identity.UserId };
        if (identity.DeviceId.HasValue && identity.DeviceId.Value != Guid.Empty && identity.DeviceId.Value != identity.UserId)
            ids.Add(identity.DeviceId.Value);
        return ids;
    }

    private Task<List<Conversation>> MyConversationsAsync(List<Guid> myIds, CancellationToken ct)
        => _dbContext.Conversations
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(c => myIds.Contains(c.CustomerId)
                || _dbContext.ConversationParticipants.Any(p =>
                    p.ConversationId == c.Id && p.IsActive && myIds.Contains(p.ParticipantId)))
            .ToListAsync(ct);

    private const string ShopSubject = nameof(RealtimeSubjectType.Shop);
    private const string SalesmanSubject = nameof(RealtimeSubjectType.Salesman);

    /// <summary>
    /// Comms matrix card #2: participant RoleCode stamped for the salesman side of a Salesman
    /// thread. Kept as a literal here (not in Domain RealtimeParticipantRole) — Gate 5 scoped the
    /// Domain diff to the additive enum value only; the code is an opaque string either way.
    /// </summary>
    private const string SalesmanParticipantRole = "Salesman";

    private static string DefaultCounterpartLabel(string subjectType) => subjectType switch
    {
        nameof(RealtimeSubjectType.Order) => "Đơn hàng",
        nameof(RealtimeSubjectType.Delivery) => "Giao hàng",
        nameof(RealtimeSubjectType.Shipment) => "Vận đơn",
        nameof(RealtimeSubjectType.JobApplication) => "Việc làm",
        nameof(RealtimeSubjectType.Ticket) => "Hỗ trợ",
        nameof(RealtimeSubjectType.Salesman) => "Tư vấn viên",
        _ => "Trò chuyện"
    };

    private sealed class MyConversationItem
    {
        public Guid ConversationId { get; init; }
        public string SubjectType { get; init; } = string.Empty;
        public Guid SubjectId { get; init; }
        public Guid? TenantId { get; init; }
        public string? CounterpartName { get; init; }
        public string? CounterpartSlug { get; init; }
        public string? CounterpartLogoUrl { get; init; }
        public string? LastMessage { get; init; }
        public DateTime? LastMessageAt { get; init; }
        public Guid? LastSenderId { get; init; }
        public int UnreadCount { get; init; }
    }

    /// <summary>Record a GPS ping for a subject and push it to the subject's tracking group.</summary>
    [HttpPost("location/ping")]
    public async Task<IActionResult> RecordPing([FromBody] RealtimePingRequest body, CancellationToken ct)
    {
        var identity = await ResolveIdentityAsync(ct);
        if (identity == null)
            return Unauthorized(new { error = "Cần X-Customer-Token, X-Customer-Device-Id hoặc Bearer token." });

        if (body == null)
            return BadRequest(new { error = "Dữ liệu không hợp lệ." });

        if (!TryParseSubject(body.SubjectType, body.SubjectId.ToString(), out var type, out var id, out var parseError))
            return parseError!;

        if (body.Lat is < -90 or > 90 || body.Lng is < -180 or > 180)
            return BadRequest(new { error = "Tọa độ không hợp lệ." });

        // (0, 0) is the Gulf of Guinea, not a location — it is what an unset/default coordinate looks
        // like and it silently centres maps in the ocean (D8). Reject it instead of persisting noise.
        if (body.Lat == 0 && body.Lng == 0)
            return BadRequest(new { error = "Tọa độ không hợp lệ. Vui lòng bật GPS." });

        if (!await CanAccessAsync(type, id, identity, ct))
            return Forbidden(type, id);

        var tenantId = await _subjectResolver.ResolveTenantAsync(type, id, ct);
        if (tenantId == null)
            return BadRequest(new { error = $"Không xác định được chủ thể {type}/{id}." });

        var ping = await _liveLocation.RecordPingAsync(tenantId, type, id, identity.UserId, body.Lat, body.Lng, ct);
        if (ping == null)
            return BadRequest(new { error = "Không ghi được vị trí." });

        await _trackingHub.Clients.Group(RealtimeGroups.Tracking(type, id))
            .SendAsync("LocationUpdate", id.ToString(), body.Lat, body.Lng, ping.RecordedAt.ToString("O"), ct);

        return Ok(new { recordedAt = ping.RecordedAt.ToString("O") });
    }

    /// <summary>
    /// Latest known position of a subject. Returns nulls (not 404) when nothing has been recorded yet,
    /// so a caller can render "not moving yet" without treating it as a failure.
    /// </summary>
    [HttpGet("location/{subjectType}/{subjectId}/latest")]
    public async Task<IActionResult> GetLatestLocation(string subjectType, string subjectId, CancellationToken ct)
    {
        var identity = await ResolveIdentityAsync(ct);
        if (identity == null)
            return Unauthorized(new { error = "Cần X-Customer-Token, X-Customer-Device-Id hoặc Bearer token." });

        if (!TryParseSubject(subjectType, subjectId, out var type, out var id, out var parseError))
            return parseError!;

        if (!await CanAccessAsync(type, id, identity, ct))
            return Forbidden(type, id);

        var ping = await _liveLocation.GetLatestAsync(type, id, ct);

        return Ok(new
        {
            subjectType = type.ToString(),
            subjectId = id,
            lat = ping?.Latitude,
            lng = ping?.Longitude,
            trackerId = ping?.TrackerId,
            recordedAt = ping?.RecordedAt
        });
    }

    /// <summary>
    /// Find a subject's conversation — or create it when the subject is an Order and it does not
    /// exist yet. Order conversations are created lazily by the legacy adapter
    /// (<see cref="IChatService.GetOrCreateConversationAsync"/>) — a fresh order has no
    /// conversation until a party opens chat, and the placeholder ShipperId is filled in when the
    /// shipper accepts (P4; GW-6 keeps IChatService as the order adapter).
    /// Shop conversations go through <see cref="GetOrEnsureShopConversationAsync"/> instead.
    /// </summary>
    private async Task<Conversation?> GetOrEnsureConversationAsync(
        RealtimeSubjectType subjectType,
        Guid subjectId,
        RealtimeIdentity identity,
        CancellationToken ct)
    {
        var conversation = await _messaging.GetConversationAsync(subjectType, subjectId, ct: ct);
        if (conversation != null)
            return conversation;

        if (subjectType == RealtimeSubjectType.Order)
        {
            // 2026-11-13: logged-in customer on a device that placed a GUEST order — the
            // authorizer already granted access via RealtimeIdentity.DeviceId, but the legacy
            // adapter needs the same device guid to resolve the order's customer identity
            // (otherwise it returns null → 404 "Chưa có cuộc trò chuyện").
            var guestDeviceId = identity.Kind == RealtimeIdentityKind.Device
                ? identity.UserId
                : identity.DeviceId;
            return await _chatService.GetOrCreateConversationAsync(subjectId, guestDeviceId);
        }

        if (subjectType == RealtimeSubjectType.Salesman)
        {
            // Comms matrix card #2: lazy-create the salesman↔customer thread. The referral is the
            // anchor — the authorizer already verified the caller is a party, so creation here is
            // safe. The referred customer is the CANONICAL initiator regardless of who sends first:
            // EnsureConversationAsync keys on (tenant, subject, CustomerId==initiator), so keying
            // by the customer keeps ONE thread per referral instead of one per whoever sent first.
            var referral = await _dbContext.SalesReferrals
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(r => r.Id == subjectId)
                .Select(r => new { r.TenantId, r.SalesmanId, r.ReferredCustomerId })
                .FirstOrDefaultAsync(ct);

            if (referral?.ReferredCustomerId is not { } customerId || customerId == Guid.Empty)
                return null;

            return await _messaging.EnsureConversationAsync(
                referral.TenantId, RealtimeSubjectType.Salesman, subjectId,
                customerId, referral.SalesmanId,
                RealtimeParticipantRole.Customer, SalesmanParticipantRole, ct: ct);
        }

        return null;
    }

    /// <summary>
    /// P5 fix (P6): ensure a Shop conversation for the caller — create-only semantics.
    /// A fresh shop chat has no prior anchor for the authorizer (the shop is a tenant, not a
    /// user), so the visitor creates the conversation with themselves as initiator, and the
    /// controller then authorizes the result. When the conversation already exists it is returned
    /// WITHOUT adding the caller as a participant — joining someone else's conversation still
    /// requires the authorizer (participant row / staff tenant), so no stranger can read a
    /// customer's chat by calling this endpoint. Staff never creates: they only reply to
    /// conversations the customer started.
    /// </summary>
    private async Task<Conversation?> GetOrEnsureShopConversationAsync(
        Guid subjectId,
        RealtimeIdentity identity,
        Guid? peerId,
        string? aiSessionId,
        CancellationToken ct)
    {
        // 2026-11-13: per-(shop, customer) threads. The customer/guest side resolves its OWN
        // thread (Conversation.CustomerId == identity.UserId); staff resolves the thread of
        // the customer they selected in the inbox (peerId == that customer's id). Staff
        // without a peerId get null — they never create and never see a merged thread.
        var isStaff = identity.Kind == RealtimeIdentityKind.Staff;
        var customerKey = isStaff ? peerId ?? Guid.Empty : identity.UserId;

        // Staff must name the customer thread (peerId); without it there is no "the" shop
        // conversation anymore — return null instead of an arbitrary thread.
        if (isStaff && customerKey == Guid.Empty)
            return null;

        var conversation = await _messaging.GetConversationAsync(
            RealtimeSubjectType.Shop, subjectId, customerKey, ct);
        if (conversation != null)
            return conversation;

        // Staff never creates — they only reply to conversations customers started.
        if (isStaff)
            return null;

        var tenantId = await _subjectResolver.ResolveTenantAsync(RealtimeSubjectType.Shop, subjectId, ct);
        if (tenantId == null)
            return null;

        // Counterpart is the shop itself (its tenant id doubles as the shop participant id).
        // I3: a handoff-carrying send stamps ExternalRef="ai-session:{sid}" on the created row.
        return await _messaging.EnsureConversationAsync(
            tenantId, RealtimeSubjectType.Shop, subjectId, identity.UserId, subjectId,
            identity.RoleCode, RealtimeParticipantRole.Shop,
            externalRef: string.IsNullOrEmpty(aiSessionId) ? null : $"ai-session:{aiSessionId}", ct);
    }

    /// <summary>
    /// 2026-11-13 (order chat parity): legacy order conversations have no
    /// <see cref="ConversationParticipant"/> rows — voice verify/counterpart SQL joins that
    /// table, so without rows no call can be placed on an Order subject. Registers the caller
    /// (true identity role — a guest device keeps Guest and stays excluded from voice
    /// targeting) plus the known counterpart columns: CustomerId → Customer, ShipperId →
    /// Shipper. All writes are idempotent no-ops when the row already exists.
    /// </summary>
    private async Task EnsureOrderParticipantsAsync(Conversation conversation, RealtimeIdentity identity, CancellationToken ct)
    {
        await _messaging.EnsureParticipantAsync(conversation, identity.UserId, identity.RoleCode, ct);

        if (conversation.CustomerId != Guid.Empty && conversation.CustomerId != identity.UserId)
            await _messaging.EnsureParticipantAsync(conversation, conversation.CustomerId, RealtimeParticipantRole.Customer, ct);

        if (conversation.ShipperId != Guid.Empty && conversation.ShipperId != identity.UserId)
            await _messaging.EnsureParticipantAsync(conversation, conversation.ShipperId, RealtimeParticipantRole.Shipper, ct);
    }

    private async Task<RealtimeIdentity?> ResolveIdentityAsync(CancellationToken ct)
        => await _identityResolver.ResolveAsync(HttpContext, ct);

    private Task<bool> CanAccessAsync(RealtimeSubjectType type, Guid id, RealtimeIdentity identity, CancellationToken ct)
        => RealtimeAuthorizerLookup.CanAccessAsync(_services, type, id, identity, ct);

    private ObjectResult Forbidden(RealtimeSubjectType type, Guid subjectId)
    {
        _logger.LogDebug("RealtimeController: denied access to {SubjectType}/{SubjectId}", type, subjectId);
        return StatusCode(403, new { error = "Bạn không có quyền truy cập chủ thể này." });
    }

    /// <summary>
    /// Validates the (subjectType, subjectId) pair. Takes the subject id as a string because the
    /// same pair arrives as a route segment (always a string) and as a JSON guid — parsing once here
    /// keeps both entry points rejecting the same inputs with the same messages.
    /// </summary>
    private static bool TryParseSubject(
        string? subjectType,
        string? subjectIdRaw,
        out RealtimeSubjectType type,
        out Guid id,
        out IActionResult? error)
    {
        type = default;
        id = Guid.Empty;
        error = null;

        if (string.IsNullOrWhiteSpace(subjectType)
            || !Enum.TryParse<RealtimeSubjectType>(subjectType, ignoreCase: true, out type)
            || !Enum.IsDefined(type))
        {
            error = new BadRequestObjectResult(new { error = $"subjectType '{subjectType}' không hợp lệ." });
            return false;
        }

        if (!Guid.TryParse(subjectIdRaw, out id) || id == Guid.Empty)
        {
            error = new BadRequestObjectResult(new { error = "subjectId không hợp lệ." });
            return false;
        }

        return true;
    }

    /// <summary>AI session ids are client-generated tokens (vanan_ai_session) — letters,
    /// digits, dash, underscore, ≤64 chars. Anything else is rejected before it can reach
    /// the ExternalRef column.</summary>
    private static bool IsValidAiSessionId(string value) => IsValidOpaqueRef(value, 64);

    /// <summary>Opaque client-generated refs (session ids, booking codes) — letters, digits,
    /// dash, underscore, bounded length. Rejected before reaching any persisted column.</summary>
    private static bool IsValidOpaqueRef(string value, int maxLength)
    {
        if (value.Length is 0 || value.Length > maxLength)
            return false;
        foreach (var c in value)
        {
            if (!char.IsAsciiLetterOrDigit(c) && c is not ('-' or '_'))
                return false;
        }
        return true;
    }

    public class SendRealtimeMessageRequest
    {
        public string SubjectType { get; set; } = string.Empty;
        public Guid SubjectId { get; set; }
        public string Content { get; set; } = string.Empty;
        /// <summary>Shop threads are per-customer (2026-11-13): staff pass the customer/guest
        /// participant id of the thread they are replying to; ignored for other identities.</summary>
        public Guid? PeerId { get; set; }
        /// <summary>I3 handoff bridge: when the customer came from an AI chat, the widget passes
        /// its session id so the created conversation links back ("ai-session:{sid}").</summary>
        public string? AiSessionId { get; set; }
    }

    public class RealtimePingRequest
    {
        public string SubjectType { get; set; } = string.Empty;
        public Guid SubjectId { get; set; }
        public double Lat { get; set; }
        public double Lng { get; set; }
    }

    /// <summary>I4: action attribution link create — v1 actionType="booking" only.</summary>
    public class CreateConversationActionRequest
    {
        public string? ActionType { get; set; }
        public string? ActionRef { get; set; }
        /// <summary>Optional display label (offering name…) — ≤200 chars.</summary>
        public string? Label { get; set; }
    }
}
