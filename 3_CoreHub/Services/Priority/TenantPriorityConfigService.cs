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
    IOutboxRepository? outbox = null)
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
                    next.EffectiveFrom, next.EffectiveTo, next.ChangedByUserId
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
}
