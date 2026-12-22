namespace VanAn.Shared.Domain.Aggregates.PriorityConsentAggregate;

/// <summary>PR1A: business keys are single-identity companions to BaseEntity.Id and are Ignored by EF.</summary>
public record ConsentPurposeId(Guid Value);
public record CustomerConsentId(Guid Value);
public record SharingGrantId(Guid Value);

/// <summary>PR1A: stable API/domain purpose catalog kinds. Numeric values are contractual.</summary>
public enum ConsentPurposeKind
{
    IdentityProcessing = 1,
    Presence = 2,
    ProfileSharing = 3,
    PreferenceSharing = 4,
    CredentialSharing = 5,
    Personalization = 6,
    ProactiveCommunications = 7,
    Marketing = 8,
    Recording = 9
}

public enum ConsentLedgerEventType
{
    Granted = 1,
    Revoked = 2
}

public enum ConsentSource
{
    KhachLinkProfile = 1,
    PriorityOptIn = 2,
    StaffAssisted = 3,
    SystemMigration = 4,
    Api = 5
}

public enum SharingDataCategory
{
    BasicProfile = 1,
    ContactInfo = 2,
    Preferences = 3,
    VisitHistory = 4,
    Credentials = 5,
    LoyaltySummary = 6,
    CredentialIdentity = 7,
    CredentialBusiness = 8,
    CredentialMembership = 9
}

public enum SharingGrantStatus
{
    Active = 1,
    Revoked = 2
}
