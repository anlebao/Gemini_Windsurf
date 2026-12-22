using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Aggregates.PriorityConsentAggregate;

namespace VanAn.CoreHub.Services.Credentials;

public sealed record CreateCredentialIssuerRequest(
    CredentialIssuerType IssuerType,
    Guid? TenantIdValue,
    string DisplayName,
    string? LegalName);

public sealed record CredentialIssuerDto(
    Guid Id,
    CredentialIssuerType IssuerType,
    CredentialIssuerTrustLevel TrustLevel,
    Guid? TenantIdValue,
    string DisplayName,
    string? LegalName,
    CredentialIssuerStatus Status,
    Guid CreatedByUserId,
    Guid? ReviewedByUserId,
    DateTime? ReviewedAt,
    string? ReviewNote,
    DateTime CreatedAt);

public sealed record CustomerCredentialDto(
    Guid Id,
    Guid IssuerId,
    string IssuerDisplayName,
    CredentialIssuerTrustLevel IssuerTrustLevel,
    CustomerCredentialType CredentialType,
    CustomerCredentialStatus Status,
    DateTime IssuedAt,
    DateTime? ExpiresAt);

/// <summary>
/// Cross-tenant minimum disclosure summary (C-9, T31).
/// Intentionally excludes CustomerId, R2Key, Sha256, Phone, Email, FullName, MemberNumber, VaultDocumentId.
/// </summary>
public sealed record CustomerCredentialSummaryDto(
    CustomerCredentialType CredentialType,
    string IssuerDisplayName,
    CredentialIssuerTrustLevel IssuerTrustLevel,
    CustomerCredentialStatus Status,
    DateTime IssuedAt,
    DateTime? ExpiresAt,
    bool AcceptedByTenantPolicy = true,
    string AcceptanceReason = "platform_baseline");

public sealed record CredentialValidationResult(
    bool IsValid,
    string? InternalReason,
    CustomerCredentialSummaryDto? Summary,
    Guid? IssuerTenantIdValue = null);

public sealed record CreateCredentialPresentationRequest(
    Guid TargetTenantId,
    IReadOnlyList<Guid> CredentialIds,
    string? ConsentVersion = null);

public sealed record CreateCredentialPresentationResult(
    Guid PresentationId,
    string RawCode,
    DateTime ExpiresAt);

public sealed record VerifyCredentialPresentationResult(
    bool Valid,
    bool AllValid,
    int RequestedCredentialCount,
    int ValidCredentialCount,
    IReadOnlyList<CustomerCredentialSummaryDto> Credentials,
    string? ErrorCode = null);

public sealed record CreateCredentialSharingRequest(
    Guid TenantId,
    DateTime? ExpiresAt = null,
    string? ConsentVersion = null);

public sealed record CreateCredentialSharingResult(
    Guid GrantId,
    Guid TenantId,
    SharingDataCategory DataCategory,
    DateTime? ExpiresAt);

public interface ICredentialIssuerService
{
    Task<Guid> CreateAsync(CreateCredentialIssuerRequest request, Guid actorUserId, CancellationToken ct);
    Task ActivateAsync(Guid issuerId, Guid reviewerUserId, string? note, CancellationToken ct);
    Task SuspendAsync(Guid issuerId, Guid actorUserId, string reason, CancellationToken ct);
    Task RevokeAsync(Guid issuerId, Guid actorUserId, string reason, CancellationToken ct);
    Task<CredentialIssuerDto?> GetAsync(Guid issuerId, CancellationToken ct);
    Task<IReadOnlyList<CredentialIssuerDto>> ListAsync(string? status, CancellationToken ct);
}

public interface ICustomerCredentialService
{
    Task<Guid> IssuePlatformCredentialAsync(Guid customerId, CustomerCredentialType type, Guid actorUserId, string? idempotencyKey, CancellationToken ct);
    Task RevokeCredentialAsync(Guid credentialId, Guid actorUserId, string reason, CancellationToken ct);
    Task<IReadOnlyList<CustomerCredentialDto>> ListForCustomerAsync(Guid customerId, CancellationToken ct);
    Task<CredentialValidationResult> ValidateForPresentationAsync(Guid credentialId, CancellationToken ct);
    Task<int> ReconcileHtxMemberCredentialsAsync(int batchSize, CancellationToken ct);
    Task<int> ReconcileEvidenceCredentialsAsync(int batchSize, CancellationToken ct);
}

public interface ICredentialPresentationService
{
    Task<CreateCredentialPresentationResult> CreateAsync(Guid customerId, CreateCredentialPresentationRequest request, CancellationToken ct);
    Task<VerifyCredentialPresentationResult> VerifyAsync(Guid staffUserId, Guid tenantId, string rawCode, string? idempotencyKey, CancellationToken ct);
    Task RevokeAsync(Guid presentationId, Guid customerId, CancellationToken ct);
    Task<CreateCredentialSharingResult> CreatePersistentSharingGrantAsync(Guid customerId, Guid credentialId, CreateCredentialSharingRequest request, CancellationToken ct);
    Task<IReadOnlyList<CustomerCredentialSummaryDto>> ListSharedForSessionAsync(Guid staffUserId, Guid tenantId, Guid prioritySessionId, CancellationToken ct);
}
