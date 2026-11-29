using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using VanAn.CoreHub.Infrastructure;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Common;

namespace VanAn.CoreHub.Services;

/// <summary>
/// Realtime Platform P2 (2026-09-17): generic implementation of <see cref="IRealtimeMessagingService"/>.
///
/// Multi-tenancy: every query uses IgnoreQueryFilters() deliberately — the same reason ChatService
/// does. Gateway serves customers/staff whose tenant is resolved per request (from the order, the
/// device id or the staff JWT), so there is no ambient tenant scope to filter on; the caller passes
/// an explicit TenantId and authorization is enforced by IRealtimeParticipantAuthorizer.
/// </summary>
public class RealtimeMessagingService(
    IVanAnDbContext dbContext,
    ILogger<RealtimeMessagingService> logger,
    INotificationCenterService? notificationCenter = null,
    IMeteringClient? metering = null) : IRealtimeMessagingService
{
    private const int MaxContentLength = 2000;

    private readonly IVanAnDbContext _dbContext = dbContext;
    private readonly ILogger<RealtimeMessagingService> _logger = logger;

    public async Task<Conversation?> EnsureConversationAsync(
        TenantId tenantId,
        RealtimeSubjectType subjectType,
        Guid subjectId,
        Guid initiatorId,
        Guid counterpartId,
        string initiatorRole = RealtimeParticipantRole.Customer,
        string counterpartRole = RealtimeParticipantRole.Shop,
        string? externalRef = null,
        CancellationToken ct = default)
    {
        if (subjectId == Guid.Empty)
        {
            _logger.LogWarning("EnsureConversation: empty subjectId for {SubjectType}", subjectType);
            return null;
        }

        var subjectCode = subjectType.ToString();

        // 2026-11-13: per-(subject, initiator) threads — Conversation.CustomerId stores the
        // initiator id, so the same shop can hold one conversation per customer/guest.
        var conversation = await _dbContext.Conversations
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(c => c.TenantId == tenantId
                                   && c.SubjectType == subjectCode
                                   && c.SubjectId == subjectId
                                   && c.CustomerId == initiatorId, ct);

        if (conversation == null)
        {
            conversation = new Conversation(tenantId, subjectType, subjectId, initiatorId, counterpartId);
            if (!string.IsNullOrWhiteSpace(externalRef))
                conversation.SetExternalRef(externalRef);
            _dbContext.Conversations.Add(conversation);

            try
            {
                await _dbContext.SaveChangesAsync(ct);
                _logger.LogInformation("EnsureConversation: created {ConvId} for {SubjectType}/{SubjectId}",
                    conversation.Id, subjectCode, subjectId);

                // Interaction Ecosystem I2 KPI (2026-11-29): conversation.started — MeterOnly
                // event cho Conversation Initiation Rate (i0_kpi_mapping). Fire-and-forget
                // (G9): metering outage must not affect conversation creation.
                // I3: conversation.handoff — same batch when the conversation carries an
                // ai-session:{sid} link (W2a convention: hashed sessionRef, never raw).
                if (metering is not null)
                {
                    var occurred = DateTime.UtcNow;
                    var events = new List<MeteringUsageEvent>
                    {
                        new(tenantId.Value, "conversation.started", 1, "conversation", occurred,
                            $"conv:{conversation.Id}:started", RequestedBy: initiatorId.ToString(),
                            TaskRef: conversation.Id.ToString(),
                            MetadataJson: $"{{\"subjectType\":\"{subjectCode}\",\"subjectId\":\"{subjectId}\"}}")
                    };
                    if (externalRef?.StartsWith("ai-session:", StringComparison.Ordinal) == true)
                    {
                        var sessionRef = Convert.ToHexString(
                            System.Security.Cryptography.SHA256.HashData(
                                System.Text.Encoding.UTF8.GetBytes(externalRef["ai-session:".Length..])))[..16];
                        events.Add(new MeteringUsageEvent(tenantId.Value, "conversation.handoff", 1, "conversation", occurred,
                            $"conv:{conversation.Id}:handoff", RequestedBy: initiatorId.ToString(),
                            TaskRef: conversation.Id.ToString(),
                            MetadataJson: $"{{\"subjectType\":\"{subjectCode}\",\"sessionRef\":\"{sessionRef}\"}}"));
                    }
                    _ = metering.RecordUsageBatchAsync(events, ct: CancellationToken.None);
                }
            }
            catch (DbUpdateException ex)
            {
                // Two callers raced on the same subject — the unique index (TenantId, SubjectType,
                // SubjectId) rejected the loser. Re-read the winner's row.
                _logger.LogInformation(ex, "EnsureConversation: race on {SubjectType}/{SubjectId} — re-reading", subjectCode, subjectId);

                // Drop the losing insert from the change tracker so it is not retried on the next save.
                if (_dbContext is DbContext context)
                    context.Entry(conversation).State = EntityState.Detached;

                conversation = await _dbContext.Conversations
                    .IgnoreQueryFilters()
                    .FirstOrDefaultAsync(c => c.TenantId == tenantId
                                           && c.SubjectType == subjectCode
                                           && c.SubjectId == subjectId
                                           && c.CustomerId == initiatorId, ct);
                if (conversation == null)
                    return null;
            }
        }

        await EnsureParticipantAsync(conversation, initiatorId, initiatorRole, ct);
        if (counterpartId != Guid.Empty)
            await EnsureParticipantAsync(conversation, counterpartId, counterpartRole, ct);

        return conversation;
    }

    public async Task<Conversation?> GetConversationAsync(
        RealtimeSubjectType subjectType,
        Guid subjectId,
        Guid? customerId = null,
        CancellationToken ct = default)
    {
        var subjectCode = subjectType.ToString();

        var query = _dbContext.Conversations
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(c => c.SubjectType == subjectCode && c.SubjectId == subjectId);

        if (customerId.HasValue)
            query = query.Where(c => c.CustomerId == customerId.Value);

        return await query.FirstOrDefaultAsync(ct);
    }

    public async Task<Message?> SendMessageAsync(Guid conversationId, Guid senderId, string content, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(content))
            throw new ArgumentException("Content cannot be empty", nameof(content));

        if (content.Length > MaxContentLength)
            throw new ArgumentException($"Content exceeds {MaxContentLength} characters", nameof(content));

        var conversation = await _dbContext.Conversations
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(c => c.Id == conversationId, ct);

        if (conversation == null)
        {
            _logger.LogWarning("SendMessage: Conversation {ConvId} not found", conversationId);
            return null;
        }

        if (!await IsParticipantAsync(conversationId, senderId, ct))
        {
            _logger.LogWarning("SendMessage: Sender {SenderId} not a participant of {ConvId}", senderId, conversationId);
            throw new UnauthorizedAccessException("Sender not part of conversation");
        }

        var message = new Message(conversation.TenantId, conversationId, senderId, content);
        _dbContext.Messages.Add(message);
        await _dbContext.SaveChangesAsync(ct);

        _logger.LogInformation("SendMessage: Message {MsgId} sent in conversation {ConvId} by {SenderId}",
            message.Id, conversationId, senderId);

        // Phí nền tảng P4 (hook b): chat.message + chat.bytes — fire-and-forget (G9),
        // AFTER successful persist only. Metering outage must not affect chat.
        if (metering is not null)
        {
            var occurred = DateTime.UtcNow;
            _ = metering.RecordUsageBatchAsync([
                new MeteringUsageEvent(conversation.TenantId.Value, "chat.message", 1, "message", occurred,
                    $"msg:{message.Id}", RequestedBy: senderId.ToString(), TaskRef: message.Id.ToString(),
                    MetadataJson: $"{{\"conversationId\":\"{conversationId}\"}}"),
                new MeteringUsageEvent(conversation.TenantId.Value, "chat.bytes",
                    System.Text.Encoding.UTF8.GetByteCount(content), "byte", occurred,
                    $"msg:{message.Id}:bytes", RequestedBy: senderId.ToString(), TaskRef: message.Id.ToString())
            ], ct: CancellationToken.None);
        }

        // Notification Hub (2026-10-15): tin chat mới từ KHÁCH → thông báo owner
        // (subject Shop/{tenantId}). Fail-safe: lỗi không làm hỏng gửi tin.
        if (notificationCenter is not null && conversation.SubjectType == RealtimeSubjectType.Shop.ToString())
        {
            try
            {
                string? senderRole = await _dbContext.ConversationParticipants
                    .IgnoreQueryFilters()
                    .AsNoTracking()
                    .Where(p => p.ConversationId == conversationId && p.ParticipantId == senderId && p.IsActive)
                    .Select(p => p.RoleCode)
                    .FirstOrDefaultAsync(ct);

                bool isCustomerSender = senderRole is RealtimeParticipantRole.Customer or RealtimeParticipantRole.Guest
                    || (string.IsNullOrEmpty(senderRole) && conversation.CustomerId == senderId); // legacy pair
                if (isCustomerSender)
                {
                    string preview = content.Length > 120 ? content[..120] + "…" : content;
                    await notificationCenter.CreateForOwnerAsync(
                        conversation.TenantId,
                        NotificationCategory.Chat,
                        "Tin nhắn khách hàng",
                        preview,
                        "/community/messages",
                        "Chat", message.Id);
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "SendMessage: failed to notify owner for message {MsgId} — skipped (fail-safe)", message.Id);
            }
        }

        return message;
    }

    public async Task<List<Message>> GetHistoryAsync(Guid conversationId, int take = 100, CancellationToken ct = default)
    {
        if (take <= 0)
            return new List<Message>();

        // Newest-first with a bound, then reversed — keeps the most recent `take` messages
        // for a long conversation instead of the oldest ones.
        var messages = await _dbContext.Messages
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(m => m.ConversationId == conversationId)
            .OrderByDescending(m => m.SentAt)
            .Take(take)
            .ToListAsync(ct);

        messages.Reverse();
        return messages;
    }

    public async Task<List<Conversation>> GetConversationsAsync(
        RealtimeSubjectType subjectType,
        Guid subjectId,
        int take = 100,
        CancellationToken ct = default)
    {
        if (subjectId == Guid.Empty || take <= 0)
            return new List<Conversation>();

        var subjectCode = subjectType.ToString();

        return await _dbContext.Conversations
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(c => c.SubjectType == subjectCode && c.SubjectId == subjectId)
            .OrderByDescending(c => c.CreatedAt)
            .Take(take)
            .ToListAsync(ct);
    }

    public async Task MarkAsReadAsync(Guid messageId, CancellationToken ct = default)
    {
        var message = await _dbContext.Messages
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(m => m.Id == messageId, ct);

        if (message == null)
        {
            _logger.LogWarning("MarkAsRead: Message {MsgId} not found", messageId);
            return;
        }

        message.MarkAsRead();
        await _dbContext.SaveChangesAsync(ct);
    }

    public async Task<bool> IsParticipantAsync(Guid conversationId, Guid userId, CancellationToken ct = default)
    {
        if (userId == Guid.Empty)
            return false;

        // Generic participant rows (realtime platform subjects).
        var isParticipant = await _dbContext.ConversationParticipants
            .IgnoreQueryFilters()
            .AsNoTracking()
            .AnyAsync(p => p.ConversationId == conversationId && p.ParticipantId == userId && p.IsActive, ct);

        if (isParticipant)
            return true;

        // Legacy pair — order conversations created before/outside the participant table.
        return await _dbContext.Conversations
            .IgnoreQueryFilters()
            .AsNoTracking()
            .AnyAsync(c => c.Id == conversationId
                        && (c.ShipperId == userId || c.CustomerId == userId), ct);
    }

    public async Task EnsureParticipantAsync(Conversation conversation, Guid participantId, string roleCode, CancellationToken ct)
    {
        if (participantId == Guid.Empty)
            return;

        var existing = await _dbContext.ConversationParticipants
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(p => p.ConversationId == conversation.Id && p.ParticipantId == participantId, ct);

        if (existing != null)
        {
            if (!existing.IsActive)
            {
                existing.Reactivate();
                await _dbContext.SaveChangesAsync(ct);
            }
            return;
        }

        _dbContext.ConversationParticipants.Add(
            new ConversationParticipant(conversation.TenantId, conversation.Id, participantId, roleCode));

        await _dbContext.SaveChangesAsync(ct);
    }

    public async Task<ConversationActionLinkResult?> RecordActionLinkAsync(
        Guid conversationId, string actionType, string actionRef, string? actionLabel,
        Guid createdByParticipantId, CancellationToken ct = default)
    {
        var conversation = await _dbContext.Conversations
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(c => c.Id == conversationId, ct);
        if (conversation == null)
            return null;

        var link = new ConversationActionLink(
            conversation.TenantId, conversationId, actionType, actionRef, createdByParticipantId, actionLabel);
        _dbContext.ConversationActionLinks.Add(link);

        try
        {
            await _dbContext.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex)
        {
            // Unique (ConversationId, ActionType, ActionRef) already taken — dedupe: the same
            // logical action was linked before (retry/double-submit). Return the existing row
            // as Created=false; no second system message, no second metering event.
            _logger.LogInformation(ex, "RecordActionLink: dedupe on {ConvId} {ActionType}/{ActionRef}",
                conversationId, actionType, actionRef);
            if (_dbContext is DbContext context)
                context.Entry(link).State = EntityState.Detached;

            var existing = await _dbContext.ConversationActionLinks
                .IgnoreQueryFilters()
                .AsNoTracking()
                .FirstOrDefaultAsync(l => l.ConversationId == conversationId
                    && l.ActionType == actionType.Trim().ToLowerInvariant()
                    && l.ActionRef == actionRef.Trim(), ct);
            return existing == null ? null : new ConversationActionLinkResult(existing, Created: false, SystemMessage: null);
        }

        // Interaction Ecosystem I4 KPI: conversation.action — MeterOnly, fire-and-forget
        // (same G9 rule as conversation.started: metering outage must not affect the link).
        if (metering is not null)
        {
            var refHash = Convert.ToHexString(
                System.Security.Cryptography.SHA256.HashData(
                    System.Text.Encoding.UTF8.GetBytes(actionRef.Trim())))[..16];
            _ = metering.RecordUsageBatchAsync([
                new MeteringUsageEvent(conversation.TenantId.Value, "conversation.action", 1, "action",
                    DateTime.UtcNow, $"conv:{conversationId}:action:{link.Id}",
                    RequestedBy: createdByParticipantId.ToString(), TaskRef: link.Id.ToString(),
                    MetadataJson: $"{{\"actionType\":\"{link.ActionType}\",\"subjectType\":\"{conversation.SubjectType}\",\"actionRefHash\":\"{refHash}\"}}")
            ], ct: CancellationToken.None);
        }

        // Server-formatted system message — the visible record for BOTH parties in the
        // thread. Client never formats this (spoof guard); sender = the link creator, who
        // the caller verified as a participant before reaching this method.
        Message? systemMessage = null;
        var text = link.ActionType switch
        {
            ConversationActionType.Booking => $"📅 Đã tạo đặt lịch hẹn · Mã {link.ActionRef}",
            _ => $"🔗 Đã tạo {link.ActionType} · {link.ActionRef}"
        };
        try
        {
            systemMessage = await SendMessageAsync(conversationId, createdByParticipantId, text, ct);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "RecordActionLink: system message failed for {ConvId} — link kept", conversationId);
        }

        return new ConversationActionLinkResult(link, Created: true, systemMessage);
    }
}
