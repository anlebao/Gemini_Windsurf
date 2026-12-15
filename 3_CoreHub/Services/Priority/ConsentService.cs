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
/// PR1A Priority consent engine. Ledger writes are append-only; outbox rows are staged in
/// the same EF unit of work/SaveChanges transaction as the ledger row. Read-path failures
/// fail closed and never log evidence/PII.
/// </summary>
public class ConsentService : IConsentService
{
    private static readonly JsonSerializerOptions EventJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private readonly IVanAnDbContext _context;
    private readonly IOutboxRepository _outboxRepository;
    private readonly ILogger<ConsentService>? _logger;

    public ConsentService(
        IVanAnDbContext context,
        IOutboxRepository outboxRepository,
        ILogger<ConsentService>? logger = null)
    {
        _context = context;
        _outboxRepository = outboxRepository;
        _logger = logger;
    }

    public async Task<ConsentDto> GrantAsync(GrantConsentCommand command, CancellationToken ct)
    {
        ValidateCustomerAndKey(command.CustomerId, command.IdempotencyKey);
        var purpose = await GetActivePurposeOrThrowAsync(command.Purpose, ct);
        var scope = NormalizeScope(command.TenantScopeId);

        if (!string.IsNullOrWhiteSpace(command.IdempotencyKey))
        {
            var replay = await FindByIdempotencyKeyAsync(
                command.CustomerId, command.Purpose, scope, command.IdempotencyKey, ct);
            if (replay is not null)
                return ToDto(replay, isPersisted: true);
        }

        var now = DateTime.UtcNow;
        var row = CustomerConsent.CreateGrant(
            command.CustomerId,
            purpose,
            scope,
            command.Source,
            command.EvidenceReference,
            command.IdempotencyKey,
            command.CorrelationId,
            now);

        _context.CustomerConsents.Add(row);
        await EnqueueConsentEventAsync(EventTypes.ConsentGranted, row, ct);

        try
        {
            await _context.SaveChangesAsync(ct);
        }
        catch (DbUpdateException) when (!string.IsNullOrWhiteSpace(command.IdempotencyKey))
        {
            DetachFailedAddedEntries();
            var replay = await FindByIdempotencyKeyAsync(
                command.CustomerId, command.Purpose, scope, command.IdempotencyKey!, ct);
            if (replay is not null)
                return ToDto(replay, isPersisted: true);
            throw;
        }

        return ToDto(row, isPersisted: true);
    }

    public async Task<ConsentDto> RevokeAsync(RevokeConsentCommand command, CancellationToken ct)
    {
        ValidateCustomerAndKey(command.CustomerId, command.IdempotencyKey);
        if (command.ConsentId is null && command.Purpose is null)
            throw new ArgumentException("Revoke requires either ConsentId or Purpose.", nameof(command));

        CustomerConsent? targetGrant = null;
        ConsentPurposeKind purposeKind;
        Guid? scope;

        if (command.ConsentId.HasValue)
        {
            // PLATFORM-LEVEL: consent/sharing rows live under PlatformTenant; access is constrained by CustomerId/tenant business keys.
            targetGrant = await _context.CustomerConsents
                .IgnoreQueryFilters()
                .FirstOrDefaultAsync(c => c.Id == command.ConsentId.Value
                    && c.CustomerId == command.CustomerId
                    && c.EventType == ConsentLedgerEventType.Granted, ct)
                ?? throw new KeyNotFoundException($"Consent {command.ConsentId.Value} not found for this customer.");

            purposeKind = targetGrant.Purpose;
            scope = targetGrant.ScopeTenantId;
        }
        else
        {
            purposeKind = command.Purpose!.Value;
            scope = NormalizeScope(command.TenantScopeId);
        }

        var purpose = await GetActivePurposeOrThrowAsync(purposeKind, ct);

        if (!string.IsNullOrWhiteSpace(command.IdempotencyKey))
        {
            var replay = await FindByIdempotencyKeyAsync(
                command.CustomerId, purposeKind, scope, command.IdempotencyKey, ct);
            if (replay is not null)
                return ToDto(replay, isPersisted: true);
        }

        // Revocation is scoped to the same purpose/scope tuple. If the tuple is already
        // revoked (or was never granted), this is a no-op — no ledger noise.
        // PLATFORM-LEVEL: consent/sharing rows live under PlatformTenant; access is constrained by CustomerId/tenant business keys.
        var rows = await _context.CustomerConsents
            .IgnoreQueryFilters()
            .Where(c => c.CustomerId == command.CustomerId
                && c.Purpose == purposeKind
                && c.ScopeTenantId == scope)
            .ToListAsync(ct);
        var latest = OrderLedger(rows).FirstOrDefault();

        if (latest?.EventType != ConsentLedgerEventType.Granted)
        {
            if (latest is not null)
                return ToDto(latest, isPersisted: true);

            return new ConsentDto(
                null,
                command.CustomerId,
                purposeKind,
                purpose.Version,
                scope,
                ConsentLedgerEventType.Revoked,
                null,
                ConsentSource.KhachLinkProfile,
                IsPersisted: false);
        }

        if (targetGrant is not null && latest.Id != targetGrant.Id)
        {
            // The specific grant is no longer the effective row for its tuple; treating the
            // revoke as a no-op preserves append-only evidence without creating misleading noise.
            return ToDto(latest, isPersisted: true);
        }

        var row = CustomerConsent.CreateRevoke(
            command.CustomerId,
            purpose,
            scope,
            latest.Source,
            command.IdempotencyKey,
            command.CorrelationId,
            latest.Id,
            DateTime.UtcNow);

        _context.CustomerConsents.Add(row);
        await EnqueueConsentEventAsync(EventTypes.ConsentRevoked, row, ct);

        try
        {
            await _context.SaveChangesAsync(ct);
        }
        catch (DbUpdateException) when (!string.IsNullOrWhiteSpace(command.IdempotencyKey))
        {
            DetachFailedAddedEntries();
            var replay = await FindByIdempotencyKeyAsync(
                command.CustomerId, purposeKind, scope, command.IdempotencyKey!, ct);
            if (replay is not null)
                return ToDto(replay, isPersisted: true);
            throw;
        }

        return ToDto(row, isPersisted: true);
    }

