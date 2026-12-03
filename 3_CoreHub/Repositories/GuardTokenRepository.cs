using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using VanAn.CoreHub.Infrastructure;
using VanAn.Shared.Domain;

namespace VanAn.CoreHub.Repositories
{
    public class GuardTokenRepository(IVanAnDbContext context, ILogger<GuardTokenRepository> logger)
        : IGuardTokenRepository
    {
        private readonly IVanAnDbContext _context = context;
        private readonly ILogger<GuardTokenRepository> _logger = logger;

        public async Task<GuardToken?> GetByIdAsync(Guid id, Guid tenantId, CancellationToken ct = default)
        {
            try
            {
                return await _context.GuardTokens
                    .FirstOrDefaultAsync(t => t.Id == id && t.TenantId == new TenantId(tenantId), ct);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error getting GuardToken {TokenId} for tenant {TenantId}", id, tenantId);
                return null;
            }
        }

        public Task<int> CountReservedAsync(Guid tenantId, Guid deviceId, DateTime forDate, CancellationToken ct = default)
        {
            return _context.GuardTokens.CountAsync(
                t => t.TenantId == new TenantId(tenantId)
                     && t.DeviceId == deviceId
                     && t.ForDate == forDate.Date
                     && t.Status == GuardTokenStatus.Reserved,
                ct);
        }

        public async Task<List<string>> GetShortCodesAsync(Guid tenantId, DateTime forDate, CancellationToken ct = default)
        {
            return await _context.GuardTokens
                .Where(t => t.TenantId == new TenantId(tenantId) && t.ForDate == forDate.Date)
                .Select(t => t.ShortCode)
                .ToListAsync(ct);
        }

        public Task AddRangeAsync(IReadOnlyList<GuardToken> tokens, CancellationToken ct = default)
        {
            _context.GuardTokens.AddRange(tokens);
            return Task.CompletedTask;
        }

        public Task SaveChangesAsync(CancellationToken ct = default) => _context.SaveChangesAsync(ct);
    }
}
