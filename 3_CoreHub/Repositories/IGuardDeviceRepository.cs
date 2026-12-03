using VanAn.Shared.Domain;

namespace VanAn.CoreHub.Repositories
{
    /// <summary>F2 (SRS §5.1): GuardDevice repository — tenant-scoped.</summary>
    public interface IGuardDeviceRepository
    {
        Task<GuardDevice?> GetByIdAsync(Guid id, Guid tenantId, CancellationToken ct = default);

        /// <summary>Pairing: chưa có JWT nên tra theo id; key hash xác thực sau.</summary>
        Task<GuardDevice?> GetByIdAsync(Guid id, CancellationToken ct = default);

        Task<GuardDevice?> GetByNameAsync(string name, Guid tenantId, CancellationToken ct = default);
        Task<List<GuardDevice>> ListAsync(Guid tenantId, CancellationToken ct = default);
        Task AddAsync(GuardDevice device, CancellationToken ct = default);
        Task SaveChangesAsync(CancellationToken ct = default);
    }
}
