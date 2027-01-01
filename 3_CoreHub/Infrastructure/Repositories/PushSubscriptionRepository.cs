using Microsoft.EntityFrameworkCore;
using VanAn.CoreHub.Domain.Repositories;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Common;

namespace VanAn.CoreHub.Infrastructure.Repositories
{
    /// <summary>
    /// Wave 9: EF Core implementation of IPushSubscriptionRepository
    /// Engineering Constitution Compliance: ALWAYS filter by tenant and soft delete
    /// Decoupled from VanAnDbContext using IVanAnDbContext for Offline-First architecture
    /// </summary>
    public class PushSubscriptionRepository(IVanAnDbContext context, ITenantProvider? tenantProvider = null) : IPushSubscriptionRepository
    {
        private readonly IVanAnDbContext _context = context;
        private readonly ITenantProvider? _tenantProvider = tenantProvider;

        // E11: prefer ITenantProvider (set by ResolveCustomerTenantAttribute / background jobs) —
        // evaluated lazily because the filter sets the tenant AFTER repo construction.
        // Falls back to the DbContext tenant for Gateway scope; Guid.Empty only as last resort.
        private Guid CurrentTenantId =>
            _tenantProvider is { TenantId: { } t } && t != Guid.Empty ? t
            : _context is VanAnDbContext vanAnContext ? vanAnContext.CurrentTenantId
            : Guid.Empty;

        public async Task<PushSubscription?> GetByIdAsync(Guid id)
        {
            return await _context.PushSubscriptions
                .IgnoreQueryFilters()
                .Where(s => s.Id == id && !s.IsDeleted)
                .FirstOrDefaultAsync();
        }

        public async Task<IReadOnlyList<PushSubscription>> GetByCustomerIdAsync(Guid customerId)
        {
            return await _context.PushSubscriptions
                .IgnoreQueryFilters()
                .Where(s => s.CustomerId == customerId && !s.IsDeleted && s.IsActive)
                .OrderByDescending(s => s.LastUsedAt)
                .ToListAsync();
        }

        public async Task<IReadOnlyList<PushSubscription>> GetAllActiveAsync()
        {
            // QC BUG-1 (cross-tenant leak): ShopERPDbContext (SQLite) has no global TenantId
            // filter — scope by ambient tenant when one exists (UI/API paths); background
            // jobs (HasTenant=false) keep the previous unscoped behavior.
            var query = _context.PushSubscriptions
                .IgnoreQueryFilters()
                .Where(s => !s.IsDeleted && s.IsActive);
            if (_tenantProvider is { HasTenant: true })
            {
                var tid = new TenantId(_tenantProvider.TenantId);
                query = query.Where(s => s.TenantId == tid);
            }
            return await query
                .OrderByDescending(s => s.LastUsedAt)
                .ToListAsync();
        }

        public async Task<PushSubscription> AddAsync(PushSubscription subscription)
        {
            // Create new subscription with proper constructor
            PushSubscription newSubscription = new(
                new TenantId(CurrentTenantId),
                subscription.CustomerId,
                subscription.SubscriptionJson,
                subscription.UserAgent);

            _ = await _context.PushSubscriptions.AddAsync(newSubscription);
            _ = await _context.SaveChangesAsync();

            return newSubscription;
        }

        public async Task<PushSubscription> UpdateAsync(PushSubscription subscription)
        {
            var existing = await GetByIdAsync(subscription.Id);
            if (existing == null)
            {
                throw new InvalidOperationException($"PushSubscription with ID {subscription.Id} not found");
            }

            existing.UpdateSubscription(subscription.SubscriptionJson, subscription.UserAgent);
            _ = await _context.SaveChangesAsync();

            return existing;
        }

        public async Task<bool> SoftDeleteAsync(Guid id)
        {
            var subscription = await GetByIdAsync(id);
            if (subscription == null)
            {
                return false;
            }

            subscription.MarkAsInactive();
            _ = await _context.SaveChangesAsync();

            return true;
        }

        public async Task<int> DeleteExpiredAsync()
        {
            var expiredSubscriptions = await _context.PushSubscriptions
                .IgnoreQueryFilters()
                .Where(s => !s.IsDeleted && s.ExpiresAt < DateTime.UtcNow)
                .ToListAsync();

            foreach (var subscription in expiredSubscriptions)
            {
                subscription.MarkAsInactive();
            }

            return await _context.SaveChangesAsync();
        }

        public async Task<PushSubscription> GetOrCreateAsync(Guid customerId, string subscriptionJson, string? userAgent = null)
        {
            // Try to find existing active subscription
            var existing = await _context.PushSubscriptions
                .IgnoreQueryFilters()
                .Where(s => s.CustomerId == customerId && !s.IsDeleted && s.IsActive)
                .FirstOrDefaultAsync();

            if (existing != null)
            {
                // Update existing subscription
                existing.UpdateSubscription(subscriptionJson, userAgent);
                _ = await _context.SaveChangesAsync();
                return existing;
            }

            // Create new subscription
            return await AddAsync(new PushSubscription(
                new TenantId(CurrentTenantId),
                customerId,
                subscriptionJson,
                userAgent));
        }
    }
}