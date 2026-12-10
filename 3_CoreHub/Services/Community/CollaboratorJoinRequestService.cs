using VanAn.CoreHub.Infrastructure;
using VanAn.CoreHub.Services;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Aggregates.CommunityAggregate;
using VanAn.Shared.Domain.Aggregates.TenantAggregate;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace VanAn.CoreHub.Services.Community;

/// <summary>
/// CE-2.5 (2026-12-09): Self-service collaborator activation — backend only.
/// Customer submit → owner approve → phone OTP verification (already existing service).
/// </summary>
public class CollaboratorJoinRequestService
    (VanAnDbContext dbContext,
     ICommunityAdminService adminService,
     ILogger<CollaboratorJoinRequestService> logger) : ICollaboratorJoinRequestService
{
    private readonly VanAnDbContext _db = dbContext;
    private readonly ICommunityAdminService _admin = adminService;
    private readonly ILogger<CollaboratorJoinRequestService> _log = logger;

    #region Public API (Controller-level)

    /// <summary>
    /// Customer submits a collaborator join intent.
    /// Idempotent: only one active (Draft or Submitted) request per (tenant, customer, role).
    /// </summary>
    public async Task<CollaboratorJoinRequestDto> SubmitAsync(Guid customerId, Guid targetTenantId,
        CommunityRoleType desiredRole, string? note, CancellationToken ct = default)
    {
        // ── 1. Guard: customer exists & is active ──
        var customer = await _db.Customers
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(c => c.Id == customerId && c.IsActive)
            .Select(c => new { c.Id, c.TenantId, c.IsActive })
            .FirstOrDefaultAsync(ct);
        if (customer is null)
            throw new KeyNotFoundException($"Customer {customerId} not found or not active.");

        // ── 2. Guard: target tenant exists & active ──
        var tenant = await _db.Tenants
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(t => t.Id == new TenantId(targetTenantId) && t.Status == TenantStatus.Active)
            .FirstOrDefaultAsync(ct);
        if (tenant is null)
            throw new KeyNotFoundException($"Target tenant {targetTenantId} not found or not active.");

        // ── 3. Guard: IDOR – the customer must belong to this tenant ──
        if (customer.TenantId.Value != targetTenantId)
            throw new UnauthorizedAccessException($"Customer {customerId} does not belong to tenant {targetTenantId}.");

        // ── 4. Guard: duplicate active review (same tenant+customer+role) ──
        var duplicate = await _db.CollaboratorJoinRequests
            .IgnoreQueryFilters()
            .AsNoTracking()
            .AnyAsync(r =>
                r.TenantId == new TenantId(targetTenantId) &&
                r.CustomerId == customerId &&
                r.DesiredRole == desiredRole &&
                (r.Status == CollaboratorJoinRequestStatus.Draft ||
                 r.Status == CollaboratorJoinRequestStatus.Submitted),
            ct);
        if (duplicate)
            throw new InvalidOperationException(
                $"You already have an active join request for {desiredRole} with tenant {targetTenantId}.");

        // ── 5. Create request and submit immediately (v1: single-step, no draft UX) ──
        var request = CollaboratorJoinRequest.Create(
            new TenantId(targetTenantId),
            customerId,
            desiredRole,
            note);
        request.Submit();

        _db.CollaboratorJoinRequests.Add(request);
        await _db.SaveChangesAsync(ct);
        return ToDto(request, tenant.Name);
    }

    /// <summary>
    /// Customer sees their own join requests (all statuses — history view).
    /// </summary>
    public async Task<PagedResult<CollaboratorJoinRequestDto>> MyAsync(Guid customerId,
        int page = 1, int pageSize = 20, CancellationToken ct = default)
    {
        page = Math.Max(page, 1);
        pageSize = Math.Max(pageSize, 1);

        var requests = await _db.CollaboratorJoinRequests
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(r => r.CustomerId == customerId)
            .OrderByDescending(r => r.SubmittedAt ?? r.CreatedAt)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(ct);

        // tenant & customer names lazily fetched in batch
        var tenantIds = requests.Select(r => r.TenantId).Distinct().ToList();
        var customerIds = requests.Select(r => r.CustomerId).Distinct().ToList();
        var tenants = await _db.Tenants
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(t => tenantIds.Contains(t.Id))
            .ToDictionaryAsync(t => t.Id.Value, t => t.Name, ct);
        var customers = await _db.Customers
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(c => customerIds.Contains(c.Id))
            .ToDictionaryAsync(c => c.Id, c => c.FullName, ct);

        var total = requests.Count;

        var items = requests.Select(r =>
        {
            var tenantName = tenants.TryGetValue(r.TenantId.Value, out var tn) ? tn : "Unknown";
            var customerName = customers.TryGetValue(r.CustomerId, out var cn) ? cn : "Unknown";
            return new CollaboratorJoinRequestDto
            {
                Id = r.Id,
                CustomerId = r.CustomerId,
                CustomerFullName = customerName,
                TenantId = r.TenantId,
                TenantFullName = tenantName,
                DesiredRole = r.DesiredRole.ToString(),
                Status = r.Status.ToString(),
                Note = r.Note,
                SubmittedAt = r.SubmittedAt,
                ReviewedAt = r.ReviewedAt,
                RejectionReason = r.RejectionReason
            };
        }).ToList();

        return new PagedResult<CollaboratorJoinRequestDto> { Total = total, Items = items };
    }

    /// <summary>
    /// Owner (Tenant admin) pending join requests for their tenant.
    /// IDOR guard: caller must be Tenant.OwnerCustomerId.
    /// </summary>
    public async Task<PagedResult<OwnerCollaboratorRequestDto>> PendingForTenantAsync(Guid tenantId,
        Guid callerCustomerId, int page = 1, int pageSize = 20, CancellationToken ct = default)
    {
        await EnsureTenantOwnerAsync(tenantId, callerCustomerId, ct);

        page = Math.Max(page, 1);
        pageSize = Math.Max(pageSize, 1);

        var qs = await _db.CollaboratorJoinRequests
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(r => r.TenantId == new TenantId(tenantId) &&
                        (r.Status == CollaboratorJoinRequestStatus.Draft ||
                         r.Status == CollaboratorJoinRequestStatus.Submitted))
            .OrderByDescending(r => r.SubmittedAt ?? r.CreatedAt)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(ct);

        var customerIds = qs.Select(r => r.CustomerId).Distinct().ToList();
        var customers = await _db.Customers
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(c => customerIds.Contains(c.Id))
            .ToDictionaryAsync(c => c.Id, c => c.FullName, ct);

        var total = await _db.CollaboratorJoinRequests
            .IgnoreQueryFilters()
            .AsNoTracking()
            .CountAsync(r => r.TenantId == new TenantId(tenantId) &&
                             (r.Status == CollaboratorJoinRequestStatus.Draft ||
                              r.Status == CollaboratorJoinRequestStatus.Submitted), ct);

        var items = qs.Select(r =>
        {
            var custName = customers.TryGetValue(r.CustomerId, out var cn) ? cn : "Unknown";
            return new OwnerCollaboratorRequestDto
            {
                RequestId = r.Id,
                CustomerId = r.CustomerId,
                CustomerFullName = custName,
                DesiredRole = r.DesiredRole.ToString(),
                Status = r.Status.ToString(),
                Note = r.Note,
                SubmittedAt = r.SubmittedAt ?? DateTime.MinValue,
                TenantId = r.TenantId
            };
        }).ToList();

        return new PagedResult<OwnerCollaboratorRequestDto> { Total = total, Items = items };
    }

    /// <summary>
    /// Owner approves a pending join request.
    /// Transactional: atomic activate role + mark request approved; rollback on failure.
    /// </summary>
    public async Task<OwnerCollaboratorRequestDto> ApproveAsync(Guid requestId, Guid callerCustomerId,
        bool bypassEligibility = false, CancellationToken ct = default)
    {
        // ── 1. Locate request (tracked — status transition must persist) ──
        var request = await _db.CollaboratorJoinRequests
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(r => r.Id == requestId, ct);
        if (request is null)
            throw new KeyNotFoundException($"Join request {requestId} not found.");

        // ── 2. IDOR / ownership guard — caller must own the request's tenant ──
        await EnsureTenantOwnerAsync(request.TenantId.Value, callerCustomerId, ct);

        // ── 3. Must be Submitted ──
        if (request.Status != CollaboratorJoinRequestStatus.Submitted)
            throw new InvalidOperationException(
                $"Cannot approve join request in status {request.Status}. Only Submitted requests can be approved.");

        // ── 4. Executes the side-effect (activate CommunityRole) then mark approved ──
        // ExecuteAtomicAsync: Gateway PG runs NpgsqlRetryingExecutionStrategy which rejects
        // user-initiated transactions outside CreateExecutionStrategy (RV 2026-12-10).
        await _db.ExecuteAtomicAsync(async () =>
        {
            await using var tx = await _db.Database.BeginTransactionAsync(ct);
            try
            {
                // Activate the community role (reuses existing service logic)
                await _admin.ActivateRoleForTenantAsync(
                    request.TenantId.Value,
                    request.CustomerId,
                    request.DesiredRole,
                    callerCustomerId,
                    bypassEligibility);

                // Mark request as approved
                request.Approve(callerCustomerId);

                await _db.SaveChangesAsync(ct);
                await tx.CommitAsync(ct);
            }
            catch
            {
                await tx.RollbackAsync(ct);
                throw;
            }
        });

        // ── 5. Return enriched DTO ──
        var cust = await _db.Customers
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(c => c.Id == request.CustomerId)
            .Select(c => new { c.FullName })
            .FirstOrDefaultAsync(ct) ?? new { FullName = "Unknown" };

        return new OwnerCollaboratorRequestDto
        {
            RequestId = request.Id,
            CustomerId = request.CustomerId,
            CustomerFullName = cust.FullName,
            DesiredRole = request.DesiredRole.ToString(),
            Status = request.Status.ToString(),
            Note = request.Note,
            SubmittedAt = request.SubmittedAt ?? DateTime.MinValue,
            TenantId = request.TenantId.Value
        };
    }

    /// <summary>
    /// Owner rejects a pending join request.
    /// </summary>
    public async Task<OwnerCollaboratorRequestDto> RejectAsync(Guid requestId, Guid callerCustomerId,
        string reason, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(reason))
            throw new ArgumentException("Rejection reason is required.", nameof(reason));

        var request = await _db.CollaboratorJoinRequests
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(r => r.Id == requestId, ct);
        if (request is null)
            throw new KeyNotFoundException($"Join request {requestId} not found.");

        await EnsureTenantOwnerAsync(request.TenantId.Value, callerCustomerId, ct);

        if (request.Status != CollaboratorJoinRequestStatus.Submitted)
            throw new InvalidOperationException(
                $"Cannot reject join request in status {request.Status}. Only Submitted requests can be rejected.");

        await _db.ExecuteAtomicAsync(async () =>
        {
            await using var tx = await _db.Database.BeginTransactionAsync(ct);
            try
            {
                request.Reject(callerCustomerId, reason);
                await _db.SaveChangesAsync(ct);
                await tx.CommitAsync(ct);
            }
            catch
            {
                await tx.RollbackAsync(ct);
                throw;
            }
        });

        var cust = await _db.Customers
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(c => c.Id == request.CustomerId)
            .Select(c => new { c.FullName })
            .FirstOrDefaultAsync(ct) ?? new { FullName = "Unknown" };

        return new OwnerCollaboratorRequestDto
        {
            RequestId = request.Id,
            CustomerId = request.CustomerId,
            CustomerFullName = cust.FullName,
            DesiredRole = request.DesiredRole.ToString(),
            Status = request.Status.ToString(),
            Note = request.Note,
            SubmittedAt = request.SubmittedAt ?? DateTime.MinValue,
            TenantId = request.TenantId.Value
        };
    }

    #endregion

    #region Private helpers

    /// <summary>
    /// IDOR guard: throws UnauthorizedAccessException unless callerCustomerId
    /// is the OwnerCustomerId of the given tenant.
    /// </summary>
    private async Task EnsureTenantOwnerAsync(Guid tenantId, Guid callerCustomerId, CancellationToken ct)
    {
        var isOwner = await _db.Tenants
            .IgnoreQueryFilters()
            .AsNoTracking()
            .AnyAsync(t => t.Id == new TenantId(tenantId) && t.OwnerCustomerId == callerCustomerId, ct);
        if (!isOwner)
            throw new UnauthorizedAccessException("You are not the owner of this tenant.");
    }

    #endregion

    #region DTO helpers

    private static CollaboratorJoinRequestDto ToDto(CollaboratorJoinRequest req, string tenantName) =>
        new()
        {
            Id = req.Id,
            CustomerId = req.CustomerId,
            CustomerFullName = "Loading…", // populated in MyAsync post-processing
            TenantFullName = tenantName,
            DesiredRole = req.DesiredRole.ToString(),
            Status = req.Status.ToString(),
            Note = req.Note,
            SubmittedAt = req.SubmittedAt,
            ReviewedAt = req.ReviewedAt,
            RejectionReason = req.RejectionReason
        };

    #endregion
}

