using Microsoft.EntityFrameworkCore;
using VanAn.CoreHub.Infrastructure;
using VanAn.Shared.Domain;
using VanAn.Shared.Services;

namespace VanAn.CoreHub.Services.Priority;

/// <summary>
/// PR7A (SRS v2.3 §4.3): resolve chế độ bán VIP của tenant từ TenantPriorityConfigs PG replica
/// (ShopERP SQLite là canonical — sync qua NatsSyncWorker, cùng nguồn burn service đọc fee).
/// Version đang hiệu lực = EffectiveTo null (precedent PriorityCheckinBurnService).
/// Cross-tenant lookup by design → IgnoreQueryFilters (precedent LoyaltyModeResolver).
/// </summary>
public class PrioritySalesModeResolver(IVanAnDbContext dbContext) : IPrioritySalesModeResolver
{
    /// <inheritdoc/>
    public async Task<PrioritySalesMode> GetEffectiveModeAsync(Guid tenantId, CancellationToken ct = default)
    {
        var enabled = await dbContext.TenantPriorityConfigs
            .IgnoreQueryFilters()
            .Where(c => c.TenantId == new TenantId(tenantId) && c.EffectiveTo == null)
            .OrderByDescending(c => c.Version)
            .Select(c => c.VipSiloEnabled)
            .FirstOrDefaultAsync(ct);

        return enabled ? PrioritySalesMode.Silo : PrioritySalesMode.Platform;
    }
}
