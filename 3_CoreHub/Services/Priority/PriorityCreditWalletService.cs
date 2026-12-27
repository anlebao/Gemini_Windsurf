using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using VanAn.CoreHub.Infrastructure;
using VanAn.Shared.Domain;

namespace VanAn.CoreHub.Services.Priority;

/// <summary>View ví credit cho KhachLink — balance + lots đang mở + scoped breakdown (PR7C).</summary>
public sealed record CreditWalletView(
    bool HasAccount,
    decimal BalanceVnd,
    IReadOnlyList<CreditLotView> Lots,
    CreditScopedBalance ScopedBalance);

/// <summary>PR7C (SRS v2.3 §6.2): breakdown theo scope — platform lots vs silo lots theo tenant.</summary>
public sealed record CreditScopedBalance(
    decimal Platform,
    IReadOnlyList<TenantCreditBalance> ByTenant);

public sealed record TenantCreditBalance(
    Guid TenantId,
    string TenantName,
    decimal BalanceVnd);

public sealed record CreditLotView(
    Guid LotId,
    string PlanCode,
    decimal RemainingVnd,
    DateTime PurchasedAt,
    DateTime? ExpiresAt,
    Guid? AttributedTenantId);

public enum CreditGrantResult { Applied = 0, AlreadyProcessed = 1 }

public sealed record CreditBurnResult(
    bool Applied,
    decimal RequestedVnd,
    decimal BurnedVnd,
    bool Partial,
    decimal BalanceAfterVnd)
{
    public static CreditBurnResult Skipped(decimal balance)
        => new(false, 0m, 0m, false, balance);
}

/// <summary>
/// PR6C (SRS v2.2): prepaid credit wallet — grant/burn/expiry. Mọi mutation append-only
/// qua ledger + idempotency key unique. Entities global → IgnoreQueryFilters + filter
/// theo AccountId/CustomerId. FEFO: burn trừ lot sắp hết hạn trước (ExpiresAt asc, null-last).
/// Check-in KHÔNG BAO GIỜ bị chặn vì hết credit — burn clamp tại balance, partial cho phép.
/// </summary>
public interface IPriorityCreditWalletService
{
    Task<CreditWalletView> GetMyWalletAsync(Guid customerId, CancellationToken ct = default);

    /// <summary>Grant credit khi payment confirm — idempotent theo paymentId.
    /// PR7C: attributedTenantId = tenant phát hành silo plan (null = platform credit).</summary>
    Task<CreditGrantResult> GrantPurchaseAsync(
        Guid customerId, string planCode, decimal amountVnd,
        CreditExpiryPolicy expiryPolicy, int durationDays,
        Guid paymentId, DateTime? nowUtc = null, CancellationToken ct = default,
        Guid? attributedTenantId = null);

    /// <summary>PR6D (ONB-3): grant credit tặng không qua payment — idempotent theo grantId (subscription Id).</summary>
    Task<CreditGrantResult> GrantPromotionalAsync(
        Guid customerId, decimal amountVnd, int expiresInDays,
        Guid grantId, string note, DateTime? nowUtc = null, CancellationToken ct = default,
        Guid? attributedTenantId = null);

    /// <summary>
    /// Burn phí check-in — idempotent theo sessionId. Trừ tối đa = min(fee, balance).
    /// Trả về Partial=true khi không đủ credit trừ hết phí.
    /// </summary>
    Task<CreditBurnResult> BurnForCheckinAsync(
        Guid customerId, Guid tenantId, Guid sessionId, decimal feeVnd,
        string? note = null, DateTime? nowUtc = null, CancellationToken ct = default);

    /// <summary>Expiry worker: đóng lot Open quá hạn — trả về số lot đã expire.</summary>
    Task<int> ExpireDueLotsAsync(DateTime? nowUtc = null, CancellationToken ct = default);
}

