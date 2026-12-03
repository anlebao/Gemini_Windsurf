using VanAn.Shared.Domain;

namespace VanAn.CoreHub.Repositories;

/// <summary>D1: repo cho DeliveryEvidence — tenant-scoped, list theo order/stage.</summary>
public interface IDeliveryEvidenceRepository
{
    Task<DeliveryEvidence?> GetByIdAsync(Guid id, Guid tenantId, CancellationToken ct = default);

    /// <summary>List evidence của order, mới nhất trước; lọc stage nếu truyền.</summary>
    Task<List<DeliveryEvidence>> ListByOrderAsync(
        Guid orderId, Guid tenantId, DeliveryEvidenceStage? stage = null, CancellationToken ct = default);

    /// <summary>Dedupe check: đã có evidence (orderId, stage, mediaKey)?</summary>
    Task<bool> ExistsAsync(Guid orderId, DeliveryEvidenceStage stage, string mediaKey, Guid tenantId, CancellationToken ct = default);

    Task AddAsync(DeliveryEvidence evidence, CancellationToken ct = default);

    Task SaveChangesAsync(CancellationToken ct = default);
}
