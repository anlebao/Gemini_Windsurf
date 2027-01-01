using Microsoft.EntityFrameworkCore;
using VanAn.CoreHub.Domain.Repositories;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Common;

namespace VanAn.CoreHub.Infrastructure.Repositories
{
    /// <summary>
    /// EF Core implementation of ICustomerRepository
    /// Engineering Constitution Compliance: ALWAYS filter by tenant and soft delete
    /// Decoupled from VanAnDbContext using IVanAnDbContext for Offline-First architecture
    /// </summary>
    public class CustomerRepository(IVanAnDbContext context, ITenantProvider? tenantProvider = null) : ICustomerRepository
    {
        private readonly IVanAnDbContext _context = context;
        private readonly Guid _currentTenantId = context is VanAnDbContext vanAnContext ? vanAnContext.CurrentTenantId : Guid.Empty;
        private readonly ITenantProvider? _tenantProvider = tenantProvider;

        // QC BUG-1 (cross-tenant leak): ShopERPDbContext (SQLite) không có global TenantId
        // filter — chỉ VanAnDbContext (PG) có. Shop chia sẻ 1 DB nhiều tenant (demo) →
        // mọi read path phải tự scope. Chỉ áp khi ambient tenant tồn tại (UI/API path);
        // background jobs (HasTenant=false) giữ hành vi cũ — đọc toàn DB (per-tenant
        // deployment) hoặc toàn bộ rows (shared-DB internal flows).
        private IQueryable<Customer> ScopeToCurrentTenant(IQueryable<Customer> query)
        {
            if (_tenantProvider is not { HasTenant: true }) return query;
            var tid = new TenantId(_tenantProvider.TenantId);
            return query.Where(c => c.TenantId == tid);
        }

        public async Task<Customer?> GetByIdAsync(Guid id)
        {
            return await ScopeToCurrentTenant(_context.Customers)
                .Where(c => c.Id == id && !c.IsDeleted)
                .FirstOrDefaultAsync();
        }

        public async Task<Customer?> GetByDeviceIdAsync(Guid deviceId)
        {
            // 2026-09-25: deterministic ordering — a device can accumulate multiple customer rows
            // (guest stubs recreated after each merge + real login accounts). Prefer the highest
            // IdentityLevel (Verified > Social > Guest) then newest — so an order's loyalty/identity
            // resolution lands on the customer's REAL account, not a random stub.
            return await ScopeToCurrentTenant(_context.Customers)
                .Where(c => c.DeviceId == deviceId && !c.IsDeleted)
                .OrderByDescending(c => c.IdentityLevel)
                .ThenByDescending(c => c.CreatedAt)
                .FirstOrDefaultAsync();
        }

        public async Task<Customer?> GetRealAccountByDeviceIdAsync(Guid deviceId)
        {
            // 2026-10-17: cross-tenant real-account resolution for the loyalty award path.
            // Guest stubs excluded — only an account the customer can log into is worth
            // attaching points to (prod incident 2026-10-17: 3000 pts landed on an
            // invisible same-tenant stub while the real account lived on another tenant).
            return await _context.Customers
                .IgnoreQueryFilters()
                .Where(c => c.DeviceId == deviceId && !c.IsDeleted && c.IdentityLevel != IdentityLevel.Guest)
                .OrderByDescending(c => c.IdentityLevel)
                .ThenByDescending(c => c.CreatedAt)
                .FirstOrDefaultAsync();
        }

        public async Task<Customer?> GetAnyCustomerByDeviceIdAsync(Guid deviceId)
        {
            // ATRS-21: cross-tenant lookup including Guest stubs — internal token endpoint
            // (passkey login) has no ambient tenant; without this each login minted a new stub.
            return await _context.Customers
                .IgnoreQueryFilters()
                .Where(c => c.DeviceId == deviceId && !c.IsDeleted)
                .OrderByDescending(c => c.IdentityLevel)
                .ThenByDescending(c => c.CreatedAt)
                .FirstOrDefaultAsync();
        }

