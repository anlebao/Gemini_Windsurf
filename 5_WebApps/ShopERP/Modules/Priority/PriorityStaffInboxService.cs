using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using VanAn.CoreHub.Infrastructure.Messaging;
using VanAn.ShopERP.Infrastructure;
using VanAn.Shared.Domain;
using VanAn.Shared.Services;

namespace VanAn.ShopERP.Modules.Priority;

/// <summary>Một dòng inbox — session + mini-profile đã filter theo grant (no customerId).</summary>
public sealed record PriorityInboxItem(
    Guid SessionId,
    string Status,
    string CheckInMethod,
    DateTime CheckedInAt,
    DateTime ExpiresAt,
    Guid? AcknowledgedByStaffUserId,
    Guid? AssignedToStaffUserId,
    PriorityMiniProfile Profile,
    string? CheckInSource = null,
    IReadOnlyList<PriorityInboxOrderSummary>? Orders = null);

/// <summary>PR-C: order thuộc session — staff theo dõi món của khách VIP ngay trong inbox.
/// Không PII (order là của chính session này); Status là string domain value.</summary>
public sealed record PriorityInboxOrderSummary(
    Guid OrderId, string Status, decimal TotalAmount, DateTime CreatedAt);

/// <summary>FeatureEnabled=false → controller 403 / page deny-state (regression guard 1).</summary>
public sealed record PriorityInboxResult(bool FeatureEnabled, IReadOnlyList<PriorityInboxItem> Items);

public enum PriorityMutationStatus
{
    Ok = 1,
    NotFound = 2,      // 404 — session khác tenant/không tồn tại (no oracle)
    Forbidden = 3,     // 403 — actor không đủ quyền cho action này
    Conflict = 4,      // 409 — đã ack bởi người khác / target không eligible
    Gone = 5           // 410 — session đã đóng/expired (no resurrect)
}

public sealed record PriorityMutationResult(PriorityMutationStatus Status, string? ErrorCode = null)
{
    public static PriorityMutationResult Ok() => new(PriorityMutationStatus.Ok);
    public static PriorityMutationResult NotFound() => new(PriorityMutationStatus.NotFound, "NOT_FOUND");
    public static PriorityMutationResult Forbidden() => new(PriorityMutationStatus.Forbidden, "FORBIDDEN");
    public static PriorityMutationResult Conflict(string code) => new(PriorityMutationStatus.Conflict, code);
    public static PriorityMutationResult Gone() => new(PriorityMutationStatus.Gone, "SESSION_CLOSED");
}

/// <summary>
/// PR2B (task card §4.6): staff inbox + lifecycle actions — LOGIC DUY NHẤT phía sau
/// cả controller lẫn Blazor page (không duplicate filtering). Tenant-scoped tuyệt đối;
/// response không bao giờ chứa customerId.
/// </summary>
public interface IPriorityStaffInboxService
{
    Task<PriorityInboxResult> GetInboxAsync(
        Guid tenantId, Guid staffUserId, bool includeCompleted, int take, CancellationToken ct);
    Task<PriorityMutationResult> AcknowledgeAsync(
        Guid tenantId, Guid sessionId, Guid staffUserId, CancellationToken ct);
    Task<PriorityMutationResult> AssignAsync(
        Guid tenantId, Guid sessionId, Guid actorUserId, bool actorIsOwner,
        Guid targetStaffUserId, CancellationToken ct);
    Task<PriorityMutationResult> CompleteAsync(
        Guid tenantId, Guid sessionId, Guid staffUserId, bool actorIsOwner, CancellationToken ct);
}

