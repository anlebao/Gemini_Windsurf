using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using VanAn.CoreHub.Infrastructure;
using VanAn.CoreHub.Infrastructure.Messaging;
using VanAn.CoreHub.Services.Priority;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Aggregates.PriorityConsentAggregate;
using VanAn.Shared.Domain.Aggregates.PriorityPrivacyAggregate;
using VanAn.Shared.Domain.Common;
using UserRole = VanAn.Shared.Domain.Aggregates.UserAggregate.UserRole;
using CoreOutboxMessage = VanAn.CoreHub.Infrastructure.OutboxMessage;

namespace VanAn.CoreHub.Services.Privacy;

/// <summary>
/// PR1C: privacy rights service — customer self-service (requests, settings, history,
/// export) + internal 72h-SLA workflow (review/complete/reject) incl. erasure/restriction
/// execution per card §6. Outbox rows are staged in the same SaveChanges transaction as
/// the request state change (PR1A pattern). Personal-data read/export operations are
/// fail-closed on audit write (<see cref="PrivacyAuditWriteException"/>).
/// </summary>
public class PrivacyRightsService : IPrivacyRightsService
{
    private const int MaxHistoryPageSize = 50;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter() }
    };

    private static readonly JsonSerializerOptions EventJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private readonly IVanAnDbContext _db;
    private readonly IConsentService _consents;
    private readonly ISharingGrantService _sharing;
    private readonly IOutboxRepository _outbox;
    private readonly IDataAccessAuditRecorder _audit;
    private readonly IPrivacyErasurePlanner _planner;
    private readonly ILogger<PrivacyRightsService>? _logger;

    public PrivacyRightsService(
        IVanAnDbContext db,
        IConsentService consents,
        ISharingGrantService sharing,
        IOutboxRepository outbox,
        IDataAccessAuditRecorder audit,
        IPrivacyErasurePlanner planner,
        ILogger<PrivacyRightsService>? logger = null)
    {
        _db = db;
        _consents = consents;
        _sharing = sharing;
        _outbox = outbox;
        _audit = audit;
        _planner = planner;
        _logger = logger;
    }

    // ── Requests: customer-facing ────────────────────────────────────────────

    public async Task<PrivacyRequestDto> SubmitRequestAsync(SubmitPrivacyRequestCommand command, CancellationToken ct)
    {
        if (command.CustomerId == Guid.Empty)
            throw new ArgumentException("CustomerId cannot be empty.", nameof(command));
        if (!Enum.IsDefined(command.Type))
            throw new ArgumentException($"Unknown privacy request type: {command.Type}.", nameof(command));
        if (command.CustomerNote?.Length > 1000)
            throw new ArgumentException("CustomerNote must be at most 1000 characters.", nameof(command));
        if (command.IdempotencyKey?.Length > 100)
            throw new ArgumentException("IdempotencyKey must be at most 100 characters.", nameof(command));

        // PLATFORM-LEVEL: request rows live under PlatformTenant; constrained by explicit CustomerId.
        if (!string.IsNullOrWhiteSpace(command.IdempotencyKey))
        {
            var replay = await _db.PrivacyRequests
                .IgnoreQueryFilters()
                .AsNoTracking()
                .FirstOrDefaultAsync(r => r.CustomerId == command.CustomerId
                    && r.Type == command.Type
                    && r.IdempotencyKey == command.IdempotencyKey, ct);
            if (replay is not null)
                return ToDto(replay);
        }

        // Card §5.2 — one open request per (customer, type); duplicates → 409 + existing id.
        var open = await _db.PrivacyRequests
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(r => r.CustomerId == command.CustomerId
                && r.Type == command.Type
                && (r.Status == PrivacyRequestStatus.Submitted || r.Status == PrivacyRequestStatus.UnderReview))
            .OrderByDescending(r => r.RequestedAt)
            .FirstOrDefaultAsync(ct);
        if (open is not null)
        {
            throw new PrivacyConflictException(
                "open_request_exists",
                $"An open {command.Type} request already exists for this customer.",
                open.Id);
        }

        var now = DateTime.UtcNow;
        var request = PrivacyRequest.Create(
            command.CustomerId, command.Type, command.CustomerNote,
            command.IdempotencyKey, command.CorrelationId, now);
        _db.PrivacyRequests.Add(request);
        await EnqueueEventAsync(EventTypes.PrivacyRequestCreated, request, ct);

        try
        {
            await _db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException) when (!string.IsNullOrWhiteSpace(command.IdempotencyKey))
        {
            // Unique (CustomerId, Type, IdempotencyKey) race — re-read and return the winner.
            DetachFailedAddedEntries();
            var replay = await _db.PrivacyRequests
                .IgnoreQueryFilters()
                .AsNoTracking()
                .FirstOrDefaultAsync(r => r.CustomerId == command.CustomerId
                    && r.Type == command.Type
                    && r.IdempotencyKey == command.IdempotencyKey, ct);
            if (replay is not null)
                return ToDto(replay);
            throw;
        }

        // Audit (fail-closed per card §5.3) — separate durable write after the request commit.
        await _audit.RecordAsync(new DataAccessAuditEntry(
            command.CustomerId,
            DataAccessActorType.Customer,
            Action: DataAccessAction.SubmitPrivacyRequest,
            FieldsAccessed: "privacyRequest",
            Endpoint: "POST /api/v1/priority/privacy/requests",
            Outcome: DataAccessOutcome.Allowed,
            ReasonCode: command.Type.ToString(),
            CorrelationId: command.CorrelationId), ct);

        return ToDto(request);
    }

    public async Task<IReadOnlyList<PrivacyRequestDto>> ListMyRequestsAsync(Guid customerId, CancellationToken ct)
    {
        if (customerId == Guid.Empty)
            throw new ArgumentException("CustomerId cannot be empty.", nameof(customerId));

        // PLATFORM-LEVEL: constrained by explicit CustomerId (token boundary).
        var rows = await _db.PrivacyRequests
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(r => r.CustomerId == customerId)
            .OrderByDescending(r => r.RequestedAt)
            .ToListAsync(ct);
        return rows.Select(ToDto).ToList();
    }

    public async Task<PrivacyRequestDto?> GetMyRequestAsync(Guid customerId, Guid requestId, CancellationToken ct)
    {
        if (customerId == Guid.Empty || requestId == Guid.Empty)
            return null;

        // PLATFORM-LEVEL: constrained by explicit CustomerId — cross-customer reads return null (404).
        var row = await _db.PrivacyRequests
            .IgnoreQueryFilters()
            .AsNoTracking()
            .FirstOrDefaultAsync(r => r.Id == requestId && r.CustomerId == customerId, ct);
        return row is null ? null : ToDto(row);
    }

    public async Task<PrivacyRequestDto?> CancelMyRequestAsync(Guid customerId, Guid requestId, string? idempotencyKey, CancellationToken ct)
    {
        if (customerId == Guid.Empty || requestId == Guid.Empty)
            return null;
        if (idempotencyKey?.Length > 100)
            throw new ArgumentException("IdempotencyKey must be at most 100 characters.", nameof(idempotencyKey));

        // PLATFORM-LEVEL: constrained by explicit CustomerId.
        var request = await _db.PrivacyRequests
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(r => r.Id == requestId && r.CustomerId == customerId, ct);
        if (request is null)
            return null;

        request.Cancel(DateTime.UtcNow); // throws InvalidOperationException on final states
        await _db.SaveChangesAsync(ct);

        await _audit.RecordAsync(new DataAccessAuditEntry(
            customerId,
            DataAccessActorType.Customer,
            Action: DataAccessAction.SubmitPrivacyRequest,
            FieldsAccessed: "privacyRequest",
            Endpoint: $"POST /api/v1/priority/privacy/requests/{requestId}/cancel",
            Outcome: DataAccessOutcome.Allowed,
            ReasonCode: "cancel"), ct);

        return ToDto(request);
    }

    // ── Export (fail-closed audit) ───────────────────────────────────────────

    public async Task<PrivacyExportDto> ExportMyDataAsync(Guid customerId, CancellationToken ct)
    {
        if (customerId == Guid.Empty)
            throw new ArgumentException("CustomerId cannot be empty.", nameof(customerId));

        // PLATFORM-LEVEL: customer row is tenant-scoped; export is a platform identity lookup.
        var customer = await _db.Customers
            .IgnoreQueryFilters()
            .AsNoTracking()
            .FirstOrDefaultAsync(c => c.Id == customerId, ct)
            ?? throw new KeyNotFoundException($"Customer {customerId} not found.");

        var consents = await _consents.ListCurrentAsync(customerId, tenantScopeId: null, ct);
        var grants = await _sharing.ListForCustomerAsync(customerId, ct);
        var settings = await GetOrCreateSettingsRowAsync(customerId, customer.MinorRestricted == true, ct);

        // PLATFORM-LEVEL: requests/audits live under PlatformTenant; constrained by explicit CustomerId.
        var requests = await _db.PrivacyRequests
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(r => r.CustomerId == customerId)
            .OrderByDescending(r => r.RequestedAt)
            .ToListAsync(ct);

        var history = await _db.DataAccessAudits
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(a => a.CustomerId == customerId)
            .OrderByDescending(a => a.AccessedAt)
            .Take(MaxHistoryPageSize)
            .ToListAsync(ct);

        var payload = new
        {
            schemaVersion = "1.0",
            generatedAtUtc = DateTime.UtcNow,
            customer = new
            {
                customerId = customer.Id,
                customer.FullName,
                customer.PhoneNumber,
                customer.Email,
                birthday = customer.Birthday?.ToString("yyyy-MM-dd"),
                customer.CustomerTier,
                customer.LoyaltyPoints,
                priorityEnabled = customer.PriorityEnabled ?? false,
                priorityMode = customer.PriorityMode ?? false,
                minorRestricted = customer.MinorRestricted ?? false
            },
            consents = consents.Select(c => new
            {
                purpose = c.Purpose,
                version = c.Version,
                status = c.Status,
                scopeTenantId = c.ScopeTenantId,
                grantedAt = c.GrantedAt,
                revokedAt = c.RevokedAt
            }),
            sharingGrants = grants.Select(g => new
            {
                grantId = g.GrantId,
                tenantId = g.TenantId,
                dataCategory = g.DataCategory,
                status = g.Status,
                grantedAt = g.GrantedAt,
                expiresAt = g.ExpiresAt,
                revokedAt = g.RevokedAt
            }),
            privacySettings = new
            {
                settings.HideBasicProfileFromTenants,
                settings.HideContactInfoFromTenants,
                settings.HidePreferencesFromTenants,
                settings.HideCredentialsFromTenants,
                settings.HideLoyaltySummaryFromTenants,
                settings.HidePresenceHistoryFromTenants,
                updatedAtUtc = settings.UpdatedAtUtc
            },
            privacyRequests = requests.Select(r => new
            {
                requestId = r.Id,
                type = r.Type,
                status = r.Status,
                outcome = r.Outcome,
                requestedAtUtc = r.RequestedAt,
                dueAtUtc = r.DueAt,
                completedAtUtc = r.CompletedAt
            }),
            accessHistory = history.Select(a => new
            {
                auditId = a.Id,
                actorType = a.ActorType,
                accessorTenantId = a.AccessorTenantId,
                action = a.Action,
                purpose = a.Purpose,
                dataCategory = a.DataCategory,
                fieldsAccessed = a.FieldsAccessed,
                endpoint = a.Endpoint,
                outcome = a.Outcome,
                accessedAtUtc = a.AccessedAt
            }),
            legalRetention = new
            {
                noteVi = "Một số dữ liệu có thể được giữ theo nghĩa vụ pháp lý/kế toán sau khi thu hồi hoặc yêu cầu xóa.",
                categories = new object[]
                {
                    new { key = "orders_accounting_invoices", retentionClass = "legal_hold" },
                    new { key = "consent_evidence", retentionClass = "legal_evidence" },
                    new { key = "security_access_audit", retentionClass = "retention_window" }
                }
            }
        };

        var json = JsonSerializer.Serialize(payload, JsonOptions);
        var fileName = $"vanan-privacy-export-{customerId:N}-{DateTime.UtcNow:yyyyMMddHHmmss}.json";

        // Fail-closed per card §5.3: export MUST be audited; if the write fails the
        // PrivacyAuditWriteException propagates and the caller returns 503 — no payload.
        await _audit.RecordAsync(new DataAccessAuditEntry(
            customerId,
            DataAccessActorType.Customer,
            Action: DataAccessAction.ExportData,
            FieldsAccessed: "customer,consents,sharingGrants,privacySettings,privacyRequests,accessHistory,legalRetention",
            Endpoint: "GET /api/v1/priority/privacy/export",
            Outcome: DataAccessOutcome.Allowed), ct);

        return new PrivacyExportDto(json, fileName);
    }

    // ── Settings ─────────────────────────────────────────────────────────────

    public async Task<CustomerPrivacySettingDto> GetSettingsAsync(Guid customerId, CancellationToken ct)
    {
        var customer = await LoadCustomerOrThrowAsync(customerId, ct);
        var minor = customer.MinorRestricted == true;
        var settings = await GetOrCreateSettingsRowAsync(customerId, minor, ct);

        // Read of personal privacy state is audited (card §5.3).
        await _audit.RecordAsync(new DataAccessAuditEntry(
            customerId,
            DataAccessActorType.Customer,
            Action: DataAccessAction.ViewProfile,
            FieldsAccessed: "privacySettings",
            Endpoint: "GET /api/v1/priority/privacy/settings",
            Outcome: DataAccessOutcome.Allowed), ct);

        return ToDto(settings, minor);
    }

    public async Task<CustomerPrivacySettingDto> UpdateSettingsAsync(Guid customerId, UpdatePrivacySettingsCommand command, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(command);
        var customer = await LoadCustomerOrThrowAsync(customerId, ct);
        var minor = customer.MinorRestricted == true;

        var anyUnset = !(command.HideBasicProfileFromTenants
            && command.HideContactInfoFromTenants
            && command.HidePreferencesFromTenants
            && command.HideCredentialsFromTenants
            && command.HideLoyaltySummaryFromTenants
            && command.HidePresenceHistoryFromTenants);

        // Card §5.4 chốt 409: minor-restricted customers cannot lower their protection.
        if (minor && anyUnset)
        {
            throw new PrivacyConflictException(
                "minor_restricted",
                "Tài khoản cần giám hộ không được tắt các biện pháp bảo vệ quyền riêng tư.");
        }

        var settings = await GetOrCreateSettingsRowAsync(customerId, minor, ct);
        settings.Update(
            command.HideBasicProfileFromTenants,
            command.HideContactInfoFromTenants,
            command.HidePreferencesFromTenants,
            command.HideCredentialsFromTenants,
            command.HideLoyaltySummaryFromTenants,
            command.HidePresenceHistoryFromTenants,
            DateTime.UtcNow);
        await _db.SaveChangesAsync(ct);

        await _audit.RecordAsync(new DataAccessAuditEntry(
            customerId,
            DataAccessActorType.Customer,
            Action: DataAccessAction.UpdatePrivacySettings,
            FieldsAccessed: "privacySettings",
            Endpoint: "PUT /api/v1/priority/privacy/settings",
            Outcome: DataAccessOutcome.Allowed), ct);

        return ToDto(settings, minor);
    }

    // ── Access history ───────────────────────────────────────────────────────

    public async Task<PagedResult<DataAccessAuditDto>> GetAccessHistoryAsync(Guid customerId, int page, int pageSize, CancellationToken ct)
    {
        if (customerId == Guid.Empty)
            throw new ArgumentException("CustomerId cannot be empty.", nameof(customerId));
        if (page < 1)
            throw new ArgumentOutOfRangeException(nameof(page), "Page must be >= 1.");
        if (pageSize < 1)
            throw new ArgumentOutOfRangeException(nameof(pageSize), "PageSize must be >= 1.");
        var size = Math.Min(pageSize, MaxHistoryPageSize);

        // PLATFORM-LEVEL: audit rows live under PlatformTenant; constrained by explicit CustomerId.
        // NOTE: viewing access history does NOT record a view-of-history audit row — it is
        // itself the audit UI; a self-referential row per page view would be noise.
        var query = _db.DataAccessAudits
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(a => a.CustomerId == customerId);

        var total = await query.CountAsync(ct);
        var rows = await query
            .OrderByDescending(a => a.AccessedAt)
            .Skip((page - 1) * size)
            .Take(size)
            .ToListAsync(ct);

        // PV1: batch-resolve display labels — tenant names + actor roles (owner/staff).
        // Raw ActorUserId is never returned; only a role-derived label is (D3).
        var tenantNames = await ResolveTenantNamesAsync(
            rows.Where(a => a.AccessorTenantId.HasValue).Select(a => a.AccessorTenantId!.Value), ct);
        var actorLabels = await ResolveActorLabelsAsync(rows, ct);

        var items = rows.Select(a => new DataAccessAuditDto(
            a.Id, a.CustomerId, a.ActorType, a.AccessorTenantId, a.Action,
            a.Purpose, a.DataCategory, a.FieldsAccessed, a.Endpoint,
            a.Outcome, a.ReasonCode, a.AccessedAt, a.CorrelationId,
            AccessorTenantName: a.AccessorTenantId.HasValue && tenantNames.TryGetValue(a.AccessorTenantId.Value, out var tn) ? tn : null,
            ActorLabel: ActorLabelFor(a, actorLabels))).ToList();

        return new PagedResult<DataAccessAuditDto>(items, page, size, total);
    }

    /// <summary>PV1: tenantId → shop display name (platform-level batch lookup).</summary>
    private async Task<Dictionary<Guid, string>> ResolveTenantNamesAsync(IEnumerable<Guid> tenantIds, CancellationToken ct)
    {
        var ids = tenantIds.Distinct().Select(g => new TenantId(g)).ToList();
        if (ids.Count == 0) return new();
        // PLATFORM-LEVEL: audit rows are cross-tenant by design; constrained by explicit id set.
        return await _db.Tenants
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(t => ids.Contains(t.Id))
            .ToDictionaryAsync(t => t.Id.Value, t => t.Name, ct);
    }

    /// <summary>PV1: (ActorUserId, AccessorTenantId) → role via UserTenants.</summary>
    private async Task<Dictionary<(Guid UserId, Guid TenantId), UserRole>> ResolveActorLabelsAsync(
        List<DataAccessAudit> rows, CancellationToken ct)
    {
        var actorIds = rows.Where(a => a.ActorUserId.HasValue).Select(a => a.ActorUserId!.Value).Distinct().ToList();
        if (actorIds.Count == 0) return new();
        // PLATFORM-LEVEL: UserTenants rows are tenant-scoped; constrained by explicit actor id set.
        var userTenants = await _db.UserTenants
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(ut => actorIds.Contains(ut.UserId) && ut.IsActive)
            .ToListAsync(ct);
        var map = new Dictionary<(Guid, Guid), UserRole>();
        foreach (var ut in userTenants)
            map[(ut.UserId, ut.TenantId.Value)] = ut.Role;
        return map;
    }

    private static string? ActorLabelFor(DataAccessAudit a, Dictionary<(Guid, Guid), UserRole> roles)
        => a.ActorType switch
        {
            DataAccessActorType.Customer => "Bạn",
            DataAccessActorType.SystemAdmin => "Quản trị hệ thống",
            DataAccessActorType.System => "Hệ thống",
            DataAccessActorType.Staff => a.ActorUserId.HasValue && a.AccessorTenantId.HasValue
                && roles.TryGetValue((a.ActorUserId.Value, a.AccessorTenantId.Value), out var role)
                    ? role == UserRole.Owner ? "Chủ shop" : "Nhân viên"
                    : "Nhân viên cửa hàng",
            _ => null
        };

    // ── Tenant privacy matrix (PV2) ──────────────────────────────────────────

    /// <summary>
    /// Customer-facing categories shown in the matrix — Credential* sub-categories
    /// collapse into <see cref="SharingDataCategory.Credentials"/> (plan D9).
    /// </summary>
    private static readonly SharingDataCategory[] MatrixCategories =
    [
        SharingDataCategory.BasicProfile,
        SharingDataCategory.ContactInfo,
        SharingDataCategory.Preferences,
        SharingDataCategory.Credentials,
        SharingDataCategory.LoyaltySummary,
        SharingDataCategory.VisitHistory
    ];

    public async Task<IReadOnlyList<TenantPrivacyMatrixItemDto>> GetTenantPrivacyMatrixAsync(
        Guid customerId, CancellationToken ct)
    {
        if (customerId == Guid.Empty)
            throw new ArgumentException("CustomerId cannot be empty.", nameof(customerId));

        // PLATFORM-LEVEL: all three sets live under PlatformTenant; constrained by explicit CustomerId.
        var grantRows = await _db.SharingGrants
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(g => g.CustomerId == customerId)
            .ToListAsync(ct);

        var consentScopeIds = await _db.CustomerConsents
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(c => c.CustomerId == customerId && c.ScopeTenantId != null)
            .Select(c => c.ScopeTenantId!.Value)
            .Distinct()
            .ToListAsync(ct);

        var lastAccess = await _db.DataAccessAudits
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(a => a.CustomerId == customerId && a.AccessorTenantId != null)
            .GroupBy(a => a.AccessorTenantId!.Value)
            .Select(g => new { TenantId = g.Key, Last = g.Max(a => a.AccessedAt) })
            .ToDictionaryAsync(x => x.TenantId, x => (DateTime?)x.Last, ct);

        var tenantIds = grantRows.Select(g => g.GrantTenantId)
            .Concat(consentScopeIds)
            .Concat(lastAccess.Keys)
            .Distinct()
            .ToList();

        var names = await ResolveTenantNamesAsync(tenantIds, ct);

        // Global hide flags — read-only load (no row creation on a read path).
        var settings = await _db.CustomerPrivacySettings
            .IgnoreQueryFilters()
            .AsNoTracking()
            .FirstOrDefaultAsync(s => s.CustomerId == customerId, ct);

        var now = DateTime.UtcNow;
        var items = new List<TenantPrivacyMatrixItemDto>(tenantIds.Count);
        foreach (var tenantId in tenantIds)
        {
            var categories = new List<TenantPrivacyCategoryStateDto>(MatrixCategories.Length);
            foreach (var category in MatrixCategories)
            {
                var grants = grantRows
                    .Where(g => g.GrantTenantId == tenantId && g.DataCategory == category)
                    .OrderByDescending(g => g.GrantedAt)
                    .ToList();
                if (settings is not null && settings.IsHiddenForCategory(category))
                {
                    categories.Add(new TenantPrivacyCategoryStateDto(category, "hidden_global", grants.FirstOrDefault()?.Id));
                    continue;
                }
                var active = grants.FirstOrDefault(g => g.IsCurrentlyValid(now));
                categories.Add(active is not null
                    ? new TenantPrivacyCategoryStateDto(category, "granted", active.Id)
                    : new TenantPrivacyCategoryStateDto(category, "no_grant", grants.FirstOrDefault()?.Id));
            }

            names.TryGetValue(tenantId, out var name);
            lastAccess.TryGetValue(tenantId, out var last);
            items.Add(new TenantPrivacyMatrixItemDto(tenantId, name, categories, last));
        }

        return items
            .OrderBy(i => i.TenantName is null ? 1 : 0)
            .ThenBy(i => i.TenantName)
            .ToList();
    }

    // ── Internal workflow ────────────────────────────────────────────────────

    /// <summary>Internal ops list — status/type/overdue filters + paging ([InternalApiKey] callers only).</summary>
    public async Task<PagedResult<PrivacyRequestDto>> ListRequestsForOpsAsync(
        PrivacyRequestStatus? status,
        PrivacyRequestType? type,
        bool overdueOnly,
        int page,
        int pageSize,
        CancellationToken ct)
    {
        if (page < 1) page = 1;
        var size = Math.Clamp(pageSize, 1, MaxHistoryPageSize);

        // PLATFORM-LEVEL: ops listing spans all customers by design ([InternalApiKey] surface).
        var query = _db.PrivacyRequests
            .IgnoreQueryFilters()
            .AsNoTracking()
            .AsQueryable();
        if (status.HasValue) query = query.Where(r => r.Status == status.Value);
        if (type.HasValue) query = query.Where(r => r.Type == type.Value);
        if (overdueOnly)
        {
            var now = DateTime.UtcNow;
            query = query.Where(r =>
                (r.Status == PrivacyRequestStatus.Submitted || r.Status == PrivacyRequestStatus.UnderReview)
                && r.DueAt < now);
        }

        var total = await query.CountAsync(ct);
        var rows = await query
            .OrderBy(r => r.DueAt)
            .Skip((page - 1) * size)
            .Take(size)
            .ToListAsync(ct);

        return new PagedResult<PrivacyRequestDto>(rows.Select(ToDto).ToList(), page, size, total);
    }

    public async Task<PrivacyRequestDto> StartReviewAsync(Guid requestId, Guid actorUserId, CancellationToken ct)
    {
        var request = await LoadRequestOrThrowAsync(requestId, ct);
        request.StartReview(actorUserId, DateTime.UtcNow);
        await _db.SaveChangesAsync(ct);
        return ToDto(request);
    }

    public async Task<PrivacyRequestDto> CompleteAsync(Guid requestId, CompletePrivacyRequestCommand command, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(command);
        var request = await LoadRequestOrThrowAsync(requestId, ct);

        // Idempotent completion (card §6.3.10): a re-complete returns the same final state
        // without re-running any side effects (no duplicate revokes/pseudonymization/audits).
        if (request.Status == PrivacyRequestStatus.Completed)
            return ToDto(request);

        // Validate the open status BEFORE any side effects: sharing/consent revocations
        // save independently, so running them first would mutate grants even when the
        // request is already closed (Rejected/Cancelled) and Complete() then rejects it.
        if (request.Status is not (PrivacyRequestStatus.Submitted or PrivacyRequestStatus.UnderReview))
            throw new InvalidOperationException($"Cannot complete a request in status {request.Status}.");

        var now = DateTime.UtcNow;
        var outcome = command.Outcome;
        string? legalHoldSummary = null;
        DataAccessAction? executionAction = null;

        switch (request.Type)
        {
            case PrivacyRequestType.Erasure:
            {
                var plan = await _planner.PlanAsync(request.CustomerId, ct);
                await RevokeAllSharingGrantsAsync(request.CustomerId, request.Id, ct);
                await RevokeGrantedConsentTuplesAsync(request.CustomerId, request.Id, ct);
                var settings = await GetOrCreateSettingsRowAsync(request.CustomerId, forceProtect: false, ct);
                settings.ApplyMinorProtection(now);
                var customer = await LoadCustomerOrNullAsync(request.CustomerId, ct);
                customer?.DisablePriority();

                if (plan.HasLegalHold)
                {
                    outcome = PrivacyRequestOutcome.PartiallyRestricted;
                    legalHoldSummary = plan.LegalHoldSummary;
                }
                else
                {
                    outcome = PrivacyRequestOutcome.Fulfilled;
                    customer?.ApplyPrivacyErasurePseudonymization();
                }
                executionAction = DataAccessAction.ErasureExecuted;
                break;
            }
            case PrivacyRequestType.Restriction:
            {
                await RevokeAllSharingGrantsAsync(request.CustomerId, request.Id, ct);
                var settings = await GetOrCreateSettingsRowAsync(request.CustomerId, forceProtect: false, ct);
                settings.ApplyMinorProtection(now);
                outcome = PrivacyRequestOutcome.Fulfilled;
                executionAction = DataAccessAction.RestrictionExecuted;
                break;
            }
        }

        request.Complete(outcome, command.ResolutionNotes, legalHoldSummary, now);
        await EnqueueEventAsync(EventTypes.PrivacyRequestCompleted, request, ct);
        // Single transaction: request transition + settings max-hide + customer pseudonym +
        // outbox event commit atomically.
        await _db.SaveChangesAsync(ct);

        if (executionAction.HasValue)
        {
            await _audit.RecordAsync(new DataAccessAuditEntry(
                request.CustomerId,
                DataAccessActorType.SystemAdmin,
                ActorUserId: command.ActorUserId,
                Action: executionAction.Value,
                FieldsAccessed: "sharingGrants,privacySettings,customerIdentifiers",
                Endpoint: $"POST /api/internal/priority/privacy/requests/{requestId}/complete",
                Outcome: outcome == PrivacyRequestOutcome.PartiallyRestricted
                    ? DataAccessOutcome.Partial
                    : DataAccessOutcome.Allowed), ct);
        }

        return ToDto(request);
    }

    public async Task<PrivacyRequestDto> RejectAsync(Guid requestId, string reason, Guid? actorUserId, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        var request = await LoadRequestOrThrowAsync(requestId, ct);
        request.Reject(reason, DateTime.UtcNow);
        await _db.SaveChangesAsync(ct);
        return ToDto(request);
    }

    // ── Internals ────────────────────────────────────────────────────────────

    private async Task<PrivacyRequest> LoadRequestOrThrowAsync(Guid requestId, CancellationToken ct)
    {
        // PLATFORM-LEVEL: internal workflow addresses requests by id (any customer).
        return await _db.PrivacyRequests
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(r => r.Id == requestId, ct)
            ?? throw new KeyNotFoundException($"Privacy request {requestId} not found.");
    }

    private async Task<Customer> LoadCustomerOrThrowAsync(Guid customerId, CancellationToken ct)
        => await LoadCustomerOrNullAsync(customerId, ct)
            ?? throw new KeyNotFoundException($"Customer {customerId} not found.");

    private async Task<Customer?> LoadCustomerOrNullAsync(Guid customerId, CancellationToken ct)
    {
        // PLATFORM-LEVEL: privacy rights apply across tenants — customer lookup ignores the
        // ambient tenant filter and is constrained by explicit CustomerId.
        return await _db.Customers
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(c => c.Id == customerId, ct);
    }

    /// <summary>Load-or-create the one-row-per-customer settings row (unique index guards races).</summary>
    private async Task<CustomerPrivacySetting> GetOrCreateSettingsRowAsync(Guid customerId, bool forceProtect, CancellationToken ct)
    {
        // PLATFORM-LEVEL: settings rows live under PlatformTenant; constrained by explicit CustomerId.
        var settings = await _db.CustomerPrivacySettings
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(s => s.CustomerId == customerId, ct);
        if (settings is not null)
        {
            if (forceProtect && !IsFullyProtected(settings))
            {
                settings.ApplyMinorProtection(DateTime.UtcNow);
                await _db.SaveChangesAsync(ct);
            }
            return settings;
        }

        settings = CustomerPrivacySetting.CreateDefault(customerId, DateTime.UtcNow);
        if (forceProtect) settings.ApplyMinorProtection(DateTime.UtcNow);
        _db.CustomerPrivacySettings.Add(settings);
        try
        {
            await _db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // Unique CustomerId race — reload the winner row.
            if (_db is DbContext efContext)
            {
                foreach (var entry in efContext.ChangeTracker.Entries()
                    .Where(e => e.State == EntityState.Added && e.Entity is CustomerPrivacySetting)
                    .ToList())
                    entry.State = EntityState.Detached;
            }
            settings = await _db.CustomerPrivacySettings
                .IgnoreQueryFilters()
                .FirstOrDefaultAsync(s => s.CustomerId == customerId, ct)
                ?? throw new InvalidOperationException(
                    $"CustomerPrivacySetting unique-index race retry failed for customer {customerId}.");
        }
        return settings;
    }

    private static bool IsFullyProtected(CustomerPrivacySetting s)
        => s.HideBasicProfileFromTenants && s.HideContactInfoFromTenants
            && s.HidePreferencesFromTenants && s.HideCredentialsFromTenants
            && s.HideLoyaltySummaryFromTenants && s.HidePresenceHistoryFromTenants;

    /// <summary>Revokes every currently-active sharing grant via the PR1A service (emits its own outbox events).</summary>
    private async Task RevokeAllSharingGrantsAsync(Guid customerId, Guid requestId, CancellationToken ct)
    {
        var grants = await _sharing.ListForCustomerAsync(customerId, ct);
        foreach (var grant in grants.Where(g => g.Status == SharingGrantStatus.Active))
        {
            // RevokeAsync is idempotent per grant — a re-run skips already-revoked rows.
            await _sharing.RevokeAsync(grant.GrantId, customerId, ct);
        }
    }

    /// <summary>Appends a ledger revoke for every purpose/scope tuple currently Granted (ledger rows are kept).</summary>
    private async Task RevokeGrantedConsentTuplesAsync(Guid customerId, Guid requestId, CancellationToken ct)
    {
        var statuses = await _consents.ListCurrentAsync(customerId, tenantScopeId: null, ct);
        foreach (var tuple in statuses.Where(s => s.Status == "Granted"))
        {
            // Deterministic idempotency key per (request, purpose, scope) — a retried erasure
            // re-run replays the same revoke instead of appending a second ledger row.
            var scopeToken = tuple.ScopeTenantId?.ToString("N") ?? "global";
            await _consents.RevokeAsync(new RevokeConsentCommand(
                customerId,
                ConsentId: null,
                Purpose: tuple.Purpose,
                TenantScopeId: tuple.ScopeTenantId,
                Reason: "privacy-erasure",
                IdempotencyKey: $"erasure-{requestId:N}-{tuple.Purpose}-{scopeToken}"), ct);
        }
    }

    private async Task EnqueueEventAsync(string eventType, PrivacyRequest request, CancellationToken ct)
    {
        var payload = new
        {
            eventId = request.Id,
            requestId = request.Id,
            customerId = request.CustomerId,
            type = request.Type.ToString(),
            status = request.Status.ToString(),
            outcome = request.Outcome.ToString(),
            dueAtUtc = request.DueAt,
            occurredAtUtc = DateTime.UtcNow,
            correlationId = request.CorrelationId
        };

        await _outbox.EnqueueAsync(
            new OutboxEvent(
                new TenantId(PlatformIds.PlatformTenant),
                new ElectronicInvoiceId(Guid.Empty),
                eventType,
                JsonSerializer.Serialize(payload, EventJsonOptions),
                routingKey: null,
                correlationId: request.CorrelationId),
            ct);
    }

    private void DetachFailedAddedEntries()
    {
        if (_db is not DbContext efContext)
            return;

        foreach (var entry in efContext.ChangeTracker.Entries()
            .Where(e => e.State == EntityState.Added
                && (e.Entity is PrivacyRequest || e.Entity is CoreOutboxMessage))
            .ToList())
        {
            entry.State = EntityState.Detached;
        }
    }

    private PrivacyRequestDto ToDto(PrivacyRequest r)
    {
        var now = DateTime.UtcNow;
        var remaining = r.IsOpen ? Math.Max(0, (r.DueAt - now).TotalHours) : 0;
        return new PrivacyRequestDto(
            r.Id, r.CustomerId, r.Type, r.Status, r.Outcome,
            r.RequestedAt, r.DueAt, r.StartedReviewAt, r.CompletedAt, r.CancelledAt,
            r.ResolutionNotes, r.SlaState(now), Math.Round(remaining, 2), r.CustomerNote);
    }

    private static CustomerPrivacySettingDto ToDto(CustomerPrivacySetting s, bool minorRestricted)
        => new(
            s.CustomerId,
            s.HideBasicProfileFromTenants,
            s.HideContactInfoFromTenants,
            s.HidePreferencesFromTenants,
            s.HideCredentialsFromTenants,
            s.HideLoyaltySummaryFromTenants,
            s.HidePresenceHistoryFromTenants,
            minorRestricted,
            s.UpdatedAtUtc);
}
