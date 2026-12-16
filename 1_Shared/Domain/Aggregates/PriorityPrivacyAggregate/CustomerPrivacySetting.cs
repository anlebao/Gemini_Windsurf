using VanAn.Shared.Domain.Aggregates.PriorityConsentAggregate;
using VanAn.Shared.Domain.Common;

namespace VanAn.Shared.Domain.Aggregates.PriorityPrivacyAggregate;

/// <summary>
/// PR1C: one-row-per-customer granular privacy settings. Each Hide*FromTenants flag is an
/// ADDITIONAL restriction on cross-tenant sharing — independent of consent/grants: when a
/// flag is true the corresponding data category is denied to every accessor tenant even if
/// a valid consent + sharing grant exist.
///
/// Minor-restricted customers are forced to maximum protection by the service layer (it
/// calls <see cref="ApplyMinorProtection"/>); the domain entity never queries Customer.
/// </summary>
public class CustomerPrivacySetting : BaseEntity
{
    public CustomerPrivacySettingId CustomerPrivacySettingId { get; private set; } = null!;
    public Guid CustomerId { get; private set; }
    public bool HideBasicProfileFromTenants { get; private set; }
    public bool HideContactInfoFromTenants { get; private set; }
    public bool HidePreferencesFromTenants { get; private set; }
    public bool HideCredentialsFromTenants { get; private set; }
    public bool HideLoyaltySummaryFromTenants { get; private set; }
    public bool HidePresenceHistoryFromTenants { get; private set; }
    /// <summary>Domain-stamped update instant (UTC). Mirrors BaseEntity.UpdatedAt semantics.</summary>
    public DateTime UpdatedAtUtc { get; private set; }
    public Guid? CorrelationId { get; private set; }

    private CustomerPrivacySetting() : base(new TenantId(PlatformIds.PlatformTenant)) { }

    /// <summary>Defaults to all flags OFF. The service layer applies minor protection when needed.</summary>
    public static CustomerPrivacySetting CreateDefault(Guid customerId, DateTime utcNow)
    {
        if (customerId == Guid.Empty)
            throw new ArgumentException("CustomerId cannot be empty.", nameof(customerId));

        var key = new CustomerPrivacySettingId(Guid.NewGuid());
        var entity = new CustomerPrivacySetting
        {
            Id = key.Value,
            CustomerPrivacySettingId = key,
            CustomerId = customerId,
            UpdatedAtUtc = AsUtc(utcNow)
        };
        entity.SetTenantId(new TenantId(PlatformIds.PlatformTenant));
        return entity;
    }

    /// <summary>Full replace of all hide flags (sparse updates are not supported by contract).</summary>
    public void Update(
        bool hideBasicProfileFromTenants,
        bool hideContactInfoFromTenants,
        bool hidePreferencesFromTenants,
        bool hideCredentialsFromTenants,
        bool hideLoyaltySummaryFromTenants,
        bool hidePresenceHistoryFromTenants,
        DateTime utcNow)
    {
        HideBasicProfileFromTenants = hideBasicProfileFromTenants;
        HideContactInfoFromTenants = hideContactInfoFromTenants;
        HidePreferencesFromTenants = hidePreferencesFromTenants;
        HideCredentialsFromTenants = hideCredentialsFromTenants;
        HideLoyaltySummaryFromTenants = hideLoyaltySummaryFromTenants;
        HidePresenceHistoryFromTenants = hidePresenceHistoryFromTenants;
        UpdatedAtUtc = AsUtc(utcNow);
        UpdateAudit();
    }

    /// <summary>Maximum protection: every hide flag ON. Pure domain method — the service decides when to call it.</summary>
    public void ApplyMinorProtection(DateTime utcNow)
        => Update(true, true, true, true, true, true, utcNow);

    /// <summary>Maps a sharing data category to the hide flag that additionally restricts it.</summary>
    public bool IsHiddenForCategory(SharingDataCategory category)
        => category switch
        {
            SharingDataCategory.BasicProfile => HideBasicProfileFromTenants,
            SharingDataCategory.ContactInfo => HideContactInfoFromTenants,
            SharingDataCategory.Preferences => HidePreferencesFromTenants,
            SharingDataCategory.Credentials => HideCredentialsFromTenants,
            SharingDataCategory.LoyaltySummary => HideLoyaltySummaryFromTenants,
            SharingDataCategory.VisitHistory => HidePresenceHistoryFromTenants,
            _ => false
        };

    private static DateTime AsUtc(DateTime value)
        => value.Kind switch
        {
            DateTimeKind.Utc => value,
            DateTimeKind.Local => value.ToUniversalTime(),
            _ => DateTime.SpecifyKind(value, DateTimeKind.Utc)
        };
}
