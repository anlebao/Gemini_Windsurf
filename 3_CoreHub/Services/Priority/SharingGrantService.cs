using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using VanAn.CoreHub.Infrastructure;
using VanAn.CoreHub.Infrastructure.Messaging;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Aggregates.PriorityConsentAggregate;
using VanAn.Shared.Domain.Common;
using CoreOutboxMessage = VanAn.CoreHub.Infrastructure.OutboxMessage;

namespace VanAn.CoreHub.Services.Priority;

/// <summary>
/// PR1A sharing grant service. Reuses the unique customer/tenant/category row and
/// reactivates it after revocation so operational history remains coherent.
/// </summary>
public class SharingGrantService : ISharingGrantService
{
    private static readonly JsonSerializerOptions EventJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private readonly IVanAnDbContext _context;
    private readonly IOutboxRepository _outboxRepository;
    private readonly ILogger<SharingGrantService>? _logger;

    public SharingGrantService(
        IVanAnDbContext context,
        IOutboxRepository outboxRepository,
        ILogger<SharingGrantService>? logger = null)
    {
        _context = context;
        _outboxRepository = outboxRepository;
        _logger = logger;
    }

    public async Task<SharingGrantDto> CreateOrReactivateAsync(CreateSharingGrantCommand command, CancellationToken ct)
    {
        ValidateCommand(command);

        // PLATFORM-LEVEL: consent/sharing rows live under PlatformTenant; access is constrained by CustomerId/tenant business keys.
        // Tenant existence is validated as a logical reference; PR1A intentionally does not create a database FK.
        var tenantExists = await _context.Tenants
            .IgnoreQueryFilters()
            .AsNoTracking()
            .AnyAsync(t => t.Id == new TenantId(command.TenantId), ct);
        if (!tenantExists)
            throw new KeyNotFoundException($"Tenant {command.TenantId} not found.");

        // PLATFORM-LEVEL: consent/sharing rows live under PlatformTenant; access is constrained by CustomerId/tenant business keys.
        var existing = await _context.SharingGrants
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(g => g.CustomerId == command.CustomerId
                && g.GrantTenantId == command.TenantId
                && g.DataCategory == command.DataCategory, ct);

        if (existing is null)
        {
            var row = SharingGrant.Create(
                command.CustomerId,
                command.TenantId,
                command.DataCategory,
                command.ExpiresAt,
                command.Source,
                command.IdempotencyKey,
                DateTime.UtcNow);

            _context.SharingGrants.Add(row);
            await EnqueueSharingEventAsync(EventTypes.SharingGrantCreated, row, ct);

            try
            {
                await _context.SaveChangesAsync(ct);
            }
            catch (DbUpdateException ex) when (!string.IsNullOrWhiteSpace(command.IdempotencyKey))
            {
                DetachFailedAddedEntries();
                var replay = await FindTupleAsync(command, ct);
                if (replay is not null)
                    return ToDto(replay);
                _logger?.LogWarning(ex, "Sharing grant unique replay lookup failed for tuple.");
                throw;
            }

            return ToDto(row);
        }

        if (!string.IsNullOrWhiteSpace(command.IdempotencyKey)
            && string.Equals(existing.IdempotencyKey, command.IdempotencyKey, StringComparison.Ordinal))
        {
            return ToDto(existing);
        }

        if (existing.Status == SharingGrantStatus.Active && existing.IsCurrentlyValid(DateTime.UtcNow))
            return ToDto(existing);

        if (existing.Status == SharingGrantStatus.Revoked || !existing.IsCurrentlyValid(DateTime.UtcNow))
        {
            existing.Reactivate(command.ExpiresAt, command.Source, command.IdempotencyKey, DateTime.UtcNow);
            await EnqueueSharingEventAsync(EventTypes.SharingGrantCreated, existing, ct);
            await _context.SaveChangesAsync(ct);
        }

        return ToDto(existing);
    }

    public async Task<IReadOnlyList<SharingGrantDto>> ListForCustomerAsync(Guid customerId, CancellationToken ct)
    {
        if (customerId == Guid.Empty)
            throw new ArgumentException("CustomerId cannot be empty.", nameof(customerId));

        // PLATFORM-LEVEL: consent/sharing rows live under PlatformTenant; access is constrained by CustomerId/tenant business keys.
        return await _context.SharingGrants
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(g => g.CustomerId == customerId)
            .OrderByDescending(g => g.GrantedAt)
            .Select(g => ToDto(g))
            .ToListAsync(ct);
    }