/// <summary>DTO for customer self‑view of their join request.</summary>
public class CollaboratorJoinRequestDto
{
    public Guid Id { get; set; }
    public Guid CustomerId { get; set; }
    public string CustomerFullName { get; set; } = string.Empty;
    public Guid TenantId { get; set; }
    public string TenantFullName { get; set; } = string.Empty;
    public string DesiredRole { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public string? Note { get; set; }
    public DateTime? SubmittedAt { get; set; }
    public DateTime? ReviewedAt { get; set; }
    public string? RejectionReason { get; set; }
}

/// <summary>DTO for owner pending‑request list view.</summary>
public class OwnerCollaboratorRequestDto
{
    public Guid RequestId { get; set; }
    public Guid CustomerId { get; set; }
    public string CustomerFullName { get; set; } = string.Empty;
    public string DesiredRole { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public string? Note { get; set; }
    public DateTime SubmittedAt { get; set; }
    public Guid TenantId { get; set; }
}

/// <summary>Service contract shared with API layer.</summary>
public interface ICollaboratorJoinRequestService
{
    Task<CollaboratorJoinRequestDto> SubmitAsync(Guid customerId, Guid targetTenantId,
        CommunityRoleType desiredRole, string? note, CancellationToken ct = default);

    Task<PagedResult<CollaboratorJoinRequestDto>> MyAsync(Guid customerId,
        int page = 1, int pageSize = 20, CancellationToken ct = default);

    Task<PagedResult<OwnerCollaboratorRequestDto>> PendingForTenantAsync(Guid tenantId,
        Guid callerCustomerId, int page = 1, int pageSize = 20, CancellationToken ct = default);

    Task<OwnerCollaboratorRequestDto> ApproveAsync(Guid requestId, Guid callerCustomerId,
        bool bypassEligibility = false, CancellationToken ct = default);

    Task<OwnerCollaboratorRequestDto> RejectAsync(Guid requestId, Guid callerCustomerId,
        string reason, CancellationToken ct = default);
}