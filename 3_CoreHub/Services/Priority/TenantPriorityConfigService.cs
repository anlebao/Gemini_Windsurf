using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using VanAn.CoreHub.Infrastructure;
using VanAn.CoreHub.Infrastructure.Messaging;
using VanAn.Shared.Domain;

namespace VanAn.CoreHub.Services.Priority;

/// <summary>Kết quả resolve fee cho một đơn — snapshot-only, deterministic.</summary>
public sealed record PriorityFeeResolution(
    bool Applies,
    decimal FeeAmount,
    int? ConfigVersion,
    TenantPriorityConfig? Config);

public interface ITenantPriorityConfigService
{
    /// <summary>Row config mới nhất có hiệu lực tại <paramref name="atUtc"/> (null = chưa config).</summary>
    Task<TenantPriorityConfig?> ResolveConfigAsync(TenantId tenantId, DateTime atUtc, CancellationToken ct = default);

    /// <summary>Pure compute — rounding AwayFromZero về đồng nguyên; base = max(0, subTotal − discount).</summary>
    decimal ComputeFee(TenantPriorityConfig config, decimal subTotal, decimal discountAmount);

    /// <summary>Flag check + resolve + compute — dùng cho checkout/fee-preview. Flag OFF → Applies=false.</summary>
    Task<PriorityFeeResolution> ResolveAndComputeAsync(
        TenantId tenantId, DateTime atUtc, decimal subTotal, decimal discountAmount,
        bool tenantFlagOn, CancellationToken ct = default);

    /// <summary>
    /// Append-only upsert: row mới Version = max+1; row đang hiệu lực được đóng bằng
    /// EffectiveTo = new.EffectiveFrom (không sửa giá trị gốc). Race unique (TenantId,Version)
    /// → đọc lại winner, bubble InvalidOperationException nếu không tìm thấy.
    /// </summary>
    Task<TenantPriorityConfig> UpsertConfigAsync(
        TenantId tenantId, ServiceFeeMode mode, decimal? percent, decimal? fixedVnd,
        DateTime effectiveFrom, string? reason, Guid? changedBy, CancellationToken ct = default);

    /// <summary>
    /// PR3A (D-FEE.2): owner xác nhận đã chốt cách trình bày phụ thu với kế toán trưởng.
    /// Blocking gate — fee chỉ thu khi confirmed. Outbox PriorityConfigChanged
    /// (payload accountantConfirm) sync state sang PG replica cho checkout.
    /// </summary>
    Task<TenantPriorityConfig> ConfirmAccountantChecklistAsync(
        TenantId tenantId, string confirmedByName, Guid? userId, CancellationToken ct = default);

    /// <summary>PR3A: rút xác nhận → fee ngừng thu trên order mới ngay (order cũ snapshot giữ nguyên).</summary>
    Task<TenantPriorityConfig> UnconfirmAccountantChecklistAsync(
        TenantId tenantId, Guid? userId, CancellationToken ct = default);

    /// <summary>PR4B (G-7): owner opt-in AI guidance assist — default OFF, sync sang PG replica.</summary>
    Task<TenantPriorityConfig> SetAiGuidanceEnabledAsync(
        TenantId tenantId, bool enabled, Guid? userId, CancellationToken ct = default);

    /// <summary>PR6C3 (SRS v2.2): phí check-in VIP + discount annual 10–15% — in-place version hiện tại.</summary>
    Task<TenantPriorityConfig> SetVipCheckinPricingAsync(
        TenantId tenantId, decimal feeVnd, int? annualDiscountPercent, Guid? userId, CancellationToken ct = default);

    /// <summary>PR7B (SRS v2.3 §4.2): tenant opt-in bán gói VIP riêng + % settle — in-place version hiện tại.</summary>
    Task<TenantPriorityConfig> SetVipSiloAsync(
        TenantId tenantId, bool enabled, decimal? settlementPercent, Guid? userId, CancellationToken ct = default);
}

