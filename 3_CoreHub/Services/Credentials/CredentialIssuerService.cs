using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using VanAn.CoreHub.Infrastructure;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Common;

namespace VanAn.CoreHub.Services.Credentials;

public class CredentialIssuerService : ICredentialIssuerService
{
    private readonly VanAnDbContext _context;
    private readonly ILogger<CredentialIssuerService>? _logger;

    public CredentialIssuerService(VanAnDbContext context, ILogger<CredentialIssuerService>? logger = null)
    {
        _context = context;
        _logger = logger;
    }

    public async Task<Guid> CreateAsync(CreateCredentialIssuerRequest request, Guid actorUserId, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (request.IssuerType is CredentialIssuerType.Htx or CredentialIssuerType.TenantPartner)
        {
            if (!request.TenantIdValue.HasValue || request.TenantIdValue.Value == Guid.Empty)
                throw new ArgumentException("TenantIdValue is required for Htx/TenantPartner issuer.", nameof(request));
            if (request.TenantIdValue.Value == PlatformIds.PlatformTenant)
                throw new ArgumentException("Platform sentinel tenant cannot be used as a tenant issuer.", nameof(request));

            var tenant = await _context.Tenants
                .IgnoreQueryFilters()
                .AsNoTracking()
                .FirstOrDefaultAsync(t => t.Id == new TenantId(request.TenantIdValue.Value) && !t.IsDeleted, ct)
                ?? throw new KeyNotFoundException($"Tenant {request.TenantIdValue.Value} not found.");

            if (!tenant.IsActive())
                throw new InvalidOperationException($"Tenant {request.TenantIdValue.Value} is not active.");

            if (request.IssuerType == CredentialIssuerType.Htx && tenant.Type != TenantType.HTX)
                throw new InvalidOperationException($"Tenant {request.TenantIdValue.Value} is not an HTX tenant.");
        }

        var issuer = CredentialIssuer.Create(
            request.IssuerType,
            request.TenantIdValue,
            request.DisplayName,
            request.LegalName,
            actorUserId);

        _context.CredentialIssuers.Add(issuer);
        await _context.SaveChangesAsync(ct);

        _logger?.LogInformation("Created CredentialIssuer {IssuerId} type={IssuerType} status=PendingReview", issuer.Id, issuer.IssuerType);
        return issuer.Id;
    }

    public async Task ActivateAsync(Guid issuerId, Guid reviewerUserId, string? note, CancellationToken ct)
    {
        var issuer = await _context.CredentialIssuers
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(i => i.Id == issuerId && !i.IsDeleted, ct)
            ?? throw new KeyNotFoundException($"CredentialIssuer {issuerId} not found.");

        if (issuer.IssuerType is CredentialIssuerType.Htx or CredentialIssuerType.TenantPartner)
        {
            var tenantId = issuer.TenantIdValue!.Value;
            var tenant = await _context.Tenants
                .IgnoreQueryFilters()
                .AsNoTracking()
                .FirstOrDefaultAsync(t => t.Id == new TenantId(tenantId) && !t.IsDeleted, ct)
                ?? throw new InvalidOperationException($"Tenant {tenantId} does not exist or is deleted.");

            if (!tenant.IsActive())
                throw new InvalidOperationException($"Tenant {tenantId} is suspended or inactive; cannot activate issuer.");

            if (issuer.IssuerType == CredentialIssuerType.Htx && tenant.Type != TenantType.HTX)
                throw new InvalidOperationException($"Tenant {tenantId} is not an HTX tenant.");

            var duplicateActive = await _context.CredentialIssuers
                .IgnoreQueryFilters()
                .AsNoTracking()
                .AnyAsync(i => i.Id != issuer.Id
                    && !i.IsDeleted
                    && i.IssuerType == issuer.IssuerType
                    && i.TenantIdValue == tenantId
                    && i.Status == CredentialIssuerStatus.Active, ct);
            if (duplicateActive)
                throw new InvalidOperationException($"An active {issuer.IssuerType} issuer already exists for tenant {tenantId}.");
        }
        else if (issuer.IssuerType == CredentialIssuerType.Platform)
        {
            var duplicatePlatform = await _context.CredentialIssuers
                .IgnoreQueryFilters()
                .AsNoTracking()
                .AnyAsync(i => i.Id != issuer.Id
                    && !i.IsDeleted
                    && i.IssuerType == CredentialIssuerType.Platform
                    && i.Status == CredentialIssuerStatus.Active, ct);
            if (duplicatePlatform)
                throw new InvalidOperationException("An active Platform issuer already exists.");
        }

        issuer.Activate(reviewerUserId, note);

        try
        {
            await _context.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex)
        {
            _logger?.LogWarning(ex, "Unique active issuer conflict while activating {IssuerId}", issuerId);
            throw new InvalidOperationException("An active issuer already exists for this scope.", ex);
        }
    }

    public async Task SuspendAsync(Guid issuerId, Guid actorUserId, string reason, CancellationToken ct)
    {
        var issuer = await _context.CredentialIssuers
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(i => i.Id == issuerId && !i.IsDeleted, ct)
            ?? throw new KeyNotFoundException($"CredentialIssuer {issuerId} not found.");

        issuer.Suspend(actorUserId, reason);
        await _context.SaveChangesAsync(ct);
    }

    public async Task RevokeAsync(Guid issuerId, Guid actorUserId, string reason, CancellationToken ct)
    {
        var issuer = await _context.CredentialIssuers
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(i => i.Id == issuerId && !i.IsDeleted, ct)
            ?? throw new KeyNotFoundException($"CredentialIssuer {issuerId} not found.");

        issuer.Revoke(actorUserId, reason);
        await _context.SaveChangesAsync(ct);
    }

    public async Task<CredentialIssuerDto?> GetAsync(Guid issuerId, CancellationToken ct)
    {
        var issuer = await _context.CredentialIssuers
            .IgnoreQueryFilters()
            .AsNoTracking()
            .FirstOrDefaultAsync(i => i.Id == issuerId && !i.IsDeleted, ct);

        return issuer is null ? null : ToDto(issuer);
    }

    public async Task<IReadOnlyList<CredentialIssuerDto>> ListAsync(string? status, CancellationToken ct)
    {
        var query = _context.CredentialIssuers
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(i => !i.IsDeleted);

        if (!string.IsNullOrWhiteSpace(status))
        {
            if (!Enum.TryParse<CredentialIssuerStatus>(status, ignoreCase: true, out var parsed) || !Enum.IsDefined(parsed))
                throw new ArgumentException($"Invalid issuer status: {status}.", nameof(status));
            query = query.Where(i => i.Status == parsed);
        }

        var items = await query.OrderByDescending(i => i.CreatedAt).ToListAsync(ct);
        return items.Select(ToDto).ToList();
    }

    private static CredentialIssuerDto ToDto(CredentialIssuer i) => new(
        i.Id,
        i.IssuerType,
        i.TrustLevel,
        i.TenantIdValue,
        i.DisplayName,
        i.LegalName,
        i.Status,
        i.CreatedByUserId,
        i.ReviewedByUserId,
        i.ReviewedAt,
        i.ReviewNote,
        i.CreatedAt);
}
