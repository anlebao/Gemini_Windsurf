using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using VanAn.Shared.Domain;

namespace VanAn.CoreHub.Infrastructure.Security
{
    /// <summary>
    /// PHONE-HASH: hook gọi từ SaveChanges(Async) của mọi DbContext map Customer —
    /// recompute PhoneNumberHash khi phone thay đổi (Added/Modified). Đặt logic một chỗ
    /// để VanAnDbContext (PG) + ShopERPDbContext (SQLite) không drift.
    /// </summary>
    public static class CustomerPhoneHashHook
    {
        public static void Apply(ChangeTracker changeTracker)
        {
            foreach (var entry in changeTracker.Entries<Customer>())
            {
                if (entry.State is not (EntityState.Added or EntityState.Modified)) continue;
                // Recompute khi: Added, hoặc phone property vừa đổi, hoặc hash chưa có
                // (backfill lười — mọi write sau này tự vá rows cũ).
                var phoneChanged = entry.State == EntityState.Added
                    || entry.Property(e => e.PhoneNumber).IsModified
                    || entry.Entity.PhoneNumberHash == null;
                if (phoneChanged)
                {
                    entry.Entity.PhoneNumberHash = PhoneHashAccessor.ComputeHash(entry.Entity.PhoneNumber);
                }
            }
        }
    }
}
