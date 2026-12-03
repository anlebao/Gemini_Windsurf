using Microsoft.EntityFrameworkCore;
using VanAn.CoreHub.Infrastructure;
using VanAn.Shared.Domain;

namespace VanAn.CoreHub.Repositories;

public class DeliveryEvidenceRepository : IDeliveryEvidenceRepository
{
    private readonly IVanAnDbContext _db;

    public DeliveryEvidenceRepository(IVanAnDbContext db) => _db = db;

    public Task<DeliveryEvidence?> GetByIdAsync(Guid id, Guid tenantId, CancellationToken ct = default) =>
        _db.DeliveryEvidences.FirstOrDefaultAsync(
            e => e.Id == id && e.TenantId == new TenantId(tenantId), ct);

    public async Task<List<DeliveryEvidence>> ListByOrderAsync(
        Guid orderId, Guid tenantId, DeliveryEvidenceStage? stage = null, CancellationToken ct = default)
    {
        var q = _db.DeliveryEvidences
            .Where(e => e.OrderId == orderId && e.TenantId == new TenantId(tenantId));
        if (stage.HasValue)
            q = q.Where(e => e.Stage == stage.Value);
        return await q.OrderByDescending(e => e.CapturedAt).ToListAsync(ct);
    }

    public Task<bool> ExistsAsync(
        Guid orderId, DeliveryEvidenceStage stage, string mediaKey, Guid tenantId, CancellationToken ct = default) =>
        _db.DeliveryEvidences.AnyAsync(
            e => e.OrderId == orderId && e.Stage == stage && e.MediaKey == mediaKey
                 && e.TenantId == new TenantId(tenantId), ct);

    public async Task AddAsync(DeliveryEvidence evidence, CancellationToken ct = default) =>
        await _db.DeliveryEvidences.AddAsync(evidence, ct);

    public Task SaveChangesAsync(CancellationToken ct = default) =>
        _db.SaveChangesAsync(ct);
}
