using VanAn.Shared.Domain;

namespace VanAn.Shared.Services;

/// <summary>
/// PR7A (SRS v2.3 §4.3): resolve chế độ bán gói VIP hiệu lực của tenant.
/// Đơn giản hơn ILoyaltyModeResolver — không có global config row:
/// tenant TenantPriorityConfig.VipSiloEnabled=true (version đang hiệu lực) → Silo,
/// mọi trường hợp khác → Platform (default an toàn, zero behavior change).
/// </summary>
public interface IPrioritySalesModeResolver
{
    /// <summary>
    /// Returns the effective sales mode for the tenant.
    /// Tenant với config version hiệu lực có VipSiloEnabled=true → Silo;
    /// không có config / flag off → Platform.
    /// </summary>
    Task<PrioritySalesMode> GetEffectiveModeAsync(Guid tenantId, CancellationToken ct = default);
}
