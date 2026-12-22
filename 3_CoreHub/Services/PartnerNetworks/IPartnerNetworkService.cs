using VanAn.Shared.Domain.Aggregates.PartnerNetworkAggregate;

namespace VanAn.CoreHub.Services.PartnerNetworks;

public sealed record CreatePartnerNetworkRequest(
    string Code,
    string DisplayName,
    string RegionCode,
    string RegionName,
    Guid? ManagingHtxTenantId = null);

public sealed record UpdateNetworkTrustPolicyRequest(
    bool TrustPlatformCredentials,
    bool TrustHtxMemberCredentials,
    bool TrustBusinessLicenseCredentials);

public sealed record AddPartnerNetworkTenantResult(
    Guid Id,
    Guid NetworkId,
    Guid TenantId,
    PartnerNetworkTenantRole Role,
    PartnerNetworkTenantStatus Status,
    bool Created,
    bool Reused);

public sealed record PartnerNetworkDto(
    Guid Id,
    string Code,
    string DisplayName,
    string RegionCode,
    string RegionName,
    Guid? ManagingHtxTenantId,
    PartnerNetworkStatus Status,
    Guid CreatedByUserId,
    Guid? ReviewedByUserId,
    DateTime? ActivatedAt,
    string? StatusReason,
    int ActiveTenantCount,
    DateTime CreatedAt);

public sealed record PartnerNetworkTenantDto(
    Guid Id,
    Guid NetworkId,
    Guid TenantIdValue,
    string? TenantName,
    PartnerNetworkTenantRole Role,
    PartnerNetworkTenantStatus Status,
    bool TrustPlatformCredentials,
    bool TrustHtxMemberCredentials,
    bool TrustBusinessLicenseCredentials,
    DateTime JoinedAt,
    Guid? ApprovedByUserId,
    DateTime? ApprovedAt,
    DateTime? RemovedAt,
    string? StatusReason);

public sealed record PartnerNetworkDetailDto(
    Guid Id,
    string Code,
    string DisplayName,
    string RegionCode,
    string RegionName,
    Guid? ManagingHtxTenantId,
    PartnerNetworkStatus Status,
    Guid CreatedByUserId,
    Guid? ReviewedByUserId,
    DateTime? ActivatedAt,
    string? StatusReason,
    DateTime CreatedAt,
    IReadOnlyList<PartnerNetworkTenantDto> Tenants);

public interface IPartnerNetworkService
{
    Task<Guid> CreateNetworkAsync(CreatePartnerNetworkRequest request, Guid actorUserId, CancellationToken ct);
    Task ActivateNetworkAsync(Guid networkId, Guid reviewerUserId, CancellationToken ct);
    Task SuspendNetworkAsync(Guid networkId, Guid actorUserId, string reason, CancellationToken ct);
    Task ArchiveNetworkAsync(Guid networkId, Guid actorUserId, string reason, CancellationToken ct);
    Task AssignManagingHtxAsync(Guid networkId, Guid? htxTenantId, Guid actorUserId, CancellationToken ct);

    Task<AddPartnerNetworkTenantResult> AddTenantAsync(Guid networkId, Guid tenantId, PartnerNetworkTenantRole role, Guid actorUserId, CancellationToken ct);
    Task ApproveTenantAsync(Guid networkId, Guid tenantId, Guid reviewerUserId, CancellationToken ct);
    Task SuspendTenantAsync(Guid networkId, Guid tenantId, Guid actorUserId, string reason, CancellationToken ct);
    Task RemoveTenantAsync(Guid networkId, Guid tenantId, Guid actorUserId, string reason, CancellationToken ct);
    Task UpdateTrustPolicyAsync(Guid networkId, Guid tenantId, UpdateNetworkTrustPolicyRequest request, Guid actorUserId, CancellationToken ct);

    Task<IReadOnlyList<PartnerNetworkDto>> ListNetworksAsync(bool includeArchived, CancellationToken ct);
    Task<PartnerNetworkDetailDto?> GetNetworkAsync(Guid networkId, CancellationToken ct);
}
