using VanAn.Shared.Domain.Aggregates.PriorityConsentAggregate;

namespace VanAn.CoreHub.Services.Priority;

/// <summary>PR1A sharing grant service — operational grant CRUD/lifecycle only; consent policy enforcement stays in IConsentService/PR1B.</summary>
public interface ISharingGrantService
{
    Task<SharingGrantDto> CreateOrReactivateAsync(CreateSharingGrantCommand command, CancellationToken ct);
    Task<IReadOnlyList<SharingGrantDto>> ListForCustomerAsync(Guid customerId, CancellationToken ct);
    Task<SharingGrantDto> RevokeAsync(Guid grantId, Guid customerId, CancellationToken ct);
    Task<bool> HasValidGrantAsync(Guid customerId, Guid tenantId, SharingDataCategory category, CancellationToken ct);
}

public sealed record CreateSharingGrantCommand(
    Guid CustomerId,
    Guid TenantId,
    SharingDataCategory DataCategory,
    DateTime? ExpiresAt = null,
    ConsentSource Source = ConsentSource.KhachLinkProfile,
    string? IdempotencyKey = null);

public sealed record SharingGrantDto(
    Guid GrantId,
    Guid CustomerId,
    Guid TenantId,
    SharingDataCategory DataCategory,
    SharingGrantStatus Status,
    DateTime GrantedAt,
    DateTime? ExpiresAt,
    DateTime? RevokedAt,
    // PV1: server-resolved shop display name (null = tenant not found / caller not customer-facing).
    string? TenantName = null);
