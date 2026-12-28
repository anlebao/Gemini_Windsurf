using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using VanAn.CoreHub.Infrastructure;
using VanAn.Shared.Domain;

namespace VanAn.CoreHub.Services.Priority;

public enum BurnOutcome
{
    /// <summary>Đã trừ credit (full hoặc partial).</summary>
    Burned = 1,
    /// <summary>Tenant không thu phí (fee 0/null) — no-op.</summary>
    NoFee = 2,
    /// <summary>Khách không có ví / hết credit — no-op, check-in vẫn thành công.</summary>
    NoCredit = 3,
    /// <summary>Session đã burn trước đó — idempotent skip.</summary>
    AlreadyProcessed = 4,
}

public sealed record BurnReport(
    BurnOutcome Outcome,
    decimal FeeChargedVnd,
    decimal FeeOriginalVnd,
    int? DiscountPercentApplied,
    bool Partial);

/// <summary>
/// PR6C3 (SRS v2.2 §F2): burn-down phí check-in VIP từ credit prepaid.
/// Trigger: NATS check-in completed event (Gateway subscriber) — SAU khi session đã tạo,
/// không bao giờ chặn check-in. Fee = tenant VipCheckinFeeVnd (PG replica); annual
/// passholder giảm theo AnnualDiscountPercent tenant. Idempotent theo sessionId.
/// </summary>
public class PriorityCheckinBurnService(
    IVanAnDbContext db,
    IPriorityCreditWalletService wallet,
    ILogger<PriorityCheckinBurnService>? logger = null)
{
    public async Task<BurnReport> ProcessCheckinAsync(
        Guid tenantId, Guid customerId, Guid sessionId,
        DateTime? nowUtc = null, CancellationToken ct = default)
    {
        var now = (nowUtc ?? DateTime.UtcNow).ToUniversalTime();

        // Fee config từ PG replica — version đang hiệu lực (EffectiveTo null).
        var config = await db.TenantPriorityConfigs.IgnoreQueryFilters()
            .Where(c => c.TenantId == new TenantId(tenantId) && c.EffectiveTo == null)
            .OrderByDescending(c => c.Version)
            .FirstOrDefaultAsync(ct);
        var fee = config?.VipCheckinFeeVnd ?? 0m;
        if (fee <= 0m)
            return new BurnReport(BurnOutcome.NoFee, 0m, 0m, null, false);

        // Annual passholder? — subscription Active thuộc plan GrantsAnnualDiscount.
        int? discountApplied = null;
        var charged = fee;
        if (config!.AnnualDiscountPercent is int pct)
        {
            var isAnnualHolder = await IsAnnualPassholderAsync(customerId, tenantId, now, ct);
            if (isAnnualHolder)
            {
                discountApplied = pct;
                charged = Math.Round(fee * (100 - pct) / 100m, 0, MidpointRounding.AwayFromZero);
            }
        }

        var note = discountApplied.HasValue
            ? $"Phí check-in VIP — gốc {fee:N0}đ, giảm annual {discountApplied}%"
            : "Phí check-in VIP";

        var result = await wallet.BurnForCheckinAsync(
            customerId, tenantId, sessionId, charged, note, now, ct);

        if (!result.Applied)
        {
            // Phân biệt replay vs không có credit: replay khi đã có entry session này.
            var already = await db.PriorityCreditLedgerEntries.IgnoreQueryFilters()
                .AnyAsync(e => e.ReferenceType == "session" && e.ReferenceId == sessionId
                    && e.Kind == CreditLedgerKind.Burn, ct);
            return new BurnReport(
                already ? BurnOutcome.AlreadyProcessed : BurnOutcome.NoCredit,
                0m, fee, discountApplied, false);
        }

        logger?.LogInformation(
            "VIP checkin burn: session {SessionId} tenant {TenantId} customer {CustomerId} fee {Fee} discount {Discount} partial {Partial}",
            sessionId, tenantId, customerId, result.BurnedVnd, discountApplied, result.Partial);
        return new BurnReport(BurnOutcome.Burned, result.BurnedVnd, fee, discountApplied, result.Partial);
    }

    /// <summary>Annual passholder = có subscription effective thuộc plan GrantsAnnualDiscount=true.
    /// PR7D: sub phải thuộc scope tenant (platform sub mọi nơi; silo annual chỉ giảm ở quán phát hành).</summary>
    private async Task<bool> IsAnnualPassholderAsync(Guid customerId, Guid tenantId, DateTime now, CancellationToken ct)
    {
        var subs = await db.PrioritySubscriptions.IgnoreQueryFilters()
            .Where(s => s.CustomerId == customerId
                && s.Status != PrioritySubscriptionStatus.Expired
                && s.PlanCode != null)
            .ToListAsync(ct);
        if (subs.Count == 0) return false;
        var effective = subs.Where(s => s.IsEffectiveAt(now)
            && (s.ScopedTenantId == null || s.ScopedTenantId == tenantId)).ToList();
        if (effective.Count == 0) return false;

        var planCodes = effective.Select(s => s.PlanCode!).Distinct().ToList();
        return await db.PriorityPlanCatalogs.IgnoreQueryFilters()
            .AnyAsync(p => planCodes.Contains(p.Code) && p.GrantsAnnualDiscount, ct);
    }
}
