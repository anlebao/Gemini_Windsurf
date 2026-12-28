using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace VanAn.CoreHub.Infrastructure.Security
{
    /// <summary>
    /// PHONE-HASH backfill: rows tồn tại trước migration có PhoneNumberHash=null →
    /// invisible với lookup mới. One-shot scan batch — decrypt tự động khi EF materialize,
    /// SaveChanges hook recompute hash. Idempotent, an toàn chạy mọi startup.
    /// Dùng chung cho Gateway (PG) + ShopERP (SQLite) — truyền DbContext bất kỳ map Customer.
    /// </summary>
    public static class CustomerPhoneHashBackfill
    {
        public static async Task<int> RunAsync(DbContext db, ILogger? logger = null, CancellationToken ct = default)
        {
            const int batchSize = 200;
            var totalUpdated = 0;
            while (true)
            {
                List<VanAn.Shared.Domain.Customer> batch;
                try
                {
                    // Batch theo null-hash — hook sẽ recompute khi save. AsNoTracking=false
                    // vì cần tracking để update.
                    batch = await db.Set<VanAn.Shared.Domain.Customer>()
                        .IgnoreQueryFilters()
                        .Where(c => c.PhoneNumberHash == null)
                        .OrderBy(c => c.Id)
                        .Take(batchSize)
                        .ToListAsync(ct);
                }
                catch (System.Security.Cryptography.CryptographicException ex)
                {
                    // DPDEFECT resilience: ciphertext encrypt bởi keyring service khác (shared-PG
                    // multi-service) → không decrypt được ở host này. KHÔNG crash startup —
                    // log loud + skip; rows đó chờ shared keyring hoặc re-encrypt migration.
                    logger?.LogError(ex,
                        "PHONE-HASH backfill: ciphertext không decrypt được bằng keyring hiện tại " +
                        "(shared-PG multi-service keyring mismatch — xem dp_keys volume). " +
                        "Bỏ qua backfill lần này; rows null-hash vẫn invisible với phone lookup.");
                    return totalUpdated;
                }
                if (batch.Count == 0) break;

                var updatedInBatch = 0;
                foreach (var c in batch)
                {
                    try
                    {
                        // Hook chỉ recompute khi phone modified hoặc hash null — hash đang null
                        // nên chỉ cần save là hook chạy. Touch để EF mark modified.
                        c.PhoneNumberHash = PhoneHashAccessor.ComputeHash(c.PhoneNumber);
                        if (c.PhoneNumberHash != null) updatedInBatch++;
                    }
                    catch (System.Security.Cryptography.CryptographicException ex)
                    {
                        logger?.LogWarning(ex,
                            "PHONE-HASH backfill: row {CustomerId} không decrypt được — skip", c.Id);
                    }
                }
                if (updatedInBatch == 0)
                {
                    // Không row nào tiến triển — break tránh loop vô hạn trên poison rows.
                    logger?.LogWarning("PHONE-HASH backfill: batch không row nào update được — dừng (degraded)");
                    break;
                }
                await db.SaveChangesAsync(ct);
                totalUpdated += updatedInBatch;

                // Batch cuối < size → hết rows null (trừ khi phone invalid vẫn null —
                // tránh loop vô hạn: break khi không row nào được gán hash).
                if (batch.Count < batchSize) break;
            }
            if (totalUpdated > 0)
                logger?.LogInformation("PHONE-HASH backfill: {Count} customer rows updated", totalUpdated);
            return totalUpdated;
        }
    }
}
