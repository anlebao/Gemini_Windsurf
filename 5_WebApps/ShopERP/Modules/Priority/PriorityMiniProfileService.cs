using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using VanAn.CoreHub.Infrastructure.Messaging;
using VanAn.ShopERP.Infrastructure;
using VanAn.Shared.Domain;

namespace VanAn.ShopERP.Modules.Priority;

/// <summary>Một preference chip cho UI — Constraint luôn xếp trước (INV-03).</summary>
public sealed record PriorityPreferenceChip(string Kind, string Label);

/// <summary>
/// Mini-profile projection cho staff — CHỈ field được consent+grant cho phép.
/// customerId không bao giờ lộ ra staff surface (B3/B4).
/// CategoriesReturned = metadata nội bộ (audit qua outbox PriorityProfileViewed) —
/// JsonIgnore: không serialize ra staff surface (grant matrix không phải data cần hiển thị,
/// và tên category có thể chứa chuỗi trùng PII-guard như "ContactInfo").
/// </summary>
public sealed record PriorityMiniProfile(
    Guid SessionId,
    string DisplayName,
    string? Salutation,
    string? LoyaltyTier,
    int? LoyaltyPoints,
    IReadOnlyList<PriorityPreferenceChip> Preferences,
    int? VisitCount,
    DateTime? LastVisitAt,
    [property: System.Text.Json.Serialization.JsonIgnore]
    IReadOnlyList<string> CategoriesReturned,
    // PR2E: rank VIP snapshot tại tenant này — chỉ trả khi LoyaltySummary được grant
    // (rank derive từ loyalty → cùng category). Null = chưa có profile / tenant chưa cấu hình.
    string? VipRank = null);

/// <summary>
/// PR2B (task card §4.5, B8, B10): server-side mini-profile composer.
/// ShopERP KHÔNG tự suy diễn consent — gọi PR1B enforcement qua
/// IPrioritySharedProfileClient; `allowedCategories` là access decision duy nhất
/// cho cả payload canonical lẫn dữ liệu local tenant.
///
/// Fail-CLOSED cho data: 404/503/timeout/mọi lỗi → generic profile, không field nào.
/// ContactInfo (OQ-2): MVP không trả phone — không project kể cả khi grant.
/// </summary>
public interface IPriorityMiniProfileService
{
    /// <summary>null = session không thuộc tenant (fail-closed, no oracle).</summary>
    Task<PriorityMiniProfile?> BuildAsync(Guid tenantId, Guid sessionId, Guid staffUserId, CancellationToken ct);
}

