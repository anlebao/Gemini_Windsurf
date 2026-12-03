using VanAn.Shared.Domain;

namespace VanAn.CoreHub.Repositories
{
    /// <summary>F2 (SRS §5.1): GuardToken repository — tenant-scoped.</summary>
    public interface IGuardTokenRepository
    {
        Task<GuardToken?> GetByIdAsync(Guid id, Guid tenantId, CancellationToken ct = default);
        Task<int> CountReservedAsync(Guid tenantId, Guid deviceId, DateTime forDate, CancellationToken ct = default);
        Task<List<string>> GetShortCodesAsync(Guid tenantId, DateTime forDate, CancellationToken ct = default);
        Task AddRangeAsync(IReadOnlyList<GuardToken> tokens, CancellationToken ct = default);
        Task SaveChangesAsync(CancellationToken ct = default);
    }
}