        public async Task<IReadOnlyList<Customer>> GetAllActiveAsync()
        {
            return await ScopeToCurrentTenant(_context.Customers)
                .Where(c => !c.IsDeleted)
                .OrderBy(c => c.FullName)
                .ToListAsync();
        }

        public async Task<Customer> AddAsync(Customer customer)
        {
            // Ensure TenantId matches the current context tenant (callers may pass Guid.Empty or wrong tenant)
            if (_currentTenantId != Guid.Empty && customer.TenantId.Value != _currentTenantId)
            {
                ((DbContext)_context).Entry(customer).Property(nameof(Customer.TenantId)).CurrentValue = new TenantId(_currentTenantId);
            }

            _ = await _context.Customers.AddAsync(customer);
            _ = await _context.SaveChangesAsync();

            return customer;
        }

        public async Task<Customer> UpdateAsync(Customer customer)
        {
            // Security: Verify customer belongs to current tenant and is not deleted
            Customer? existingCustomer = await GetByIdAsync(customer.Id) ?? throw new InvalidOperationException("Customer not found or access denied");

            // Update existing customer properties
            existingCustomer.UpdateCustomerDetails(customer.FullName, customer.PhoneNumber, customer.Email, customer.CustomerTier, customer.DeviceId, customer.IsActive);

            _ = await _context.SaveChangesAsync();

            return existingCustomer;
        }

        public async Task<bool> SoftDeleteAsync(Guid id)
        {
            Customer? customer = await GetByIdAsync(id);
            if (customer == null)
            {
                return false;
            }

            customer.SoftDelete();

            _ = await _context.SaveChangesAsync();
            return true;
        }

        public async Task<bool> ExistsByDeviceIdAsync(Guid deviceId)
        {
            return await ScopeToCurrentTenant(_context.Customers)
                .AnyAsync(c => c.DeviceId == deviceId && !c.IsDeleted);
        }

        public async Task<Customer?> GetWithOrdersAsync(Guid id)
        {
            return await ScopeToCurrentTenant(_context.Customers)
                .Include(c => c.Orders)
                .Where(c => c.Id == id && !c.IsDeleted)
                .FirstOrDefaultAsync();
        }

        public async Task<Customer?> GetByPhoneAsync(string phoneNumber)
        {
            // PHONE-HASH: equality trên PhoneNumber ciphertext KHÔNG BAO GIỜ match (random-IV
            // encryption) — lookup qua deterministic HMAC tail-9. Multi-format input
            // (0xxx/84xxx/+84xxx) canonical về cùng hash.
            var hash = Security.PhoneHashAccessor.ComputeHash(phoneNumber);
            if (hash == null) return null;
            return await ScopeToCurrentTenant(_context.Customers)
                .Where(c => c.PhoneNumberHash == hash && !c.IsDeleted)
                .FirstOrDefaultAsync();
        }

