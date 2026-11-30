using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using VanAn.CoreHub.Infrastructure;
using VanAn.CoreHub.Infrastructure.Entities;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Common;

namespace VanAn.CoreHub.Services;

/// <summary>
/// CAFE TAKE-AWAY W3-1 (SRS D1): mã lấy đồ per-tenant per-day — application layer.
/// - Atomic increment: Counter = concurrency token → DbUpdateConcurrencyException → retry
///   (KHÔNG raw SQL upsert — tránh guard cross-provider; hoạt động cả PG lẫn SQLite test).
/// - Idempotent theo orderId (record PK = OrderId).
/// - Mã "A" + 3 số (A001..A999), reset theo ngày UTC.
/// </summary>
public class PickupCodeService(
    IVanAnDbContext db,
    ILogger<PickupCodeService> logger) : IPickupCodeService
{
    private const int MaxAttempts = 5;

    public async Task<string> GetOrCreateCodeAsync(Guid tenantId, Guid orderId, CancellationToken ct = default)
    {
        // Idempotent: order đã có mã → trả mã cũ (retry/duplicate-safe)
        var existing = await db.PickupCodeRecords
            .IgnoreQueryFilters()
            .Where(r => r.Id == orderId)
            .Select(r => r.Code)
            .FirstOrDefaultAsync(ct);
        if (existing != null)
        {
            return existing;
        }

        for (int attempt = 0; attempt < MaxAttempts; attempt++)
        {
            string day = DateTime.UtcNow.ToString("yyyy-MM-dd");
            var counter = await db.PickupCodeCounters
                .IgnoreQueryFilters() // filter tenant EXPLICIT theo predicate — an toàn kể cả khi tenant context chưa set
                .FirstOrDefaultAsync(c => c.TenantId == new TenantId(tenantId) && c.Day == day, ct);
            if (counter == null)
            {
                counter = new PickupCodeCounterEntity(new TenantId(tenantId), day);
                db.PickupCodeCounters.Add(counter);
            }

            int next = counter.Counter + 1;
            counter.SetCounter(next);
            string code = $"A{next:D3}";
            db.PickupCodeRecords.Add(new PickupCodeRecordEntity(new TenantId(tenantId), orderId, code));

            try
            {
                await db.SaveChangesAsync(ct);
                return code;
            }
            catch (DbUpdateConcurrencyException)
            {
                // Counter bị update bởi luồng khác — clear tracker + đọc lại + thử lại
                (db as DbContext)?.ChangeTracker.Clear();
                logger.LogDebug("PickupCode counter concurrency conflict (attempt {Attempt}) — retry", attempt + 1);
            }
        }

        throw new InvalidOperationException("Pickup code counter contention exceeded retry limit");
    }

    public async Task<string?> GetCodeByOrderIdAsync(Guid orderId, CancellationToken ct = default)
        => await db.PickupCodeRecords
            .IgnoreQueryFilters() // public anonymous tracking — code của chính order khách vừa đặt
            .Where(r => r.Id == orderId)
            .Select(r => r.Code)
            .FirstOrDefaultAsync(ct);

    /// <inheritdoc />
    public async Task<int?> GetEtaByOrderIdAsync(Guid orderId, CancellationToken ct = default)
        => await db.PickupCodeRecords
            .IgnoreQueryFilters()
            .Where(r => r.Id == orderId)
            .Select(r => r.EtaMinutes)
            .FirstOrDefaultAsync(ct);
}