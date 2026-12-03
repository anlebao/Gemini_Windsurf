using Microsoft.EntityFrameworkCore;
using VanAn.CoreHub.Infrastructure;
using VanAn.Shared.Domain;

namespace VanAn.CoreHub.Repositories;

public class ParkingEdgeAgentRepository : IParkingEdgeAgentRepository
{
    private readonly IVanAnDbContext _db;

    public ParkingEdgeAgentRepository(IVanAnDbContext db) => _db = db;

    public Task<ParkingEdgeAgent?> GetByIdAsync(Guid id, CancellationToken ct = default) =>
        _db.ParkingEdgeAgents
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(e => e.Id == id, ct);

    public Task<ParkingEdgeAgent?> GetByIdAsync(Guid id, Guid tenantId, CancellationToken ct = default) =>
        _db.ParkingEdgeAgents
            .FirstOrDefaultAsync(e => e.Id == id && e.TenantId == new TenantId(tenantId), ct);

    public async Task AddAsync(ParkingEdgeAgent agent, CancellationToken ct = default) =>
        await _db.ParkingEdgeAgents.AddAsync(agent, ct);

    public Task SaveChangesAsync(CancellationToken ct = default) =>
        _db.SaveChangesAsync(ct);
}