    public async Task<IReadOnlyList<ConsentStatusDto>> ListCurrentAsync(Guid customerId, Guid? tenantScopeId, CancellationToken ct)
    {
        if (customerId == Guid.Empty)
            throw new ArgumentException("CustomerId cannot be empty.", nameof(customerId));
        var scope = NormalizeScope(tenantScopeId);

        // PLATFORM-LEVEL: consent/sharing rows live under PlatformTenant; access is constrained by CustomerId/tenant business keys.
        var rows = await _context.CustomerConsents
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(c => c.CustomerId == customerId
                && (scope == null || c.ScopeTenantId == null || c.ScopeTenantId == scope))
            .ToListAsync(ct);

        return rows
            .GroupBy(c => new { c.Purpose, c.ScopeTenantId })
            .Select(group =>
            {
                var ordered = OrderLedger(group).ToList();
                var latest = ordered[0];
                var latestGrant = ordered.FirstOrDefault(r => r.EventType == ConsentLedgerEventType.Granted);
                var latestRevoke = ordered.FirstOrDefault(r => r.EventType == ConsentLedgerEventType.Revoked);
                var granted = latest.EventType == ConsentLedgerEventType.Granted;
                return new ConsentStatusDto(
                    latest.Purpose,
                    latest.PurposeVersion,
                    granted ? "Granted" : "Revoked",
                    latest.ScopeTenantId,
                    latestGrant?.EventAt,
                    granted ? null : latestRevoke?.EventAt);
            })
            .OrderBy(d => d.Purpose)
            .ThenBy(d => d.ScopeTenantId)
            .ToList();
    }

    public async Task<ConsentDecision> CheckAsync(Guid customerId, ConsentPurposeKind purpose, Guid? requestingTenantId, CancellationToken ct)
    {
        var evaluatedAt = DateTime.UtcNow;
        try
        {
            if (customerId == Guid.Empty)
                return new ConsentDecision(false, "NO_CONSENT", null, null, evaluatedAt);

            var scope = NormalizeScope(requestingTenantId);
            var activePurpose = await GetActivePurposeOrNullAsync(purpose, ct);
            if (activePurpose is null)
                return new ConsentDecision(false, "PURPOSE_INACTIVE", null, null, evaluatedAt);

            // PLATFORM-LEVEL: consent/sharing rows live under PlatformTenant; access is constrained by CustomerId/tenant business keys.
            var rows = await _context.CustomerConsents
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(c => c.CustomerId == customerId
                    && c.Purpose == purpose
                    && (c.ScopeTenantId == null || (scope != null && c.ScopeTenantId == scope)))
                .ToListAsync(ct);

            var latest = OrderLedger(rows).FirstOrDefault();
            if (latest is null)
                return new ConsentDecision(false, "NO_CONSENT", null, activePurpose.Version, evaluatedAt);

            var allowed = latest.EventType == ConsentLedgerEventType.Granted;
            return new ConsentDecision(
                allowed,
                allowed ? "ALLOWED" : "CONSENT_REVOKED",
                latest.Id,
                latest.PurposeVersion,
                evaluatedAt);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Fail-closed by contract. Never include evidence/customer payloads in logs.
            _logger?.LogWarning(ex, "Priority consent check failed closed for purpose {Purpose}", purpose);
            return new ConsentDecision(false, "CONSENT_CHECK_ERROR", null, null, evaluatedAt);
        }
    }

