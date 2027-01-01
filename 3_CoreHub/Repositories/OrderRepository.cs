using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Common;
using VanAn.CoreHub.Infrastructure;

namespace VanAn.CoreHub.Repositories
{
    /// <summary>
    /// Repository implementation for Order entities
    /// Implements 5-layer protection: Domain, EF Core, Repository, Service, API
    /// </summary>
    public class OrderRepository(IVanAnDbContext context, ILogger<OrderRepository> logger, ITenantProvider? tenantProvider = null) : IOrderRepository
    {
        private readonly IVanAnDbContext _context = context;
        private readonly ILogger<OrderRepository> _logger = logger;
        private readonly ITenantProvider? _tenantProvider = tenantProvider;

        // QC BUG-1 (cross-tenant leak): ShopERPDbContext (SQLite) has no global TenantId
        // filter — only VanAnDbContext (PG) does. Scope reads when an ambient tenant
        // exists (UI/API paths); background jobs (HasTenant=false) keep unscoped behavior.
        private IQueryable<Order> ScopeToCurrentTenant(IQueryable<Order> query)
        {
            if (_tenantProvider is not { HasTenant: true }) return query;
            var tid = new TenantId(_tenantProvider.TenantId);
            return query.Where(o => o.TenantId == tid);
        }

        public async Task<Order?> GetByIdAsync(OrderId id, TenantId tenantId, CancellationToken cancellationToken = default)
        {
            try
            {
                return await _context.Orders
                    .FirstOrDefaultAsync(o => o.Id == id.Value && o.TenantId == tenantId, cancellationToken);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error getting order {OrderId} for tenant {TenantId}", id.Value, tenantId.Value);
                return null;
            }
        }

        public async Task<IEnumerable<Order>> GetByTenantAsync(TenantId tenantId, CancellationToken cancellationToken = default)
        {
            try
            {
                return await _context.Orders
                    .AsNoTracking()
                    .Where(o => o.TenantId == tenantId)
                    .OrderByDescending(o => o.CreatedAt)
                    .ToListAsync(cancellationToken);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error getting orders for tenant {TenantId}", tenantId.Value);
                return new List<Order>();
            }
        }

        /// <inheritdoc />
        public async Task<IEnumerable<Order>> GetByCustomerIdAsync(Guid customerId, TenantId tenantId, int take = 20, CancellationToken cancellationToken = default)
        {
            try
            {
                return await _context.Orders
                    .AsNoTracking()
                    .Include(o => o.Items)
                    .Where(o => o.TenantId == tenantId && o.CustomerId == customerId)
                    .OrderByDescending(o => o.CreatedAt)
                    .Take(take)
                    .ToListAsync(cancellationToken);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error getting orders for customer {CustomerId} tenant {TenantId}", customerId, tenantId.Value);
                return new List<Order>();
            }
        }

        public async Task<IEnumerable<Order>> GetByDateRangeAsync(
            TenantId tenantId,
            DateTime startDate,
            DateTime endDate,
            CancellationToken cancellationToken = default)
        {
            try
            {
                return await _context.Orders
                    .AsNoTracking()
                    .Include(o => o.Items)
                    .Where(o => o.TenantId == tenantId &&
                               o.CreatedAt.Date >= startDate.Date &&
                               o.CreatedAt.Date < endDate.Date)
                    .OrderByDescending(o => o.CreatedAt)
                    .ToListAsync(cancellationToken);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error getting orders for tenant {TenantId} between {StartDate} and {EndDate}",
                    tenantId.Value, startDate, endDate);
                return new List<Order>();
            }
        }

        public async Task<IEnumerable<Order>> GetByStatusAsync(
            TenantId tenantId,
            string status,
            CancellationToken cancellationToken = default)
        {
            try
            {
                return await _context.Orders
                    .AsNoTracking()
                    .Include(o => o.Items)  // #114 r1.2: Kitchen display needs items to show ProductName x Quantity
                    .Where(o => o.TenantId == tenantId && o.Status == new OrderStatusId(status))
                    .OrderByDescending(o => o.CreatedAt)
                    .ToListAsync(cancellationToken);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error getting orders with status {Status} for tenant {TenantId}", status, tenantId.Value);
                return new List<Order>();
            }
        }

        public async Task<IEnumerable<Order>> GetTodayOrdersAsync(TenantId tenantId, CancellationToken cancellationToken = default)
        {
            try
            {
                DateTime today = DateTime.UtcNow.Date;
                return await _context.Orders
                    .AsNoTracking()
                    .Where(o => o.TenantId == tenantId && o.CreatedAt.Date == today)
                    .OrderByDescending(o => o.CreatedAt)
                    .ToListAsync(cancellationToken);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error getting today's orders for tenant {TenantId}", tenantId.Value);
                return new List<Order>();
            }
        }

        public async Task<Order> AddAsync(Order order, CancellationToken cancellationToken = default)
        {
            try
            {
                _ = await _context.Orders.AddAsync(order, cancellationToken);
                _ = await _context.SaveChangesAsync(cancellationToken);
                _logger.LogInformation("Added order {OrderId} for tenant {TenantId}", order.Id, order.TenantId);
                return order;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error adding order for tenant {TenantId}", order.TenantId);
                throw;
            }
        }

