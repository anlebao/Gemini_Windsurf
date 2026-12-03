using VanAn.Shared.Domain;

namespace VanAn.CoreHub.Repositories;

/// <summary>B1: repo cho ParkingEdgeAgent — hub auth + heartbeat.</summary>
public interface IParkingEdgeAgentRepository
{
    /// <summary>
    /// Tra theo Id, BYPASS tenant filter — connection key của agent chính là
    /// credential (giống pattern GuardDevice pairing). Trả null nếu không có.
    /// </summary>
    Task<ParkingEdgeAgent?> GetByIdAsync(Guid id, CancellationToken ct = default);

    Task<ParkingEdgeAgent?> GetByIdAsync(Guid id, Guid tenantId, CancellationToken ct = default);

    Task AddAsync(ParkingEdgeAgent agent, CancellationToken ct = default);

    Task SaveChangesAsync(CancellationToken ct = default);
}
