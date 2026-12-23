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
                // Batch theo null-hash — hook sẽ recompute khi save. AsNoTracking=false
                // vì cần tracking để update.
                var batch = await db.Set<VanAn.Shared.Domain.Customer>()
                    .IgnoreQueryFilters()
                    .Where(c => c.PhoneNumberHash == null)
                    .OrderBy(c => c.Id)
                    .Take(batchSize)
                    .ToListAsync(ct);
                if (batch.Count == 0) break;

                foreach (var c in batch)
                {
                    // Hook chỉ recompute khi phone modified hoặc hash null — hash đang null
                    // nên chỉ cần save là hook chạy. Touch để EF mark modified.
                    c.PhoneNumberHash = PhoneHashAccessor.ComputeHash(c.PhoneNumber);
                }
                await db.SaveChangesAsync(ct);
                totalUpdated += batch.Count;

                // Batch cuối < size → hết rows null (trừ khi phone invalid vẫn null —
                // tránh loop vô hạn: break khi không row nào được gán hash).
                if (batch.Count < batchSize || batch.All(c => c.PhoneNumberHash == null)) break;
            }
            if (totalUpdated > 0)
                logger?.LogInformation("PHONE-HASH backfill: {Count} customer rows updated", totalUpdated);
            return totalUpdated;
        }
    }
}