/// <summary>
/// PR2D (VanAn Priority service fee): resolve + compute + append-only upsert.
/// Generic trên <see cref="IVanAnDbContext"/> — chạy được cả ShopERP SQLite (canonical)
/// lẫn Gateway PG (replica cho checkout). No retroactive: fee snapshot vào Order tại
/// creation; config đổi sau không ảnh hưởng đơn đã tạo.
/// </summary>
public class TenantPriorityConfigService(
    IVanAnDbContext db,
    ILogger<TenantPriorityConfigService>? logger = null,
    IOutboxRepository? outbox = null,
    IAuditTrailService? audit = null)
    : ITenantPriorityConfigService
{
    private static readonly JsonSerializerOptions SyncJsonOpts = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
    public async Task<TenantPriorityConfig?> ResolveConfigAsync(TenantId tenantId, DateTime atUtc, CancellationToken ct = default)
    {
        var at = atUtc.ToUniversalTime();
        // Resolve mới nhất: ưu tiên EffectiveFrom gần nhất ≤ at; EffectiveTo null hoặc > at.
        return await db.TenantPriorityConfigs
            .Where(c => c.TenantId == tenantId
                        && c.EffectiveFrom <= at
                        && (c.EffectiveTo == null || c.EffectiveTo > at))
            .OrderByDescending(c => c.EffectiveFrom)
            .ThenByDescending(c => c.Version)
            .FirstOrDefaultAsync(ct);
    }

    public decimal ComputeFee(TenantPriorityConfig config, decimal subTotal, decimal discountAmount)
    {
        ArgumentNullException.ThrowIfNull(config);
        return config.ServiceFeeMode switch
        {
            ServiceFeeMode.None => 0m,
            ServiceFeeMode.PercentOfOrder => ComputePercent(config.ServiceFeePercent ?? 0m, subTotal, discountAmount),
            ServiceFeeMode.FixedPerVisit or ServiceFeeMode.FixedPerOrder
                => Math.Max(0m, config.ServiceFeeFixedVnd ?? 0m),
            _ => 0m
        };
    }

    private static decimal ComputePercent(decimal percent, decimal subTotal, decimal discountAmount)
    {
        if (percent <= 0m) return 0m;
        var feeBase = Math.Max(0m, subTotal - discountAmount);
        if (feeBase <= 0m) return 0m;
        // Rounding: AwayFromZero về đồng nguyên (card §4.2).
        return Math.Round(feeBase * percent / 100m, 0, MidpointRounding.AwayFromZero);
    }

    public async Task<PriorityFeeResolution> ResolveAndComputeAsync(
        TenantId tenantId, DateTime atUtc, decimal subTotal, decimal discountAmount,
        bool tenantFlagOn, CancellationToken ct = default)
    {
        if (!tenantFlagOn)
            return new PriorityFeeResolution(false, 0m, null, null);

        var config = await ResolveConfigAsync(tenantId, atUtc, ct);
        if (config is null || config.ServiceFeeMode == ServiceFeeMode.None)
            return new PriorityFeeResolution(false, 0m, null, config);

        // PR3A (D-FEE.2 note — BLOCKING GATE): chưa xác nhận kế toán trưởng → không thu.
        // Config trả về để UI/ops biết "configured nhưng unconfirmed".
        if (config.AccountantConfirmedAt is null)
            return new PriorityFeeResolution(false, 0m, config.Version, config);

        var fee = ComputeFee(config, subTotal, discountAmount);
        if (fee <= 0m)
            return new PriorityFeeResolution(false, 0m, config.Version, config);

        return new PriorityFeeResolution(true, fee, config.Version, config);
    }

    public async Task<TenantPriorityConfig> UpsertConfigAsync(
        TenantId tenantId, ServiceFeeMode mode, decimal? percent, decimal? fixedVnd,
        DateTime effectiveFrom, string? reason, Guid? changedBy, CancellationToken ct = default)
    {
        var from = effectiveFrom.ToUniversalTime();

        // Append-only: không sửa row cũ — chỉ đóng EffectiveTo của row đang "open".
        var maxVersion = await db.TenantPriorityConfigs
            .Where(c => c.TenantId == tenantId)
            .Select(c => (int?)c.Version)
            .MaxAsync(ct) ?? 0;

        var openRows = await db.TenantPriorityConfigs
            .Where(c => c.TenantId == tenantId && c.EffectiveTo == null)
            .ToListAsync(ct);
        foreach (var row in openRows)
        {
            if (from <= row.EffectiveFrom)
            {
                // Back-date upsert trước row hiện tại — chain lỗi → reject (giữ deterministic).
                throw new InvalidOperationException(
                    $"EffectiveFrom {from:o} precedes an open version (v{row.Version} from {row.EffectiveFrom:o}) — append-only chain requires EffectiveFrom after it.");
            }
            row.CloseAt(from);
        }

        var next = TenantPriorityConfig.Create(tenantId, mode, percent, fixedVnd,
            from, maxVersion + 1, reason, changedBy);
        // PR6C3: carry-forward VIP checkin pricing từ version trước — pricing độc lập vòng đời fee version.
        var prevPricing = openRows.OrderByDescending(r => r.Version).FirstOrDefault();
        if (prevPricing?.VipCheckinFeeVnd is not null || prevPricing?.AnnualDiscountPercent is not null)
            next.SetVipCheckinPricing(prevPricing.VipCheckinFeeVnd ?? 0m, prevPricing.AnnualDiscountPercent);
        // PR7B: carry-forward VIP silo flag — cùng lifecycle độc lập như pricing.
        if (prevPricing is not null && (prevPricing.VipSiloEnabled || prevPricing.VipSiloSettlementPercent is not null))
            next.SetVipSilo(prevPricing.VipSiloEnabled, prevPricing.VipSiloSettlementPercent);
        db.TenantPriorityConfigs.Add(next);

        // Outbox up-sync (ShopERP canonical → Gateway PG replica) enqueue TRƯỚC
        // SaveChanges → atomic cùng config write (precedent ShopFeatureSettingsService).
        // Gateway-side calls cũng emit — NATS subject vanan.shoperp.* chỉ ShopERP publish,
        // nên PG replica không bị loop (DataSyncSubscriber upsert trực tiếp, không qua service).
        if (outbox is not null)
        {
            var closedIds = openRows.Select(r => r.Id).Where(id => id != next.Id).ToArray();
            var payload = JsonSerializer.Serialize(new
            {
                eventId = Guid.NewGuid(),
                tenantId = tenantId.Value,
                occurredAtUtc = DateTime.UtcNow,
                closedIds,
                config = new
                {
                    next.Id, next.Version, mode = next.ServiceFeeMode.ToString(),
                    next.ServiceFeePercent, next.ServiceFeeFixedVnd,
                    next.EffectiveFrom, next.EffectiveTo, next.ChangedByUserId,
                    next.EnableAiGuidance, next.VipCheckinFeeVnd, next.AnnualDiscountPercent, next.VipSiloEnabled, next.VipSiloSettlementPercent
                }
            }, SyncJsonOpts);
            await outbox.EnqueueAsync(new OutboxEvent(
                tenantId, new ElectronicInvoiceId(Guid.Empty),
                EventTypes.PriorityConfigChanged, payload, correlationId: next.Id), ct);
        }

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // Race (TenantId,Version) unique → đọc lại winner.
            if (db is DbContext ctx) ctx.ChangeTracker.Clear();
            var winner = await db.TenantPriorityConfigs
                .Where(c => c.TenantId == tenantId && c.Version == next.Version)
                .FirstOrDefaultAsync(ct)
                ?? throw new InvalidOperationException(
                    "Priority config upsert lost unique race but no winning row found.");
            logger?.LogWarning("Priority config upsert race for tenant {TenantId} v{Version} — returning winner {Id}",
                tenantId.Value, next.Version, winner.Id);
            return winner;
        }

        logger?.LogInformation(
            "Priority config v{Version} upserted for tenant {TenantId}: mode={Mode} percent={Percent} fixed={Fixed} from={From}",
            next.Version, tenantId.Value, next.ServiceFeeMode, next.ServiceFeePercent, next.ServiceFeeFixedVnd, next.EffectiveFrom);
        return next;
    }

    public async Task<TenantPriorityConfig> ConfirmAccountantChecklistAsync(
        TenantId tenantId, string confirmedByName, Guid? userId, CancellationToken ct = default)
        => await ApplyAccountantConfirmAsync(tenantId, confirmedByName, userId, confirm: true, ct);

    public async Task<TenantPriorityConfig> UnconfirmAccountantChecklistAsync(
        TenantId tenantId, Guid? userId, CancellationToken ct = default)
        => await ApplyAccountantConfirmAsync(tenantId, null, userId, confirm: false, ct);

    /// <summary>
    /// Confirm/unconfirm trên row đang hiệu lực → enqueue accountantConfirm payload
    /// (cùng event PriorityConfigChanged — subscriber apply state lên row khớp Id).
    /// </summary>
    private async Task<TenantPriorityConfig> ApplyAccountantConfirmAsync(
        TenantId tenantId, string? confirmedByName, Guid? userId, bool confirm, CancellationToken ct)
    {
        var row = await ResolveConfigAsync(tenantId, DateTime.UtcNow, ct);
        if (row is null)
            throw new InvalidOperationException($"Tenant {tenantId.Value} chưa có priority config — upsert fee trước khi confirm checklist.");

        var oldState = row.AccountantConfirmedAt;
        if (confirm)
            row.ConfirmAccountantChecklist(confirmedByName!, userId, DateTime.UtcNow);
        else
            row.UnconfirmAccountantChecklist();

        // Card T13: audit cùng transaction — confirm/unconfirm là hành động compliance
        // (ai xác nhận, khi nào) nên phải trace được, không chỉ log.
        if (audit is not null)
        {
            await audit.LogUpdateAsync(
                VanAn.Shared.Domain.Audit.AuditableEntityType.TenantPriorityConfig, row.Id,
                JsonSerializer.Serialize(new { accountantConfirmedAt = oldState }),
                JsonSerializer.Serialize(new
                {
                    row.AccountantConfirmedAt,
                    row.AccountantConfirmedByName,
                    row.AccountantConfirmedByUserId
                }),
                correlationId: row.Id.ToString(), cancellationToken: ct);
        }

        if (outbox is not null)
        {
            var payload = JsonSerializer.Serialize(new
            {
                eventId = Guid.NewGuid(),
                tenantId = tenantId.Value,
                occurredAtUtc = DateTime.UtcNow,
                accountantConfirm = new
                {
                    configId = row.Id,
                    row.Version,
                    row.AccountantConfirmedAt,
                    row.AccountantConfirmedByName,
                    row.AccountantConfirmedByUserId
                },
                // Full snapshot — replica PK khác canonical (Create() mint Id mới) nên
                // confirm-only event phải tự upsert được khi NATS giao out-of-order.
                config = new
                {
                    row.Id, row.Version, mode = row.ServiceFeeMode.ToString(),
                    row.ServiceFeePercent, row.ServiceFeeFixedVnd,
                    row.EffectiveFrom, row.EffectiveTo, row.ChangedByUserId,
                    row.EnableAiGuidance, row.VipCheckinFeeVnd, row.AnnualDiscountPercent, row.VipSiloEnabled, row.VipSiloSettlementPercent
                }
            }, SyncJsonOpts);
            await outbox.EnqueueAsync(new OutboxEvent(
                tenantId, new ElectronicInvoiceId(Guid.Empty),
                EventTypes.PriorityConfigChanged, payload, correlationId: row.Id), ct);
        }

        await db.SaveChangesAsync(ct);
        logger?.LogInformation(
            "Priority config v{Version} tenant {TenantId}: accountant checklist {Action} by {UserId}",
            row.Version, tenantId.Value, confirm ? "confirmed" : "unconfirmed", userId);
        return row;
    }

    /// <summary>
    /// PR4B (G-7): toggle AI guidance trên row đang hiệu lực → enqueue aiGuidance payload
    /// + enableAiGuidance trong config snapshot (out-of-order: subscriber tự upsert+apply).
    /// </summary>
    public async Task<TenantPriorityConfig> SetAiGuidanceEnabledAsync(
        TenantId tenantId, bool enabled, Guid? userId, CancellationToken ct = default)
    {
        var row = await ResolveConfigAsync(tenantId, DateTime.UtcNow, ct);
        if (row is null)
            throw new InvalidOperationException($"Tenant {tenantId.Value} chưa có priority config — upsert fee trước khi bật AI guidance.");

        var oldState = row.EnableAiGuidance;
        row.SetAiGuidanceEnabled(enabled, userId);

        if (audit is not null && oldState != enabled)
        {
            await audit.LogUpdateAsync(
                VanAn.Shared.Domain.Audit.AuditableEntityType.TenantPriorityConfig, row.Id,
                JsonSerializer.Serialize(new { enableAiGuidance = oldState }),
                JsonSerializer.Serialize(new { enableAiGuidance = enabled, changedByUserId = userId }),
                correlationId: row.Id.ToString(), cancellationToken: ct);
        }

        if (outbox is not null)
        {
            var payload = JsonSerializer.Serialize(new
            {
                eventId = Guid.NewGuid(),
                tenantId = tenantId.Value,
                occurredAtUtc = DateTime.UtcNow,
                aiGuidance = new
                {
                    configId = row.Id,
                    row.Version,
                    enableAiGuidance = enabled,
                    changedByUserId = userId
                },
                config = new
                {
                    row.Id, row.Version, mode = row.ServiceFeeMode.ToString(),
                    row.ServiceFeePercent, row.ServiceFeeFixedVnd,
                    row.EffectiveFrom, row.EffectiveTo, row.ChangedByUserId,
                    row.EnableAiGuidance, row.VipCheckinFeeVnd, row.AnnualDiscountPercent, row.VipSiloEnabled, row.VipSiloSettlementPercent
                }
            }, SyncJsonOpts);
            await outbox.EnqueueAsync(new OutboxEvent(
                tenantId, new ElectronicInvoiceId(Guid.Empty),
                EventTypes.PriorityConfigChanged, payload, correlationId: row.Id), ct);
        }

        await db.SaveChangesAsync(ct);
        logger?.LogInformation(
            "Priority config v{Version} tenant {TenantId}: AI guidance {State} by {UserId}",
            row.Version, tenantId.Value, enabled ? "enabled" : "disabled", userId);
        return row;
    }

    /// <summary>
    /// PR6C3 (SRS v2.2): tenant owner thiết lập phí check-in VIP + discount annual — in-place
    /// trên version row hiện tại (precedent AI guidance), sync full snapshot sang PG replica
    /// để burn subscriber đọc. Nếu tenant chưa có config row nào → tạo version 1 mode None.
    /// </summary>
    public async Task<TenantPriorityConfig> SetVipCheckinPricingAsync(
        TenantId tenantId, decimal feeVnd, int? annualDiscountPercent, Guid? userId, CancellationToken ct = default)
    {
        var row = await ResolveConfigAsync(tenantId, DateTime.UtcNow, ct);
        if (row is null)
        {
            // Tenant chưa từng config fee — tạo version 1 mode None rồi set pricing.
            row = TenantPriorityConfig.Create(tenantId, ServiceFeeMode.None, null, null,
                DateTime.UtcNow, 1, "VIP checkin pricing initial", userId);
            db.TenantPriorityConfigs.Add(row);
        }

        row.SetVipCheckinPricing(feeVnd, annualDiscountPercent);

        if (outbox is not null)
        {
            var payload = JsonSerializer.Serialize(new
            {
                eventId = Guid.NewGuid(),
                tenantId = tenantId.Value,
                occurredAtUtc = DateTime.UtcNow,
                vipCheckinPricing = new
                {
                    configId = row.Id,
                    row.Version,
                    feeVnd,
                    annualDiscountPercent,
                    changedByUserId = userId
                },
                config = new
                {
                    row.Id, row.Version, mode = row.ServiceFeeMode.ToString(),
                    row.ServiceFeePercent, row.ServiceFeeFixedVnd,
                    row.EffectiveFrom, row.EffectiveTo, row.ChangedByUserId,
                    row.EnableAiGuidance, row.VipCheckinFeeVnd, row.AnnualDiscountPercent, row.VipSiloEnabled, row.VipSiloSettlementPercent
                }
            }, SyncJsonOpts);
            await outbox.EnqueueAsync(new OutboxEvent(
                tenantId, new ElectronicInvoiceId(Guid.Empty),
                EventTypes.PriorityConfigChanged, payload, correlationId: row.Id), ct);
        }

        await db.SaveChangesAsync(ct);
        logger?.LogInformation(
            "Priority config tenant {TenantId}: VIP checkin fee {Fee}đ discount {Discount}% by {UserId}",
            tenantId.Value, feeVnd, annualDiscountPercent, userId);
        return row;
    }

    /// <summary>
    /// PR7B (SRS v2.3 §4.2): owner bật/tắt bán gói VIP riêng + % settle — in-place trên
    /// version hiện tại (precedent VIP pricing), sync full snapshot sang PG replica để
    /// PrioritySalesModeResolver + plan-buy path đọc. Tenant chưa có config → tạo v1 mode None.
    /// </summary>
    public async Task<TenantPriorityConfig> SetVipSiloAsync(
        TenantId tenantId, bool enabled, decimal? settlementPercent, Guid? userId, CancellationToken ct = default)
    {
        var row = await ResolveConfigAsync(tenantId, DateTime.UtcNow, ct);
        if (row is null)
        {
            row = TenantPriorityConfig.Create(tenantId, ServiceFeeMode.None, null, null,
                DateTime.UtcNow, 1, "VIP silo initial", userId);
            db.TenantPriorityConfigs.Add(row);
        }

        row.SetVipSilo(enabled, settlementPercent);

        if (outbox is not null)
        {
            var payload = JsonSerializer.Serialize(new
            {
                eventId = Guid.NewGuid(),
                tenantId = tenantId.Value,
                occurredAtUtc = DateTime.UtcNow,
                vipSilo = new
                {
                    configId = row.Id,
                    row.Version,
                    enabled,
                    settlementPercent,
                    changedByUserId = userId
                },
                config = new
                {
                    row.Id, row.Version, mode = row.ServiceFeeMode.ToString(),
                    row.ServiceFeePercent, row.ServiceFeeFixedVnd,
                    row.EffectiveFrom, row.EffectiveTo, row.ChangedByUserId,
                    row.EnableAiGuidance, row.VipCheckinFeeVnd, row.AnnualDiscountPercent,
                    row.VipSiloEnabled, row.VipSiloSettlementPercent
                }
            }, SyncJsonOpts);
            await outbox.EnqueueAsync(new OutboxEvent(
                tenantId, new ElectronicInvoiceId(Guid.Empty),
                EventTypes.PriorityConfigChanged, payload, correlationId: row.Id), ct);
        }

        await db.SaveChangesAsync(ct);
        logger?.LogInformation(
            "Priority config tenant {TenantId}: VIP silo {State} settle={Settle} by {UserId}",
            tenantId.Value, enabled ? "enabled" : "disabled", settlementPercent, userId);
        return row;
    }
}
