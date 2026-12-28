using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using VanAn.CoreHub.Infrastructure;
using VanAn.Shared.Domain;

namespace VanAn.CoreHub.Services.Adapters;

/// <summary>
/// Comms matrix card #2 (2026-12-29): authorizer for <see cref="RealtimeSubjectType.Salesman"/>.
///
/// SubjectId is the <see cref="SalesReferral"/> id — the referral is the anchor, so access can be
/// decided before any conversation exists (authorize-first, same as Order — no create-first path
/// needed unlike Shop).
///
/// Access:
///   - the salesman of the referral (<see cref="SalesReferral.SalesmanId"/>), or
///   - the referred customer (<see cref="SalesReferral.ReferredCustomerId"/>), or
///   - staff of the referral's tenant (tenant-aware overload, same pattern as card #1 staff join).
///
/// Spam-mitigation (product decision 2026-12-29): a referral only becomes a comms channel once a
/// customer was actually referred — <see cref="SalesReferral.ReferredCustomerId"/> is set by
/// <see cref="SalesReferral.AttachToOrder"/> when an attributed order exists. A referral without a
/// referred customer has no counterpart to message → denied (staff excepted — they moderate).
/// </summary>
public class SalesmanRealtimeAuthorizer(
    IVanAnDbContext dbContext,
    ILogger<SalesmanRealtimeAuthorizer> logger) : IRealtimeParticipantAuthorizer
{
    private readonly IVanAnDbContext _dbContext = dbContext;
    private readonly ILogger<SalesmanRealtimeAuthorizer> _logger = logger;

    public Task<bool> CanAccessAsync(RealtimeSubjectType subjectType, Guid subjectId, Guid userId, CancellationToken ct = default)
        => CanAccessAsync(subjectType, subjectId, userId, tenantId: null, ct);

    public async Task<bool> CanAccessAsync(
        RealtimeSubjectType subjectType, Guid subjectId, Guid userId, Guid? tenantId, CancellationToken ct = default)
    {
        if (userId == Guid.Empty || subjectId == Guid.Empty)
            return false;

        // SubjectId for a Salesman subject is the SalesReferral id.
        var referral = await _dbContext.SalesReferrals
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(r => r.Id == subjectId)
            .Select(r => new { r.TenantId, r.SalesmanId, r.ReferredCustomerId })
            .FirstOrDefaultAsync(ct);

        if (referral == null)
        {
            _logger.LogDebug("SalesmanRealtimeAuthorizer: denied user {UserId} — referral {ReferralId} not found", userId, subjectId);
            return false;
        }

        // Staff của tenant chủ referral — cùng pattern card #1 (shop giám sát thread của mình).
        if (tenantId.HasValue && tenantId.Value != Guid.Empty && tenantId.Value == referral.TenantId.Value)
            return true;

        // Spam-gate: referral chưa gắn khách (chưa có đơn qua link) → chưa có bên kia để nhắn.
        if (referral.ReferredCustomerId is not { } customerId || customerId == Guid.Empty)
        {
            _logger.LogDebug("SalesmanRealtimeAuthorizer: denied user {UserId} — referral {ReferralId} has no referred customer", userId, subjectId);
            return false;
        }

        var isParty = userId == referral.SalesmanId || userId == customerId;
        if (!isParty)
            _logger.LogDebug("SalesmanRealtimeAuthorizer: denied user {UserId} for referral {ReferralId}", userId, subjectId);

        return isParty;
    }
}
