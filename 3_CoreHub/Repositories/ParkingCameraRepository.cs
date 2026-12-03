using Microsoft.EntityFrameworkCore;
using VanAn.CoreHub.Infrastructure;
using VanAn.Shared.Domain;

namespace VanAn.CoreHub.Repositories
{
    public class ParkingCameraRepository : IParkingCameraRepository
    {
        private readonly IVanAnDbContext _context;

        public ParkingCameraRepository(IVanAnDbContext context)
        {
            _context = context;
        }

        public async Task<ParkingCamera?> GetByIdAsync(Guid id, Guid tenantId, CancellationToken ct = default)
        {
            // Cross-tenant → null (INV-CAM-02: caller map 404, không lộ tồn tại)
            return await _context.ParkingCameras
                .FirstOrDefaultAsync(c => c.Id == id && c.TenantId == new TenantId(tenantId), ct);
        }

        public async Task<List<ParkingCamera>> ListAsync(Guid tenantId, CancellationToken ct = default)
        {
            return await _context.ParkingCameras
                .Where(c => c.TenantId == new TenantId(tenantId))
                .OrderBy(c => c.GateCode)
                .ToListAsync(ct);
        }

        public Task AddAsync(ParkingCamera camera, CancellationToken ct = default)
        {
            _context.ParkingCameras.Add(camera);
            return Task.CompletedTask;
        }

        public void Remove(ParkingCamera camera)
        {
            _context.ParkingCameras.Remove(camera);
        }

        public Task SaveChangesAsync(CancellationToken ct = default) => _context.SaveChangesAsync(ct);
    }
}