    private async Task<ConsentPurpose> GetActivePurposeOrThrowAsync(ConsentPurposeKind kind, CancellationToken ct)
    {
        // PLATFORM-LEVEL: consent/sharing rows live under PlatformTenant; access is constrained by CustomerId/tenant business keys.
        var versions = await _context.ConsentPurposes
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(p => p.Purpose == kind)
            .ToListAsync(ct);

        if (versions.Count == 0)
            throw new ArgumentException($"Unknown consent purpose: {kind}.", nameof(kind));

        var active = SelectActivePurpose(versions, DateTime.UtcNow);
        return active ?? throw new InvalidOperationException($"Consent purpose {kind} is not active/effective.");
    }

    private async Task<ConsentPurpose?> GetActivePurposeOrNullAsync(ConsentPurposeKind kind, CancellationToken ct)
    {
        // PLATFORM-LEVEL: consent/sharing rows live under PlatformTenant; access is constrained by CustomerId/tenant business keys.
        var versions = await _context.ConsentPurposes
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(p => p.Purpose == kind)
            .ToListAsync(ct);
        return SelectActivePurpose(versions, DateTime.UtcNow);
    }

    private static ConsentPurpose? SelectActivePurpose(IEnumerable<ConsentPurpose> versions, DateTime utcNow)
        => versions
            .Where(p => p.IsEffectiveAt(utcNow))
            .OrderByDescending(p => p.Version)
            .FirstOrDefault();

    private async Task<CustomerConsent?> FindByIdempotencyKeyAsync(
        Guid customerId,
        ConsentPurposeKind purpose,
        Guid? scope,
        string key,
        CancellationToken ct)
    {
        // PLATFORM-LEVEL: consent/sharing rows live under PlatformTenant; access is constrained by CustomerId/tenant business keys.
        var matches = await _context.CustomerConsents
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(c => c.CustomerId == customerId
                && c.Purpose == purpose
                && c.ScopeTenantId == scope
                && c.IdempotencyKey == key)
            .ToListAsync(ct);
        return OrderLedger(matches).FirstOrDefault();
    }

    private async Task EnqueueConsentEventAsync(string eventType, CustomerConsent row, CancellationToken ct)
    {
        var payload = new
        {
            eventId = row.Id,
            customerId = row.CustomerId,
            purpose = row.Purpose.ToString(),
            purposeVersion = row.PurposeVersion,
            scopeTenantId = row.ScopeTenantId,
            occurredAtUtc = row.EventAt,
            correlationId = row.CorrelationId
        };

        await _outboxRepository.EnqueueAsync(
            new OutboxEvent(
                new TenantId(PlatformIds.PlatformTenant),
                new ElectronicInvoiceId(Guid.Empty),
                eventType,
                JsonSerializer.Serialize(payload, EventJsonOptions),
                routingKey: null,
                correlationId: row.CorrelationId),
            ct);
    }

    private void DetachFailedAddedEntries()
    {
        if (_context is not DbContext efContext)
            return;

        foreach (var entry in efContext.ChangeTracker.Entries()
            .Where(e => e.State == EntityState.Added
                && (e.Entity is CustomerConsent || e.Entity is CoreOutboxMessage))
            .ToList())
        {
            entry.State = EntityState.Detached;
        }
    }

    private static IEnumerable<CustomerConsent> OrderLedger(IEnumerable<CustomerConsent> rows)
        => rows
            .OrderByDescending(r => r.EventAt)
            .ThenByDescending(r => r.CreatedAt)
            // Final byte-wise deterministic tie-break. Random UUID order is not chronological;
            // it exists only to make exact timestamp ties stable across repeated evaluations.
            .ThenByDescending(r => r.Id.ToString("N"), StringComparer.Ordinal);

    private static ConsentDto ToDto(CustomerConsent row, bool isPersisted)
        => new(
            row.Id,
            row.CustomerId,
            row.Purpose,
            row.PurposeVersion,
            row.ScopeTenantId,
            row.EventType,
            row.EventAt,
            row.Source,
            isPersisted);

    private static Guid? NormalizeScope(Guid? scope)
    {
        if (scope == Guid.Empty)
            throw new ArgumentException("Tenant scope cannot be empty; use null for global consent.", nameof(scope));
        return scope;
    }

    private static void ValidateCustomerAndKey(Guid customerId, string? idempotencyKey)
    {
        if (customerId == Guid.Empty)
            throw new ArgumentException("CustomerId cannot be empty.", nameof(customerId));
        if (idempotencyKey?.Length > 100)
            throw new ArgumentException("IdempotencyKey must be at most 100 characters.", nameof(idempotencyKey));
    }
}