    public async Task<SharingGrantDto> RevokeAsync(Guid grantId, Guid customerId, CancellationToken ct)
    {
        if (grantId == Guid.Empty)
            throw new ArgumentException("GrantId cannot be empty.", nameof(grantId));
        if (customerId == Guid.Empty)
            throw new ArgumentException("CustomerId cannot be empty.", nameof(customerId));

        // PLATFORM-LEVEL: consent/sharing rows live under PlatformTenant; access is constrained by CustomerId/tenant business keys.
        var row = await _context.SharingGrants
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(g => g.Id == grantId && g.CustomerId == customerId, ct)
            ?? throw new KeyNotFoundException($"Sharing grant {grantId} not found for this customer.");

        if (row.Status == SharingGrantStatus.Revoked)
            return ToDto(row);

        row.Revoke(DateTime.UtcNow);
        await EnqueueSharingEventAsync(EventTypes.SharingGrantRevoked, row, ct);
        await _context.SaveChangesAsync(ct);
        return ToDto(row);
    }

    public async Task<bool> HasValidGrantAsync(Guid customerId, Guid tenantId, SharingDataCategory category, CancellationToken ct)
    {
        if (customerId == Guid.Empty || tenantId == Guid.Empty)
            return false;

        // PLATFORM-LEVEL: consent/sharing rows live under PlatformTenant; access is constrained by CustomerId/tenant business keys.
        var rows = await _context.SharingGrants
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(g => g.CustomerId == customerId
                && g.GrantTenantId == tenantId
                && g.DataCategory == category)
            .ToListAsync(ct);

        var now = DateTime.UtcNow;
        return rows.Any(g => g.IsCurrentlyValid(now));
    }

    private async Task<SharingGrant?> FindTupleAsync(CreateSharingGrantCommand command, CancellationToken ct)
    {
        // PLATFORM-LEVEL: consent/sharing rows live under PlatformTenant; access is constrained by CustomerId/tenant business keys.
        return await _context.SharingGrants
            .IgnoreQueryFilters()
            .AsNoTracking()
            .FirstOrDefaultAsync(g => g.CustomerId == command.CustomerId
                && g.GrantTenantId == command.TenantId
                && g.DataCategory == command.DataCategory, ct);
    }

    private async Task EnqueueSharingEventAsync(string eventType, SharingGrant row, CancellationToken ct)
    {
        var payload = new
        {
            eventId = row.Id,
            grantId = row.Id,
            customerId = row.CustomerId,
            tenantId = row.GrantTenantId,
            dataCategory = row.DataCategory.ToString(),
            expiresAtUtc = row.ExpiresAt,
            occurredAtUtc = row.Status == SharingGrantStatus.Revoked ? row.RevokedAt : row.GrantedAt
        };

        await _outboxRepository.EnqueueAsync(
            new OutboxEvent(
                new TenantId(PlatformIds.PlatformTenant),
                new ElectronicInvoiceId(Guid.Empty),
                eventType,
                JsonSerializer.Serialize(payload, EventJsonOptions),
                routingKey: null,
                correlationId: null),
            ct);
    }

    private void DetachFailedAddedEntries()
    {
        if (_context is not DbContext efContext)
            return;

        foreach (var entry in efContext.ChangeTracker.Entries()
            .Where(e => e.State == EntityState.Added
                && (e.Entity is SharingGrant || e.Entity is CoreOutboxMessage))
            .ToList())
        {
            entry.State = EntityState.Detached;
        }
    }

    private static SharingGrantDto ToDto(SharingGrant row)
        => new(
            row.Id,
            row.CustomerId,
            row.GrantTenantId,
            row.DataCategory,
            row.Status,
            row.GrantedAt,
            row.ExpiresAt,
            row.RevokedAt);

    private static void ValidateCommand(CreateSharingGrantCommand command)
    {
        if (command.CustomerId == Guid.Empty)
            throw new ArgumentException("CustomerId cannot be empty.", nameof(command));
        if (command.TenantId == Guid.Empty)
            throw new ArgumentException("TenantId cannot be empty.", nameof(command));
        if (command.ExpiresAt.HasValue && command.ExpiresAt.Value.Kind != DateTimeKind.Utc)
            throw new ArgumentException("ExpiresAt must be UTC.", nameof(command));
        if (command.ExpiresAt.HasValue && command.ExpiresAt.Value <= DateTime.UtcNow)
            throw new ArgumentException("ExpiresAt must be in the future.", nameof(command));
        if (command.IdempotencyKey?.Length > 100)
            throw new ArgumentException("IdempotencyKey must be at most 100 characters.", nameof(command));
    }
}
