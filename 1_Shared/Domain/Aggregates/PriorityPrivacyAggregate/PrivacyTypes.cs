namespace VanAn.Shared.Domain.Aggregates.PriorityPrivacyAggregate;

/// <summary>PR1C: business keys are single-identity companions to BaseEntity.Id and are Ignored by EF.</summary>
public record PrivacyRequestId(Guid Value);
public record DataAccessAuditId(Guid Value);
public record CustomerPrivacySettingId(Guid Value);

/// <summary>PR1C: PDPD rights request kinds. Numeric values are contractual.</summary>
public enum PrivacyRequestType
{
    Access = 1,
    Export = 2,
    Erasure = 3,
    Restriction = 4
}

/// <summary>PR1C: 72h-SLA workflow status for privacy rights requests.</summary>
public enum PrivacyRequestStatus
{
    Submitted = 1,
    UnderReview = 2,
    Completed = 3,
    Rejected = 4,
    Cancelled = 5
}

/// <summary>PR1C: outcome recorded when a request reaches a final state.</summary>
public enum PrivacyRequestOutcome
{
    None = 0,
    Fulfilled = 1,
    PartiallyRestricted = 2,
    RejectedLegalBasis = 3,
    CancelledByCustomer = 4
}

/// <summary>PR1C: SLA badge state — OnTrack (&gt;12h left), DueSoon (≤12h), Overdue, Closed.</summary>
public enum PrivacySlaState
{
    OnTrack = 1,
    DueSoon = 2,
    Overdue = 3,
    Closed = 4
}

/// <summary>PR1C: who accessed customer personal data (audit actor taxonomy).</summary>
public enum DataAccessActorType
{
    Customer = 1,
    Staff = 2,
    SystemAdmin = 3,
    System = 4
}

/// <summary>PR1C: audited action kinds for personal-data access.</summary>
public enum DataAccessAction
{
    ViewProfile = 1,
    ExportData = 2,
    SubmitPrivacyRequest = 3,
    UpdatePrivacySettings = 4,
    RevokeConsent = 5,
    RevokeSharingGrant = 6,
    ErasureExecuted = 7,
    RestrictionExecuted = 8
}

/// <summary>PR1C: outcome of an audited access.</summary>
public enum DataAccessOutcome
{
    Allowed = 1,
    Denied = 2,
    Partial = 3,
    Error = 4
}
