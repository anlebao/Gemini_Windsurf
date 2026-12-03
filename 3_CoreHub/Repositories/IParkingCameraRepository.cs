using VanAn.Shared.Domain;

namespace VanAn.CoreHub.Repositories
{
    /// <summary>A4: ParkingCamera repository — tenant-scoped.</summary>
    public interface IParkingCameraRepository
    {
        Task<ParkingCamera?> GetByIdAsync(Guid id, Guid tenantId, CancellationToken ct = default);
        Task<List<ParkingCamera>> ListAsync(Guid tenantId, CancellationToken ct = default);
        Task AddAsync(ParkingCamera camera, CancellationToken ct = default);
        void Remove(ParkingCamera camera);
        Task SaveChangesAsync(CancellationToken ct = default);
    }
}