public sealed class PriorityStaffInboxService(
    ShopERPDbContext db,
    IPriorityMiniProfileService profiles,
    IPriorityStaffEligibilityService eligibility,
    IOutboxRepository outbox,
    IShopFeatureSettingsService? featureSettings = null,
    ILogger<PriorityStaffInboxService>? logger = null) : IPriorityStaffInboxService
{
    private static readonly JsonSerializerOptions PayloadJson = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private async Task<bool> FeatureOn(Guid tenantId, CancellationToken ct)
        => featureSettings is null
           || await featureSettings.IsEnabledAsync(tenantId, "Priority_Enabled", ct);

    // ── Inbox read ─────────────────────────────────────────────────────────

    public async Task<PriorityInboxResult> GetInboxAsync(
        Guid tenantId, Guid staffUserId, bool includeCompleted, int take, CancellationToken ct)
    {
        if (tenantId == Guid.Empty || !await FeatureOn(tenantId, ct))
            return new PriorityInboxResult(false, Array.Empty<PriorityInboxItem>());

        var tenant = new TenantId(tenantId);
        var now = DateTime.UtcNow;

        // Lazy-expire mọi session quá hạn trên read path (A9 — cùng rule PR2A).
        var stale = await db.PriorityVisitSessions
            .IgnoreQueryFilters()
            .Where(s => s.TenantId == tenant && s.OpenSessionKey != null && s.ExpiresAt <= now)
            .ToListAsync(ct);
        foreach (var s in stale)
        {
            s.Expire(now);
            await EnqueueSessionEndedAsync(s, now, ct);
        }
        if (stale.Count > 0)
            await db.SaveChangesAsync(ct);

        var opens = await db.PriorityVisitSessions
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(s => s.TenantId == tenant && s.OpenSessionKey != null)
            .OrderBy(s => s.CheckedInAt) // oldest wait first
            .ToListAsync(ct);

        var closed = includeCompleted
            ? await db.PriorityVisitSessions
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(s => s.TenantId == tenant && s.OpenSessionKey == null && s.EndedAt != null)
                .OrderByDescending(s => s.EndedAt)
                .Take(10)
                .ToListAsync(ct)
            : new List<PriorityVisitSession>();

        // PR-C: batch-load orders gắn session (cùng SQLite — POS tạo local, checkout
        // replicate từ PG qua NATS). 1 query cho cả inbox thay vì N+1 per card.
        var sessionIds = opens.Concat(closed).Select(x => x.Id).Take(Math.Max(1, take)).ToList();
        // Materialize rồi map in-memory: OrderStatusId là VO converter — project .Value
        // trực tiếp trong EF expression không translate được. Pilot scale nhỏ, 1 query.
        var orderEntities = sessionIds.Count == 0
            ? new List<Order>()
            : await db.Orders
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(o => o.PrioritySessionId != null && sessionIds.Contains(o.PrioritySessionId.Value))
                .ToListAsync(ct);
        var ordersBySession = orderEntities
            .GroupBy(o => o.PrioritySessionId!.Value)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<PriorityInboxOrderSummary>)g
                .OrderByDescending(o => o.OrderDate)
                .Select(o => new PriorityInboxOrderSummary(o.Id, o.Status.Value, o.TotalAmount, o.OrderDate))
                .ToList());

        var items = new List<PriorityInboxItem>(opens.Count + closed.Count);
        foreach (var s in opens.Concat(closed).Take(Math.Max(1, take)))
        {
            var profile = await profiles.BuildAsync(tenantId, s.Id, staffUserId, ct)
                ?? new PriorityMiniProfile(s.Id, PriorityMiniProfileService.GenericDisplayName,
                    null, null, null, Array.Empty<PriorityPreferenceChip>(), null, null,
                    Array.Empty<string>());
            items.Add(new PriorityInboxItem(
                s.Id, s.Status.ToString(), s.CheckInMethod.ToString(),
                s.CheckedInAt, s.ExpiresAt,
                s.AcknowledgedByStaffUserId, s.AssignedToStaffUserId, profile,
                CheckInSource: s.CheckInSource,
                Orders: ordersBySession.GetValueOrDefault(s.Id)));
        }
        return new PriorityInboxResult(true, items);
    }

    // ── Mutations ──────────────────────────────────────────────────────────

    /// <summary>Session lookup + lazy-expire. (session, earlyResult) — early!=null → trả ngay.</summary>
    private async Task<(PriorityVisitSession? session, PriorityMutationResult? early)> LoadOpenAsync(
        Guid tenantId, Guid sessionId, CancellationToken ct)
    {
        var tenant = new TenantId(tenantId);
        var session = await db.PriorityVisitSessions
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(s => s.Id == sessionId && s.TenantId == tenant, ct);
        if (session is null)
            return (null, PriorityMutationResult.NotFound());

        if (!session.IsOpen())
        {
            // Idempotent complete-replay handled by caller (T26) — ở đây chỉ đóng.
            return (session, null);
        }

        var now = DateTime.UtcNow;
        if (session.IsExpiredAt(now))
        {
            // T27: quá hạn → lazy-expire + 1 end event; KHÔNG resurrect bằng action.
            session.Expire(now);
            await EnqueueSessionEndedAsync(session, now, ct);
            await db.SaveChangesAsync(ct);
            return (session, PriorityMutationResult.Gone());
        }
        return (session, null);
    }

    public async Task<PriorityMutationResult> AcknowledgeAsync(
        Guid tenantId, Guid sessionId, Guid staffUserId, CancellationToken ct)
    {
        if (!await FeatureOn(tenantId, ct))
            return PriorityMutationResult.Forbidden();

        var (session, early) = await LoadOpenAsync(tenantId, sessionId, ct);
        if (early is not null) return early;
        if (session is null) return PriorityMutationResult.NotFound();
        if (!session.IsOpen()) return PriorityMutationResult.Gone();

        if (session.AcknowledgedByStaffUserId == staffUserId)
            return PriorityMutationResult.Ok();                    // same actor — idempotent
        if (session.AcknowledgedByStaffUserId is not null)
            return PriorityMutationResult.Conflict("ALREADY_ACKNOWLEDGED");

        session.Acknowledge(staffUserId, DateTime.UtcNow);
        await db.SaveChangesAsync(ct);
        return PriorityMutationResult.Ok();
    }

    public async Task<PriorityMutationResult> AssignAsync(
        Guid tenantId, Guid sessionId, Guid actorUserId, bool actorIsOwner,
        Guid targetStaffUserId, CancellationToken ct)
    {
        if (!await FeatureOn(tenantId, ct))
            return PriorityMutationResult.Forbidden();
        if (targetStaffUserId == Guid.Empty)
            return PriorityMutationResult.Conflict("INVALID_TARGET");

        var (session, early) = await LoadOpenAsync(tenantId, sessionId, ct);
        if (early is not null) return early;
        if (session is null) return PriorityMutationResult.NotFound();
        if (!session.IsOpen()) return PriorityMutationResult.Gone();

        // Staff thường chỉ được self-assign; Owner assign bất kỳ eligible staff.
        if (!actorIsOwner && targetStaffUserId != actorUserId)
            return PriorityMutationResult.Forbidden();

        if (!await eligibility.IsEligibleAsync(tenantId, targetStaffUserId, ct))
            return PriorityMutationResult.Conflict("NOT_ELIGIBLE");

        session.AssignTo(targetStaffUserId, DateTime.UtcNow);
        await db.SaveChangesAsync(ct);
        return PriorityMutationResult.Ok();
    }

    public async Task<PriorityMutationResult> CompleteAsync(
        Guid tenantId, Guid sessionId, Guid staffUserId, bool actorIsOwner, CancellationToken ct)
    {
        if (!await FeatureOn(tenantId, ct))
            return PriorityMutationResult.Forbidden();

        var (session, early) = await LoadOpenAsync(tenantId, sessionId, ct);
        if (early is not null) return early;
        if (session is null) return PriorityMutationResult.NotFound();

        if (!session.IsOpen())
        {
            // T26: cùng actor đã staff-complete → idempotent 200.
            if (session.EndReason == PrioritySessionEndReason.StaffCompleted
                && session.CompletedByStaffUserId == staffUserId)
                return PriorityMutationResult.Ok();
            return PriorityMutationResult.Gone();
        }

        // Actor = Owner | acknowledged staff | assigned staff.
        var authorized = actorIsOwner
            || session.AcknowledgedByStaffUserId == staffUserId
            || session.AssignedToStaffUserId == staffUserId;
        if (!authorized)
            return PriorityMutationResult.Forbidden();

        var now = DateTime.UtcNow;
        session.MarkStaffCompleted(staffUserId, now);
        await EnqueueSessionEndedAsync(session, now, ct);
        await db.SaveChangesAsync(ct);
        return PriorityMutationResult.Ok();
    }

    private async Task EnqueueSessionEndedAsync(PriorityVisitSession session, DateTime occurredAtUtc, CancellationToken ct)
        => await outbox.EnqueueAsync(new OutboxEvent(
            session.TenantId, new ElectronicInvoiceId(Guid.Empty),
            EventTypes.PrioritySessionEnded,
            JsonSerializer.Serialize(new
            {
                eventId = Guid.NewGuid(),
                sessionId = session.Id,
                tenantId = session.TenantId.Value,
                customerId = session.CustomerId,
                method = session.CheckInMethod.ToString(),
                endReason = session.EndReason?.ToString(),
                endedAtUtc = session.EndedAt,
                occurredAtUtc
            }, PayloadJson),
            correlationId: session.Id), ct);
}
