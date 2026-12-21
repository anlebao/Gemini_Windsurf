using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using VanAn.CoreHub.Services;
using VanAn.CoreHub.Services.Priority;
using VanAn.Shared.Domain;
using VanAn.Shared.Services;
using VanAn.ShopERP.Infrastructure;
using VanAn.ShopERP.Modules.CustomerContext;
using VanAn.ShopERP.Services.Priority;

namespace VanAn.ShopERP.Modules.Priority;

/// <summary>Service result — Ok=false + ErrorCode cho controller map status.</summary>
public sealed record PriorityGuidanceResult(
    bool Ok,
    string? ErrorCode,          // forbidden | tenant_mismatch | session_invalid | missing_* | unavailable | feature_off
    PriorityGuidanceResponse? Response);

/// <summary>§4.3 DTO — không identity fields (G-6/UI §5.2).</summary>
public sealed record PriorityGuidanceResponse(
    Guid PrioritySessionId,
    IReadOnlyList<PriorityGuidanceCard> RuleCards,
    PriorityAiGuidanceResult? AiAssist,
    string GuidanceVersion);

public interface IPriorityGuidanceService
{
    Task<PriorityGuidanceResult> GetForStaffAsync(
        Guid staffUserId, Guid tenantId, Guid sessionId, bool includeAi, CancellationToken ct);
}

/// <summary>
/// PR4B §4.3: orchestration — staff/session validate (PR2B surface) → consent check
/// Gateway (fail-closed) → labels+latest order SQLite → rule engine → AI assist opt-in.
/// AI OFF/config off → không network call TenantAI. Outage → rule cards + unavailable.
/// </summary>
public sealed class PriorityGuidanceService(
    ShopERPDbContext db,
    IPriorityConsentChecker consentChecker,
    IPriorityStaffEligibilityService eligibility,
    IPreferenceLabelService labelService,
    IPriorityAiGuidanceClient? aiClient = null,
    IShopFeatureSettingsService? featureSettings = null,
    ILogger<PriorityGuidanceService>? logger = null) : IPriorityGuidanceService
{
    private const string GuidanceVersion = "priority-guidance-v1";

    public async Task<PriorityGuidanceResult> GetForStaffAsync(
        Guid staffUserId, Guid tenantId, Guid sessionId, bool includeAi, CancellationToken ct)
    {
        // 1. Feature flag + staff eligibility (PR2B surface — không query quyền trực tiếp).
        if (featureSettings is not null && !await featureSettings.IsEnabledAsync(tenantId, "Priority_Enabled", ct))
            return new PriorityGuidanceResult(false, "feature_off", null);
        if (!await eligibility.IsEligibleAsync(tenantId, staffUserId, ct))
            return new PriorityGuidanceResult(false, "forbidden", null);

        // 2. Session: tenant match + phải đang open (session ended → deny).
        var session = await db.PriorityVisitSessions
            .IgnoreQueryFilters()
            .AsNoTracking()
            .FirstOrDefaultAsync(s => s.Id == sessionId, ct);
        if (session is null)
            return new PriorityGuidanceResult(false, "session_invalid", null);
        if (session.TenantId.Value != tenantId)
            return new PriorityGuidanceResult(false, "tenant_mismatch", null);
        if (!session.IsOpen())
            return new PriorityGuidanceResult(false, "session_invalid", null);

        // 3. Consent — Gateway authoritative, fail-closed, không cache.
        var consent = await consentChecker.CheckGuidanceConsentAsync(tenantId, session.CustomerId, ct);
        if (!consent.Allowed)
            return new PriorityGuidanceResult(false, consent.DenyReason ?? "unavailable", null);

        // 4. Labels + latest order — tenant-scoped, customer từ session (không client-supplied).
        var labels = await labelService.GetAsync(tenantId, session.CustomerId, ct);
        var latestOrder = await LatestOrderAsync(tenantId, session.CustomerId, ct);

        var cards = PriorityGuidanceRuleEngine.Build(
            new PriorityGuidanceInput(labels, latestOrder));

        // 5. AI assist — opt-in per request; G-8 degrade an toàn.
        PriorityAiGuidanceResult? ai = null;
        if (includeAi && aiClient is not null)
        {
            var call = new PriorityAiGuidanceAssistCall(
                tenantId,
                session.CustomerId,
                session.Id,
                labels.Where(l => !string.Equals(l.Kind, "Constraint", StringComparison.Ordinal))
                      .Take(8)
                      .Select(l => new PriorityGuidanceLabelInput(l.Kind, l.Value ?? l.Label))
                      .ToList(),
                labels.Where(l => string.Equals(l.Kind, "Constraint", StringComparison.Ordinal))
                      .Take(8)
                      .Select(l => l.Value ?? l.Label)
                      .ToList(),
                cards.Where(c => c.Type != "constraint")
                     .Select(c => c.Body)
                     .Take(8)
                     .ToList(),
                "vi-VN");
            ai = await aiClient.AssistAsync(call, ct)
                 ?? new PriorityAiGuidanceResult("unavailable", null, null);
        }
        else if (includeAi)
        {
            ai = new PriorityAiGuidanceResult("unavailable", null, null);
        }

        return new PriorityGuidanceResult(true, null,
            new PriorityGuidanceResponse(sessionId, cards, ai, GuidanceVersion));
    }

    /// <summary>Repeat-order input — cùng tenant + cùng customer (isolation cứng).</summary>
    private async Task<CustomerContextOrderDto?> LatestOrderAsync(Guid tenantId, Guid customerId, CancellationToken ct)
    {
        var tenant = new TenantId(tenantId);
        var raw = await db.Orders
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(o => !o.IsDeleted && o.TenantId == tenant && o.CustomerId == customerId)
            .OrderByDescending(o => o.CreatedAt)
            .Take(1)
            .Select(o => new
            {
                o.Id,
                o.CreatedAt,
                o.TotalAmount,
                o.OrderType,
                Items = o.Items.Select(i => new { i.ProductName, i.Quantity, i.ItemNoteText }).ToList()
            })
            .ToListAsync(ct);

        var o = raw.FirstOrDefault();
        if (o is null) return null;
        return new CustomerContextOrderDto
        {
            OrderId = o.Id,
            CreatedAt = o.CreatedAt,
            TotalAmount = o.TotalAmount,
            OrderType = o.OrderType,
            ItemSummaries = o.Items
                .Select(i => $"{i.ProductName} ×{i.Quantity}"
                    + (string.IsNullOrWhiteSpace(i.ItemNoteText) ? string.Empty : $" ({i.ItemNoteText})"))
                .ToList()
        };
    }
}
