using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using VanAn.CoreHub.Infrastructure;
using VanAn.Shared.Domain;

namespace VanAn.CoreHub.Repositories
{
    public class GuardDeviceRepository(IVanAnDbContext context, ILogger<GuardDeviceRepository> logger)
        : IGuardDeviceRepository
    {
        private readonly IVanAnDbContext _context = context;
        private readonly ILogger<GuardDeviceRepository> _logger = logger;

        public async Task<GuardDevice?> GetByIdAsync(Guid id, Guid tenantId, CancellationToken ct = default)
        {
            try
            {
                return await _context.GuardDevices
                    .FirstOrDefaultAsync(d => d.Id == id && d.TenantId == new TenantId(tenantId), ct);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error getting GuardDevice {DeviceId} for tenant {TenantId}", id, tenantId);
                return null;
            }
        }

        public async Task<GuardDevice?> GetByIdAsync(Guid id, CancellationToken ct = default)
        {
            try
            {
                // Pairing path is AllowAnonymous — pairing key is the credential.
                // Global tenant filter would hide the device (ambient TenantId = Empty).
                return await _context.GuardDevices
                    .IgnoreQueryFilters()
                    .FirstOrDefaultAsync(d => d.Id == id, ct);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error getting GuardDevice {DeviceId} (pairing)", id);
                return null;
            }
        }

        public async Task<GuardDevice?> GetByNameAsync(string name, Guid tenantId, CancellationToken ct = default)
        {
            return await _context.GuardDevices
                .FirstOrDefaultAsync(d => d.Name == name && d.TenantId == new TenantId(tenantId), ct);
        }

        public async Task<List<GuardDevice>> ListAsync(Guid tenantId, CancellationToken ct = default)
        {
            return await _context.GuardDevices
                .Where(d => d.TenantId == new TenantId(tenantId))
                .OrderBy(d => d.Name)
                .ToListAsync(ct);
        }

        public Task AddAsync(GuardDevice device, CancellationToken ct = default)
        {
            _context.GuardDevices.Add(device);
            return Task.CompletedTask;
        }

        public Task SaveChangesAsync(CancellationToken ct = default) => _context.SaveChangesAsync(ct);
    }
}