        /// <summary>
        /// Phase 5 + WS-2: Get customers matching segmentation criteria for bulk push campaigns + CRM list.
        /// WS-2 additions: MinPointBalance/MaxPointBalance (join LoyaltyRewards), BirthdayMonth, LastOrderWithinDays.
        /// </summary>
        public async Task<IReadOnlyList<Customer>> GetBySegmentAsync(CustomerSegmentCriteria criteria)
        {
            IQueryable<Customer> query = ScopeToCurrentTenant(_context.Customers)
                .Where(c => !c.IsDeleted && c.IsActive);

            if (!string.IsNullOrEmpty(criteria.CustomerTier))
                query = query.Where(c => c.CustomerTier == criteria.CustomerTier);

            if (criteria.MinIdentityLevel.HasValue)
                query = query.Where(c => c.IdentityLevel >= criteria.MinIdentityLevel.Value);

            if (criteria.MinTotalSpent.HasValue)
                query = query.Where(c => c.TotalSpent >= criteria.MinTotalSpent.Value);

            if (criteria.MaxTotalSpent.HasValue)
                query = query.Where(c => c.TotalSpent <= criteria.MaxTotalSpent.Value);

            // WS-2: LastOrderWithinDays convenience filter (convert to LastOrderAfter)
            DateTime? lastOrderAfter = criteria.LastOrderAfter;
            if (criteria.LastOrderWithinDays.HasValue && criteria.LastOrderWithinDays.Value > 0)
            {
                DateTime computed = DateTime.UtcNow.AddDays(-criteria.LastOrderWithinDays.Value);
                lastOrderAfter = lastOrderAfter.HasValue && lastOrderAfter.Value > computed ? lastOrderAfter.Value : computed;
            }

            if (lastOrderAfter.HasValue)
                query = query.Where(c => c.LastOrderDate >= lastOrderAfter.Value);

            if (criteria.LastOrderBefore.HasValue)
                query = query.Where(c => c.LastOrderDate <= criteria.LastOrderBefore.Value);

            // WS-2: Birthday month filter (1-12)
            if (criteria.BirthdayMonth.HasValue && criteria.BirthdayMonth.Value >= 1 && criteria.BirthdayMonth.Value <= 12)
                query = query.Where(c => c.Birthday != null && c.Birthday.Value.Month == criteria.BirthdayMonth.Value);

            if (criteria.HasPushSubscription)
            {
                // Join with PushSubscriptions to find customers with active push subscriptions
                var customerIdsWithPush = _context.PushSubscriptions
                    .Where(ps => ps.IsActive && !ps.IsDeleted)
                    .Select(ps => ps.CustomerId)
                    .Distinct();

                query = query.Where(c => customerIdsWithPush.Contains(c.Id));
            }

            // WS-2: Loyalty points range filter (join LoyaltyRewards table)
            if (criteria.MinPointBalance.HasValue || criteria.MaxPointBalance.HasValue)
            {
                var rewardsQuery = _context.LoyaltyRewards.AsQueryable();
                if (criteria.MinPointBalance.HasValue)
                    rewardsQuery = rewardsQuery.Where(r => r.PointBalance >= criteria.MinPointBalance.Value);
                if (criteria.MaxPointBalance.HasValue)
                    rewardsQuery = rewardsQuery.Where(r => r.PointBalance <= criteria.MaxPointBalance.Value);

                var customerIdsWithPoints = rewardsQuery
                    .Select(r => r.CustomerId)
                    .Distinct();

                query = query.Where(c => customerIdsWithPoints.Contains(c.Id));
            }

            return await query
                .OrderBy(c => c.FullName)
                .ToListAsync();
        }

        /// <summary>
        /// Loyalty-C WS-B: Get all active customers whose birthday (month + day) matches today's UTC date.
        /// Birthday is stored as date-only; comparison is on Month + Day only (year ignored for annual recurrence).
        /// </summary>
        public async Task<IReadOnlyList<Customer>> GetCustomersWithBirthdayTodayAsync()
        {
            DateTime todayUtc = DateTime.UtcNow.Date;
            int month = todayUtc.Month;
            int day = todayUtc.Day;

            return await ScopeToCurrentTenant(_context.Customers)
                .Where(c => !c.IsDeleted && c.IsActive && c.Birthday != null && c.Birthday.Value.Month == month && c.Birthday.Value.Day == day)
                .OrderBy(c => c.FullName)
                .ToListAsync();
        }

        /// <summary>
        /// AF-P1-T1: Get ALL active, non-deleted customers across ALL tenants (SystemAdmin only).
        /// IgnoreQueryFilters bypasses the global TenantId filter so customers from every tenant
        /// are returned regardless of the ambient ITenantProvider context. Ordered by TenantId
        /// then FullName for stable cross-tenant grouping in the SystemAdmin UI.
        /// </summary>
        public async Task<IReadOnlyList<Customer>> GetAllCustomersAcrossTenantsAsync()
        {
            return await _context.Customers
                .IgnoreQueryFilters()  // Bypass global TenantId filter — SystemAdmin only
                .Where(c => !c.IsDeleted && c.IsActive)
                .OrderBy(c => c.TenantId)  // Group by tenant for UI
                .ThenBy(c => c.FullName)
                .ToListAsync();
        }
    }
}
