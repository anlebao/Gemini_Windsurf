using Microsoft.EntityFrameworkCore;
using VanAn.CoreHub.Infrastructure;
using VanAn.Shared.Domain.Aggregates.PriorityConsentAggregate;

namespace VanAn.CoreHub.Services.Privacy;

/// <summary>
/// PR1C §5.4: evaluates CustomerPrivacySetting hide flags as an ADDITIONAL restriction on
/// cross-tenant access. A true flag denies the corresponding data category to every
/// accessor tenant even when consent + sharing grant would otherwise allow it.
/// Consumed by PR1B enforcement at the Gateway edge.
/// </summary>
public interface ICustomerPrivacyRestrictionService
{
    Task<bool> IsHiddenForTenantAccessAsync(Guid customerId, SharingDataCategory category, CancellationToken ct);
}

public class CustomerPrivacyRestrictionService(IVanAnDbContext context) : ICustomerPrivacyRestrictionService
{
    public async Task<bool> IsHiddenForTenantAccessAsync(Guid customerId, SharingDataCategory category, CancellationToken ct)
    {
        if (customerId == Guid.Empty || !Enum.IsDefined(category))
            return false;

        // PLATFORM-LEVEL: settings rows live under PlatformTenant; filtered by explicit CustomerId.
        var setting = await context.CustomerPrivacySettings
            .IgnoreQueryFilters()
            .AsNoTracking()
            .FirstOrDefaultAsync(s => s.CustomerId == customerId, ct);

        return setting?.IsHiddenForCategory(category) ?? false;
    }
}