        /// <summary>
        /// RC-1 fix: Adds order to change tracker WITHOUT SaveChangesAsync.
        /// Caller owns the Unit of Work — must call SaveChangesAsync or CommitAsync on transaction.
        /// </summary>
        public async Task<Order> AddAsyncNoSave(Order order, CancellationToken cancellationToken = default)
        {
            _ = await _context.Orders.AddAsync(order, cancellationToken);
            _logger.LogInformation("Staged order {OrderId} for tenant {TenantId} (no save — caller commits)", order.Id, order.TenantId);
            return order;
        }

        public async Task<Order> UpdateAsync(Order order, CancellationToken cancellationToken = default)
        {
            try
            {
                _ = _context.Orders.Update(order);
                _ = await _context.SaveChangesAsync(cancellationToken);
                _logger.LogInformation("Updated order {OrderId} for tenant {TenantId}", order.Id, order.TenantId);
                return order;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error updating order {OrderId} for tenant {TenantId}", order.Id, order.TenantId);
                throw;
            }
        }

        public async Task<int> GetCountByDateRangeAsync(
            TenantId tenantId,
            DateTime startDate,
            DateTime endDate,
            CancellationToken cancellationToken = default)
        {
            try
            {
                return await _context.Orders
                    .CountAsync(o => o.TenantId == tenantId &&
                                   o.CreatedAt.Date >= startDate.Date &&
                                   o.CreatedAt.Date <= endDate.Date, cancellationToken);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error getting order count for tenant {TenantId} between {StartDate} and {EndDate}",
                    tenantId.Value, startDate, endDate);
                return 0;
            }
        }

        public async Task<Order?> GetByIdWithIncludesAsync(Guid orderId, CancellationToken cancellationToken = default)
        {
            try
            {
                // Bug 3 fix: Removed AsNoTracking() — when OrderWorkflowService.TransitionStatusAsync
                // calls UpdateAsync(order) on a detached (AsNoTracking) entity, EF Core attaches the
                // entire graph (Order + Items + Products + Customer) and marks ALL as Modified.
                // This causes UPDATE statements for stub Products and non-existent Customers → exception
                // → transaction rollback → "Không thể chuyển trạng thái" error.
                // With tracking, only the Order's modified properties (Status + audit) are UPDATEd.
                //
                // Issue #3 fix (2026-09-16): Removed Include(o => o.Customer) — no caller accesses
                // order.Customer after this method. The Include triggered EncryptedStringConverter
                // decryption on Customer.PhoneNumber, which throws CryptographicException when the
                // Customer row has corrupt/unencrypted phone data → query returns null → 404/transition
                // failure. Customer can still be loaded separately if needed.
                return await ScopeToCurrentTenant(_context.Orders)
                    .Include(o => o.Items)
                    .ThenInclude(i => i.Product)
                    .FirstOrDefaultAsync(o => o.Id == orderId, cancellationToken);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error getting order {OrderId} with includes", orderId);
                return null;
            }
        }

        /// <summary>
        /// Public tracking: bypasses multi-tenancy query filter.
        /// Safe — PublicOrderTrackingDto strips TenantId/CustomerId/notes before returning to client.
        /// </summary>
        public async Task<Order?> GetByIdWithIncludesIgnoreFiltersAsync(Guid orderId, CancellationToken cancellationToken = default)
        {
            try
            {
                // Issue #3 fix (2026-09-16): Removed Include(o => o.Customer) — PublicOrderTrackingDto
                // does not use Customer data. The Include triggered EncryptedStringConverter decryption
                // on Customer.PhoneNumber, which throws CryptographicException when Customer row has
                // corrupt/unencrypted phone data → query returns null → 404 "Order not found".
                return await _context.Orders
                    .AsNoTracking()
                    .IgnoreQueryFilters()
                    .Include(o => o.Items)
                    .ThenInclude(i => i.Product)
                    .FirstOrDefaultAsync(o => o.Id == orderId, cancellationToken);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error getting order {OrderId} with includes (IgnoreFilters)", orderId);
                return null;
            }
        }

        public async Task SaveChangesAsync(CancellationToken cancellationToken = default)
        {
            _ = await _context.SaveChangesAsync(cancellationToken);
        }

        public async Task<IDbContextTransaction> BeginTransactionAsync(CancellationToken cancellationToken = default)
        {
            return await _context.BeginTransactionAsync(cancellationToken);
        }

        /// <summary>
        /// Gets orders by device ID with null customer (for guest merge)
        /// Sprint 3 incomplete - stub implementation
        /// </summary>
        public async Task<IEnumerable<Order>> GetByDeviceIdAndNullCustomerAsync(string deviceId, CancellationToken cancellationToken = default)
        {
            try
            {
                return await _context.Orders
                    .AsNoTracking()
                    .Where(o => o.CustomerDeviceId == deviceId && o.CustomerId == null)
                    .OrderByDescending(o => o.CreatedAt)
                    .ToListAsync(cancellationToken);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error getting orders by device ID {DeviceId} with null customer", deviceId);
                return new List<Order>();
            }
        }

        /// <summary>
        /// Bulk assigns customer to orders by device ID
        /// Sprint 3 incomplete - stub implementation
        /// NOTE: Order.CustomerId has protected set (immutable domain), requires proper domain method
        /// </summary>
        public async Task<int> BulkAssignCustomerAsync(string deviceId, Guid customerId, CancellationToken cancellationToken = default)
        {
            _logger.LogWarning("BulkAssignCustomerAsync called but not implemented - Sprint 3 incomplete stub");
            return 0;
        }
    }
}
