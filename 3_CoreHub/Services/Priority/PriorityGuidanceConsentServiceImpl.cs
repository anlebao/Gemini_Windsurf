using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using VanAn.CoreHub.Infrastructure;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Aggregates.PriorityConsentAggregate;

namespace VanAn.CoreHub.Services.Priority;

/// <summary>
/// PR4B §4.2 — Gateway-authoritative consent gate. Hai purposes (G-3) check độc lập
/// qua IConsentService.CheckAsync; reason map deterministic; exception → fail-closed.
/// EnableAiGuidance đọc từ TenantPriorityConfig version hiệu lực (resolve giống fee gate).
/// </summary>
public sealed class PriorityGuidanceConsentService(
    IVanAnDbContext db,
    IConsentService consentService,
    ILogger<PriorityGuidanceConsentService>? logger = null) : IPriorityGuidanceConsentService
{
    public async Task<PriorityConsentDecision> CheckAsync(
        Guid tenantId, Guid customerId, CancellationToken ct = default)
    {
        if (tenantId == Guid.Empty || customerId == Guid.Empty)
            return new PriorityConsentDecision(false, "tenant_mismatch");

        try
        {
            var sharing = await consentService.CheckAsync(
                customerId, ConsentPurposeKind.PreferenceSharing, tenantId, ct);
            if (!sharing.Allowed)
                return new PriorityConsentDecision(false, "missing_preference_sharing");

            var personalization = await consentService.CheckAsync(
                customerId, ConsentPurposeKind.Personalization, tenantId, ct);
            if (!personalization.Allowed)
                return new PriorityConsentDecision(false, "missing_personalization");

            return new PriorityConsentDecision(true, null);
        }
        catch (Exception ex)
        {
            logger?.LogWarning(ex, "Guidance consent check failed — fail-closed (tenant {TenantId})", tenantId);
            return new PriorityConsentDecision(false, "unavailable");
        }
    }

    public async Task<bool> IsAiGuidanceEnabledAsync(Guid tenantId, CancellationToken ct = default)
    {
        if (tenantId == Guid.Empty) return false;
        var at = DateTime.UtcNow;
        // PLATFORM-LEVEL: replica rows dùng cho internal checks — ambient tenant rỗng
        // trên Gateway (InternalApiKey, không JWT claim) nên phải IgnoreQueryFilters
        // + lọc tường minh bằng tenantId (cùng pattern ConsentService.CheckAsync).
        var current = await db.TenantPriorityConfigs
            .IgnoreQueryFilters()
            .Where(c => c.TenantId == new TenantId(tenantId)
                        && c.EffectiveFrom <= at
                        && (c.EffectiveTo == null || c.EffectiveTo > at))
            .OrderByDescending(c => c.EffectiveFrom)
            .ThenByDescending(c => c.Version)
            .FirstOrDefaultAsync(ct);
        return current?.EnableAiGuidance == true;
    }
}