public sealed class PriorityMiniProfileService(
    ShopERPDbContext db,
    IPrioritySharedProfileClient sharedProfileClient,
    IOutboxRepository outbox,
    ILogger<PriorityMiniProfileService>? logger = null) : IPriorityMiniProfileService
{
    public const string GenericDisplayName = "Khách Priority";
    private const int MaxPreferences = 5;

    public async Task<PriorityMiniProfile?> BuildAsync(
        Guid tenantId, Guid sessionId, Guid staffUserId, CancellationToken ct)
    {
        if (tenantId == Guid.Empty || sessionId == Guid.Empty)
            return null;

        var tenant = new TenantId(tenantId);
        var session = await db.PriorityVisitSessions
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(s => s.Id == sessionId && s.TenantId == tenant, ct);
        if (session is null)
            return null; // cross-tenant guess → null (không oracle)

        // Enforcement call — THE access decision (fail-closed on null).
        var shared = await sharedProfileClient.GetAsync(session.CustomerId, tenantId, staffUserId, ct);
        var allowed = shared?.AllowedCategories ?? (IReadOnlyList<string>)Array.Empty<string>();
        bool Granted(string category) => allowed.Contains(category, StringComparer.OrdinalIgnoreCase);

        // Local customer row — optional (A13: session chỉ giữ logical customerId).
        var customer = await db.Customers
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(c => c.Id == session.CustomerId && c.TenantId == tenant, ct);

        // ── displayName + salutation (BasicProfile matrix) ──────────────
        string displayName = GenericDisplayName;
        string? salutation = null;
        if (Granted("BasicProfile"))
        {
            if (customer?.CanDisplayPreferredName == true)
            {
                displayName = customer.PreferredName!;
                salutation = customer.Salutation;
            }
            else if (!string.IsNullOrWhiteSpace(shared?.BasicProfile?.PreferredName))
            {
                displayName = shared.BasicProfile.PreferredName;
                salutation = shared.BasicProfile.Salutation;
            }
            else if (!string.IsNullOrWhiteSpace(shared?.BasicProfile?.FullName))
            {
                displayName = shared.BasicProfile.FullName;
                salutation = shared.BasicProfile.Salutation;
            }
        }

        // ── tier/points (LoyaltySummary) ────────────────────────────────
        string? loyaltyTier = null;
        int? loyaltyPoints = null;
        string? vipRank = null;
        if (Granted("LoyaltySummary"))
        {
            if (shared?.LoyaltySummary is { } ls)
            {
                loyaltyTier = ls.Tier;
                loyaltyPoints = ls.Points;
            }
            // PR2E: rank snapshot tại tenant này — thin read từ TenantVIPProfiles
            // (rank thuộc LoyaltySummary grant: derive từ loyalty, không category riêng).
            var rank = await db.TenantVIPProfiles
                .IgnoreQueryFilters()
                .Where(p => p.TenantId == tenant && p.CustomerId == session.CustomerId)
                .Select(p => (VIPRank?)p.CurrentRank)
                .FirstOrDefaultAsync(ct);
            if (rank is { } r && r != VIPRank.None)
                vipRank = r.ToString();
        }

        // ── preferences (Preferences grant → local Confirmed labels) ────
        IReadOnlyList<PriorityPreferenceChip> preferences = Array.Empty<PriorityPreferenceChip>();
        if (Granted("Preferences"))
        {
            var now = DateTime.UtcNow;
            var labels = await db.CustomerPreferenceLabels
                .IgnoreQueryFilters()
                .Where(l => l.TenantId == tenant
                    && l.CustomerId == session.CustomerId
                    && l.Status == PreferenceLabelStatus.Confirmed
                    && (l.ExpiresAt == null || l.ExpiresAt > now))
                .ToListAsync(ct);
            preferences = labels
                .OrderBy(l => l.Kind == PreferenceKind.Constraint ? 0 : 1) // Constraint first (INV-03)
                .ThenBy(l => l.Kind)
                .Take(MaxPreferences)
                .Select(l => new PriorityPreferenceChip(l.Kind.ToString(), l.Label))
                .ToList();
        }

        // ── visit aggregates (VisitHistory grant → tenant-scoped only) ──
        int? visitCount = null;
        DateTime? lastVisitAt = null;
        if (Granted("VisitHistory"))
        {
            var visits = await db.StoreVisitEvents
                .IgnoreQueryFilters()
                .Where(v => v.TenantId == tenant && v.CustomerId == session.CustomerId)
                .Select(v => v.OccurredAt)
                .ToListAsync(ct);
            if (visits.Count > 0)
            {
                visitCount = visits.Count;
                lastVisitAt = visits.Max();
            }
            else
            {
                visitCount = 0;
            }
        }

        // ── access audit hook (card §4.5 step 5) — durable outbox event; PR1C
        // privacy pipeline là consumer. Có customerId vì đây là internal NATS
        // (server-to-server), KHÔNG phải staff/client payload.
        try
        {
            await outbox.EnqueueAsync(new OutboxEvent(
                tenant, new ElectronicInvoiceId(Guid.Empty),
                EventTypes.PriorityProfileViewed,
                JsonSerializer.Serialize(new
                {
                    eventId = Guid.NewGuid(),
                    sessionId,
                    staffUserId,
                    tenantId,
                    customerId = session.CustomerId,
                    categoriesReturned = allowed,
                    occurredAtUtc = DateTime.UtcNow,
                    correlationId = sessionId
                }),
                correlationId: sessionId), ct);
            await db.SaveChangesAsync(ct);
        }
        catch (Exception ex)
        {
            logger?.LogWarning(ex, "Mini-profile audit enqueue failed session={SessionId}", sessionId);
        }

        return new PriorityMiniProfile(
            sessionId, displayName, salutation, loyaltyTier, loyaltyPoints,
            preferences, visitCount, lastVisitAt, allowed, vipRank);
    }
}