public class PriorityCreditWalletService(
    IVanAnDbContext db,
    ILogger<PriorityCreditWalletService>? logger = null)
    : IPriorityCreditWalletService
{
    public async Task<CreditWalletView> GetMyWalletAsync(Guid customerId, CancellationToken ct = default)
    {
        var account = await db.PriorityCreditAccounts.IgnoreQueryFilters()
            .FirstOrDefaultAsync(a => a.CustomerId == customerId, ct);
        if (account == null)
            return new CreditWalletView(false, 0m, [],
                new CreditScopedBalance(0m, []));

        var lots = await db.PriorityCreditLots.IgnoreQueryFilters()
            .Where(l => l.AccountId == account.Id && l.Status == CreditLotStatus.Open && l.RemainingVnd > 0)
            .OrderBy(l => l.ExpiresAt == null)  // null-last (FEFO order cho display)
            .ThenBy(l => l.ExpiresAt)
            .Select(l => new CreditLotView(l.Id, l.PlanCode, l.RemainingVnd, l.PurchasedAt, l.ExpiresAt, l.AttributedTenantId))
            .ToListAsync(ct);

        // PR7C: scoped breakdown — group open lots theo AttributedTenantId, resolve tên tenant.
        var siloTenantIds = lots.Where(l => l.AttributedTenantId != null)
            .Select(l => new TenantId(l.AttributedTenantId!.Value)).Distinct().ToList();
        var names = siloTenantIds.Count == 0
            ? new Dictionary<TenantId, string>()
            : await db.Tenants.IgnoreQueryFilters()
                .Where(t => siloTenantIds.Contains(t.Id))
                .ToDictionaryAsync(t => t.Id, t => t.Name, ct);
        var scoped = new CreditScopedBalance(
            lots.Where(l => l.AttributedTenantId == null).Sum(l => l.RemainingVnd),
            lots.Where(l => l.AttributedTenantId != null)
                .GroupBy(l => l.AttributedTenantId!.Value)
                .Select(g => new TenantCreditBalance(g.Key,
                    names.GetValueOrDefault(new TenantId(g.Key), string.Empty),
                    g.Sum(l => l.RemainingVnd)))
                .ToList());
        return new CreditWalletView(true, account.BalanceVnd, lots, scoped);
    }

    public async Task<CreditGrantResult> GrantPurchaseAsync(
        Guid customerId, string planCode, decimal amountVnd,
        CreditExpiryPolicy expiryPolicy, int durationDays,
        Guid paymentId, DateTime? nowUtc = null, CancellationToken ct = default,
        Guid? attributedTenantId = null)
    {
        var now = (nowUtc ?? DateTime.UtcNow).ToUniversalTime();
        var key = $"purchase:{paymentId:N}";

        // Idempotent: webhook replay → entry đã tồn tại.
        var exists = await db.PriorityCreditLedgerEntries.IgnoreQueryFilters()
            .AnyAsync(e => e.IdempotencyKey == key, ct);
        if (exists) return CreditGrantResult.AlreadyProcessed;

        var account = await db.PriorityCreditAccounts.IgnoreQueryFilters()
            .FirstOrDefaultAsync(a => a.CustomerId == customerId, ct);
        if (account == null)
        {
            account = PriorityCreditAccount.CreateFor(customerId);
            db.PriorityCreditAccounts.Add(account);
        }

        DateTime? expiresAt = expiryPolicy == CreditExpiryPolicy.ExpiresWithDuration
            ? now.AddDays(durationDays)
            : null;
        var lot = PriorityCreditLot.Create(account.Id, planCode, amountVnd, now, expiresAt, attributedTenantId);
        db.PriorityCreditLots.Add(lot);

        account.ApplyDelta(amountVnd);
        db.PriorityCreditLedgerEntries.Add(PriorityCreditLedger.Create(
            account.Id, Guid.Empty, CreditLedgerKind.Purchase, amountVnd,
            account.BalanceVnd, "payment", paymentId, lot.Id, key,
            $"Nạp credit VIP — gói {planCode}"));

        await db.SaveChangesAsync(ct);
        logger?.LogInformation("Credit grant: customer {CustomerId} +{Amount} plan {Plan} lot {LotId}",
            customerId, amountVnd, planCode, lot.Id);
        return CreditGrantResult.Applied;
    }

    /// <summary>PR6D: grant tặng — lot kind Adjustment, hết hạn theo expiresInDays. Idempotent theo grantId.</summary>
    public async Task<CreditGrantResult> GrantPromotionalAsync(
        Guid customerId, decimal amountVnd, int expiresInDays,
        Guid grantId, string note, DateTime? nowUtc = null, CancellationToken ct = default,
        Guid? attributedTenantId = null)
    {
        var now = (nowUtc ?? DateTime.UtcNow).ToUniversalTime();
        var key = $"grant:{grantId:N}";

        var exists = await db.PriorityCreditLedgerEntries.IgnoreQueryFilters()
            .AnyAsync(e => e.IdempotencyKey == key, ct);
        if (exists) return CreditGrantResult.AlreadyProcessed;

        var account = await db.PriorityCreditAccounts.IgnoreQueryFilters()
            .FirstOrDefaultAsync(a => a.CustomerId == customerId, ct);
        if (account == null)
        {
            account = PriorityCreditAccount.CreateFor(customerId);
            db.PriorityCreditAccounts.Add(account);
        }

        var lot = PriorityCreditLot.Create(account.Id, "staff-grant", amountVnd, now, now.AddDays(expiresInDays), attributedTenantId);
        db.PriorityCreditLots.Add(lot);

        account.ApplyDelta(amountVnd);
        db.PriorityCreditLedgerEntries.Add(PriorityCreditLedger.Create(
            account.Id, Guid.Empty, CreditLedgerKind.Adjustment, amountVnd,
            account.BalanceVnd, "grant", grantId, lot.Id, key, note));

        await db.SaveChangesAsync(ct);
        logger?.LogInformation("Credit promo grant: customer {CustomerId} +{Amount} grant {GrantId}",
            customerId, amountVnd, grantId);
        return CreditGrantResult.Applied;
    }

    public async Task<CreditBurnResult> BurnForCheckinAsync(
        Guid customerId, Guid tenantId, Guid sessionId, decimal feeVnd,
        string? note = null, DateTime? nowUtc = null, CancellationToken ct = default)
    {
        if (feeVnd <= 0)
            return CreditBurnResult.Skipped(0m);
        var now = (nowUtc ?? DateTime.UtcNow).ToUniversalTime();

        var account = await db.PriorityCreditAccounts.IgnoreQueryFilters()
            .FirstOrDefaultAsync(a => a.CustomerId == customerId, ct);
        if (account == null || account.BalanceVnd <= 0)
            return CreditBurnResult.Skipped(account?.BalanceVnd ?? 0m);

        // Idempotent theo session: đã có entry burn cho session này → skip.
        var already = await db.PriorityCreditLedgerEntries.IgnoreQueryFilters()
            .AnyAsync(e => e.ReferenceType == "session" && e.ReferenceId == sessionId
                && e.Kind == CreditLedgerKind.Burn, ct);
        if (already)
            return CreditBurnResult.Skipped(account.BalanceVnd);

        var burnable = Math.Min(feeVnd, account.BalanceVnd);
        var remaining = burnable;

        // FEFO: lot sắp hết hạn trước, lot không hết hạn (null) cuối cùng.
        // Lot đã quá hạn (chờ worker xử lý) KHÔNG được burn — semantics expiry tại ExpiresAt, không phải tại lúc worker chạy.
        // PR7D (SRS v2.3 §5.2, D5-A): 2-tầng — silo lot của tenant đang check-in trước → platform lots;
        // lot AttributedTenantId của tenant khác KHÔNG eligible (không nằm trong result set).
        var lots = (await db.PriorityCreditLots.IgnoreQueryFilters()
            .Where(l => l.AccountId == account.Id && l.Status == CreditLotStatus.Open && l.RemainingVnd > 0
                && (l.ExpiresAt == null || l.ExpiresAt > now)
                && (l.AttributedTenantId == null || l.AttributedTenantId == tenantId))
            .ToListAsync(ct))
            .OrderBy(l => l.AttributedTenantId == tenantId ? 0 : 1)
            .ThenBy(l => l.ExpiresAt == null)
            .ThenBy(l => l.ExpiresAt)
            .ThenBy(l => l.PurchasedAt)
            .ToList();

        var totalBurned = 0m;
        foreach (var lot in lots)
        {
            if (remaining <= 0) break;
            var burned = lot.BurnUpTo(remaining);
            if (burned <= 0) continue;
            remaining -= burned;
            totalBurned += burned;
            account.ApplyDelta(-burned);
            db.PriorityCreditLedgerEntries.Add(PriorityCreditLedger.Create(
                account.Id, tenantId, CreditLedgerKind.Burn, -burned,
                account.BalanceVnd, "session", sessionId, lot.Id,
                $"burn:{sessionId:N}:{lot.Id:N}",
                note ?? $"Phí check-in VIP — lot {lot.PlanCode}"));
        }

        if (totalBurned <= 0)
            // Không còn lot nào burn được (vd tất cả đã quá hạn chờ worker) — không ghi gì.
            return CreditBurnResult.Skipped(account.BalanceVnd);

        await db.SaveChangesAsync(ct);
        var partial = totalBurned < feeVnd;
        if (partial)
            logger?.LogWarning("Credit burn partial: customer {CustomerId} requested {Fee} burned {Burned} session {SessionId}",
                customerId, feeVnd, totalBurned, sessionId);
        return new CreditBurnResult(true, feeVnd, totalBurned, partial, account.BalanceVnd);
    }

    public async Task<int> ExpireDueLotsAsync(DateTime? nowUtc = null, CancellationToken ct = default)
    {
        var now = (nowUtc ?? DateTime.UtcNow).ToUniversalTime();
        var dueLots = await db.PriorityCreditLots.IgnoreQueryFilters()
            .Where(l => l.Status == CreditLotStatus.Open && l.ExpiresAt != null && l.ExpiresAt <= now)
            .ToListAsync(ct);
        if (dueLots.Count == 0) return 0;

        var expired = 0;
        foreach (var lot in dueLots)
        {
            // Idempotent per-lot: đã có entry expiry cho lot này → skip (multi-worker race).
            var key = $"expiry:{lot.Id:N}";
            var exists = await db.PriorityCreditLedgerEntries.IgnoreQueryFilters()
                .AnyAsync(e => e.IdempotencyKey == key, ct);
            if (exists) continue;

            var forfeited = lot.MarkExpired();
            if (forfeited <= 0) continue;

            var account = await db.PriorityCreditAccounts.IgnoreQueryFilters()
                .FirstOrDefaultAsync(a => a.Id == lot.AccountId, ct);
            if (account == null)
            {
                logger?.LogError("Credit lot {LotId} references missing account {AccountId}", lot.Id, lot.AccountId);
                continue;
            }
            account.ApplyDelta(-forfeited);
            db.PriorityCreditLedgerEntries.Add(PriorityCreditLedger.Create(
                account.Id, Guid.Empty, CreditLedgerKind.Expiry, -forfeited,
                account.BalanceVnd, "expiry-batch", null, lot.Id, key,
                $"Credit vé hết hạn — gói {lot.PlanCode}"));
            expired++;
        }

        await db.SaveChangesAsync(ct);
        if (expired > 0)
            logger?.LogInformation("Credit expiry: {Count} lots expired", expired);
        return expired;
    }
}
