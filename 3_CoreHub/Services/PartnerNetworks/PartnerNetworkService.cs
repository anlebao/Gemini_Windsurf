using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using VanAn.CoreHub.Infrastructure;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Aggregates.PartnerNetworkAggregate;
using VanAn.Shared.Domain.Aggregates.TenantAggregate;
using VanAn.Shared.Domain.Common;

namespace VanAn.CoreHub.Services.PartnerNetworks;

public class PartnerNetworkService(
    VanAnDbContext context,
    ILogger<PartnerNetworkService>? logger = null) : IPartnerNetworkService
{
    public async Task<Guid> CreateNetworkAsync(CreatePartnerNetworkRequest request, Guid actorUserId, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);

        var normalizedCode = PartnerNetworkSlug.NormalizeAndValidate(request.Code, nameof(request.Code));

        var exists = await context.PartnerNetworks
            .IgnoreQueryFilters()
            .AsNoTracking()
            .AnyAsync(n => !n.IsDeleted && n.Code == normalizedCode, ct);
        if (exists)
            throw new InvalidOperationException($"Partner network code '{normalizedCode}' already exists.");

        if (request.ManagingHtxTenantId.HasValue)
            await ValidateManagingHtxTenantAsync(request.ManagingHtxTenantId.Value, ct);

        var network = PartnerNetwork.Create(
            normalizedCode,
            request.DisplayName,
            request.RegionCode,
            request.RegionName,
            actorUserId,
            request.ManagingHtxTenantId);

        context.PartnerNetworks.Add(network);
        try
        {
            await context.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex)
        {
            logger?.LogWarning(ex, "Unique code conflict creating partner network '{Code}'", normalizedCode);
            throw new InvalidOperationException($"Partner network code '{normalizedCode}' already exists.", ex);
        }

        logger?.LogInformation("Created PartnerNetwork {NetworkId} code={Code} status=Draft", network.Id, network.Code);
        return network.Id;
    }

    public async Task ActivateNetworkAsync(Guid networkId, Guid reviewerUserId, CancellationToken ct)
    {
        var network = await LoadNetworkAsync(networkId, ct);
        network.Activate(reviewerUserId);
        await SaveWithConcurrencyCheckAsync($"PartnerNetwork {networkId}", ct);
        logger?.LogInformation("Activated PartnerNetwork {NetworkId} by {ReviewerUserId}", networkId, reviewerUserId);
    }

    public async Task SuspendNetworkAsync(Guid networkId, Guid actorUserId, string reason, CancellationToken ct)
    {
        var network = await LoadNetworkAsync(networkId, ct);
        network.Suspend(actorUserId, reason);
        await SaveWithConcurrencyCheckAsync($"PartnerNetwork {networkId}", ct);
        logger?.LogInformation("Suspended PartnerNetwork {NetworkId} by {ActorUserId}", networkId, actorUserId);
    }

    public async Task ArchiveNetworkAsync(Guid networkId, Guid actorUserId, string reason, CancellationToken ct)
    {
        var network = await LoadNetworkAsync(networkId, ct);
        network.Archive(actorUserId, reason);
        await SaveWithConcurrencyCheckAsync($"PartnerNetwork {networkId}", ct);
        logger?.LogInformation("Archived PartnerNetwork {NetworkId} by {ActorUserId}", networkId, actorUserId);
    }

    public async Task AssignManagingHtxAsync(Guid networkId, Guid? htxTenantId, Guid actorUserId, CancellationToken ct)
    {
        var network = await LoadNetworkAsync(networkId, ct);
        if (htxTenantId.HasValue)
            await ValidateManagingHtxTenantAsync(htxTenantId.Value, ct);

        network.AssignManagingHtx(htxTenantId, actorUserId);
        await SaveWithConcurrencyCheckAsync($"PartnerNetwork {networkId}", ct);
        logger?.LogInformation("Assigned ManagingHtx {HtxTenantId} to PartnerNetwork {NetworkId}", htxTenantId, networkId);
    }

    public async Task<AddPartnerNetworkTenantResult> AddTenantAsync(Guid networkId, Guid tenantId, PartnerNetworkTenantRole role, Guid actorUserId, CancellationToken ct)
    {
        if (tenantId == Guid.Empty)
            throw new ArgumentException("TenantId cannot be empty.", nameof(tenantId));
        if (!Enum.IsDefined(role))
            throw new ArgumentException($"Invalid role: {role}.", nameof(role));

        var network = await LoadNetworkAsync(networkId, ct);
        if (network.Status == PartnerNetworkStatus.Archived)
            throw new InvalidOperationException("Cannot add tenants to an Archived partner network.");

        var tenant = await context.Tenants
            .IgnoreQueryFilters()
            .AsNoTracking()
            .FirstOrDefaultAsync(t => t.Id == new TenantId(tenantId) && !t.IsDeleted, ct)
            ?? throw new KeyNotFoundException($"Tenant {tenantId} not found.");

        if (!tenant.IsActive() && tenant.Status != TenantStatus.Pending)
            throw new InvalidOperationException($"Tenant {tenantId} is suspended or inactive and cannot join a partner network.");

        if (role == PartnerNetworkTenantRole.Hub && tenant.Type != TenantType.HTX)
            throw new InvalidOperationException($"Tenant {tenantId} is not an HTX tenant and cannot have role Hub.");

        // Idempotent for same role; explicit conflict if existing active/pending/suspended membership has a different role.
        var existing = await context.PartnerNetworkTenants
            .IgnoreQueryFilters()
            .AsNoTracking()
            .FirstOrDefaultAsync(m => !m.IsDeleted
                && m.NetworkId == networkId
                && m.TenantIdValue == tenantId
                && m.Status != PartnerNetworkTenantStatus.Removed, ct);
        if (existing is not null)
        {
            if (existing.Role != role)
                throw new InvalidOperationException(
                    $"Tenant {tenantId} already belongs to network {networkId} with role {existing.Role} (status {existing.Status}); cannot re-add with conflicting role {role}.");

            return new AddPartnerNetworkTenantResult(
                existing.Id,
                networkId,
                tenantId,
                existing.Role,
                existing.Status,
                Created: false,
                Reused: true);
        }

        var membership = PartnerNetworkTenant.Join(networkId, tenantId, role, actorUserId);
        context.PartnerNetworkTenants.Add(membership);
        await context.SaveChangesAsync(ct);

        logger?.LogInformation("Added tenant {TenantId} to PartnerNetwork {NetworkId} as {Role} (PendingApproval)", tenantId, networkId, role);
        return new AddPartnerNetworkTenantResult(
            membership.Id,
            networkId,
            tenantId,
            membership.Role,
            membership.Status,
            Created: true,
            Reused: false);
    }

    public async Task ApproveTenantAsync(Guid networkId, Guid tenantId, Guid reviewerUserId, CancellationToken ct)
    {
        var network = await LoadNetworkAsync(networkId, ct);
        if (network.Status != PartnerNetworkStatus.Active)
            throw new InvalidOperationException($"Cannot approve tenant membership while partner network is {network.Status}. Network must be Active.");

        var tenant = await context.Tenants
            .IgnoreQueryFilters()
            .AsNoTracking()
            .FirstOrDefaultAsync(t => t.Id == new TenantId(tenantId) && !t.IsDeleted, ct)
            ?? throw new KeyNotFoundException($"Tenant {tenantId} not found.");

        if (!tenant.IsActive())
            throw new InvalidOperationException($"Tenant {tenantId} is not Active platform-wide and cannot be approved into the network.");

        var membership = await LoadNonRemovedMembershipAsync(networkId, tenantId, ct);
        if (membership.Role == PartnerNetworkTenantRole.Hub && tenant.Type != TenantType.HTX)
            throw new InvalidOperationException($"Tenant {tenantId} is not an HTX tenant and cannot be approved as Hub.");

        membership.Approve(reviewerUserId);
        await SaveWithConcurrencyCheckAsync($"PartnerNetworkTenant ({networkId}, {tenantId})", ct);
        logger?.LogInformation("Approved tenant {TenantId} in PartnerNetwork {NetworkId} by {ReviewerUserId}", tenantId, networkId, reviewerUserId);
    }

    public async Task SuspendTenantAsync(Guid networkId, Guid tenantId, Guid actorUserId, string reason, CancellationToken ct)
    {
        _ = await LoadNetworkAsync(networkId, ct);
        var membership = await LoadNonRemovedMembershipAsync(networkId, tenantId, ct);
        membership.Suspend(actorUserId, reason);
        await SaveWithConcurrencyCheckAsync($"PartnerNetworkTenant ({networkId}, {tenantId})", ct);
        logger?.LogInformation("Suspended tenant {TenantId} in PartnerNetwork {NetworkId}", tenantId, networkId);
    }

    public async Task RemoveTenantAsync(Guid networkId, Guid tenantId, Guid actorUserId, string reason, CancellationToken ct)
    {
        _ = await LoadNetworkAsync(networkId, ct);
        var membership = await LoadNonRemovedMembershipAsync(networkId, tenantId, ct);
        membership.Remove(actorUserId, reason);
        await SaveWithConcurrencyCheckAsync($"PartnerNetworkTenant ({networkId}, {tenantId})", ct);
        logger?.LogInformation("Removed tenant {TenantId} from PartnerNetwork {NetworkId} (history preserved)", tenantId, networkId);
    }

    public async Task UpdateTrustPolicyAsync(
        Guid networkId, Guid tenantId, UpdateNetworkTrustPolicyRequest request, Guid actorUserId, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        _ = await LoadNetworkAsync(networkId, ct);
        var membership = await LoadNonRemovedMembershipAsync(networkId, tenantId, ct);
        membership.UpdateTrustPolicy(
            request.TrustPlatformCredentials,
            request.TrustHtxMemberCredentials,
            request.TrustBusinessLicenseCredentials,
            actorUserId);
        await SaveWithConcurrencyCheckAsync($"PartnerNetworkTenant ({networkId}, {tenantId})", ct);
        logger?.LogInformation("Updated trust policy for tenant {TenantId} in PartnerNetwork {NetworkId}", tenantId, networkId);
    }

    public async Task<IReadOnlyList<PartnerNetworkDto>> ListNetworksAsync(bool includeArchived, CancellationToken ct)
    {
        var query = context.PartnerNetworks
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(n => !n.IsDeleted);

        if (!includeArchived)
            query = query.Where(n => n.Status != PartnerNetworkStatus.Archived);

        var networks = await query.OrderBy(n => n.Code).ToListAsync(ct);
        if (networks.Count == 0)
            return Array.Empty<PartnerNetworkDto>();

        var netIds = networks.Select(n => n.Id).ToList();
        var activeCounts = await context.PartnerNetworkTenants
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(m => !m.IsDeleted && netIds.Contains(m.NetworkId) && m.Status == PartnerNetworkTenantStatus.Active)
            .GroupBy(m => m.NetworkId)
            .Select(g => new { NetworkId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.NetworkId, x => x.Count, ct);

        return networks.Select(n => new PartnerNetworkDto(
            n.Id,
            n.Code,
            n.DisplayName,
            n.RegionCode,
            n.RegionName,
            n.ManagingHtxTenantId,
            n.Status,
            n.CreatedByUserId,
            n.ReviewedByUserId,
            n.ActivatedAt,
            n.StatusReason,
            activeCounts.GetValueOrDefault(n.Id, 0),
            n.CreatedAt)).ToList();
    }

    public async Task<PartnerNetworkDetailDto?> GetNetworkAsync(Guid networkId, CancellationToken ct)
    {
        var network = await context.PartnerNetworks
            .IgnoreQueryFilters()
            .AsNoTracking()
            .FirstOrDefaultAsync(n => n.Id == networkId && !n.IsDeleted, ct);
        if (network is null)
            return null;

        var memberships = await context.PartnerNetworkTenants
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(m => !m.IsDeleted && m.NetworkId == networkId)
            .OrderBy(m => m.Status)
            .ThenByDescending(m => m.JoinedAt)
            .ToListAsync(ct);

        var tenantIdVos = memberships.Select(m => new TenantId(m.TenantIdValue)).Distinct().ToList();
        var tenantNames = tenantIdVos.Count == 0
            ? new Dictionary<Guid, string>()
            : await context.Tenants
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(t => tenantIdVos.Contains(t.Id))
                .Select(t => new { t.Id.Value, t.Name })
                .ToDictionaryAsync(t => t.Value, t => t.Name, ct);

        var tenantDtos = memberships.Select(m => new PartnerNetworkTenantDto(
            m.Id,
            m.NetworkId,
            m.TenantIdValue,
            tenantNames.GetValueOrDefault(m.TenantIdValue),
            m.Role,
            m.Status,
            m.TrustPlatformCredentials,
            m.TrustHtxMemberCredentials,
            m.TrustBusinessLicenseCredentials,
            m.JoinedAt,
            m.ApprovedByUserId,
            m.ApprovedAt,
            m.RemovedAt,
            m.StatusReason)).ToList();

        return new PartnerNetworkDetailDto(
            network.Id,
            network.Code,
            network.DisplayName,
            network.RegionCode,
            network.RegionName,
            network.ManagingHtxTenantId,
            network.Status,
            network.CreatedByUserId,
            network.ReviewedByUserId,
            network.ActivatedAt,
            network.StatusReason,
            network.CreatedAt,
            tenantDtos);
    }

    private async Task<PartnerNetwork> LoadNetworkAsync(Guid networkId, CancellationToken ct)
    {
        return await context.PartnerNetworks
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(n => n.Id == networkId && !n.IsDeleted, ct)
            ?? throw new KeyNotFoundException($"PartnerNetwork {networkId} not found.");
    }

    private async Task<PartnerNetworkTenant> LoadNonRemovedMembershipAsync(Guid networkId, Guid tenantId, CancellationToken ct)
    {
        return await context.PartnerNetworkTenants
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(m => !m.IsDeleted
                && m.NetworkId == networkId
                && m.TenantIdValue == tenantId
                && m.Status != PartnerNetworkTenantStatus.Removed, ct)
            ?? throw new KeyNotFoundException($"Active/pending membership for tenant {tenantId} in network {networkId} not found.");
    }

    private async Task ValidateManagingHtxTenantAsync(Guid htxTenantId, CancellationToken ct)
    {
        if (htxTenantId == Guid.Empty)
            throw new ArgumentException("ManagingHtxTenantId cannot be empty.", nameof(htxTenantId));

        var tenant = await context.Tenants
            .IgnoreQueryFilters()
            .AsNoTracking()
            .FirstOrDefaultAsync(t => t.Id == new TenantId(htxTenantId) && !t.IsDeleted, ct)
            ?? throw new KeyNotFoundException($"Managing HTX tenant {htxTenantId} not found.");

        if (!tenant.IsActive())
            throw new InvalidOperationException($"Managing HTX tenant {htxTenantId} is not active.");

        if (tenant.Type != TenantType.HTX)
            throw new InvalidOperationException($"Tenant {htxTenantId} is not an HTX tenant.");
    }

    private async Task SaveWithConcurrencyCheckAsync(string entityLabel, CancellationToken ct)
    {
        try
        {
            await context.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException ex)
        {
            logger?.LogWarning(ex, "Optimistic concurrency conflict while updating {EntityLabel}", entityLabel);
            throw new InvalidOperationException($"{entityLabel} was modified concurrently. Please reload and retry.", ex);
        }
    }
}
