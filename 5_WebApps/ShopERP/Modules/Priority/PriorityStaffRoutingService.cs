using Microsoft.EntityFrameworkCore;
using VanAn.ShopERP.Infrastructure;
using VanAn.Shared.Domain;
using UserRole = VanAn.Shared.Domain.Aggregates.UserAggregate.UserRole;

namespace VanAn.ShopERP.Modules.Priority;

/// <summary>PR4A §4.1: routing decision — server-side, client không chọn target.</summary>
public sealed record PriorityStaffRouteDecision(Guid StaffUserId, string Reason, bool IsManagerEscalation);

/// <summary>
/// PR4A §4.1 (contract PR2B bổ sung): resolve concierge call target.
/// Level 0: AssignedToStaffUserId của session nếu còn eligible → else staff đang đúng ca
/// (eligible). Level ≥1: Owner eligible (manager escalation per OQ-1 default UserRole.Owner).
/// Không có eligible → null — KHÔNG fallback sang user arbitrary/off-shift.
/// </summary>
public interface IPriorityStaffRoutingService
{
    Task<PriorityStaffRouteDecision?> ResolveConciergeTargetAsync(
        Guid tenantId, Guid prioritySessionId, int escalationLevel, CancellationToken ct = default);
}

public sealed class PriorityStaffRoutingService(
    ShopERPDbContext db,
    IPriorityStaffEligibilityService eligibility) : IPriorityStaffRoutingService
{
    public async Task<PriorityStaffRouteDecision?> ResolveConciergeTargetAsync(
        Guid tenantId, Guid prioritySessionId, int escalationLevel, CancellationToken ct = default)
    {
        if (tenantId == Guid.Empty || prioritySessionId == Guid.Empty || escalationLevel < 0)
            return null;

        var session = await db.PriorityVisitSessions
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(s => s.Id == prioritySessionId && s.TenantId == new TenantId(tenantId))
            .Select(s => new { s.AssignedToStaffUserId })
            .FirstOrDefaultAsync(ct);
        if (session is null)
            return null;

        var eligible = await eligibility.GetEligibleStaffAsync(tenantId, ct);
        if (eligible.Count == 0)
            return null;

        if (escalationLevel >= 1)
        {
            // Manager escalation = Owner on-shift. Deterministic pick (UserId asc).
            var manager = eligible
                .Where(m => m.Role == nameof(UserRole.Owner))
                .OrderBy(m => m.StaffUserId)
                .FirstOrDefault();
            return manager is null
                ? null
                : new PriorityStaffRouteDecision(manager.StaffUserId, "manager_owner", true);
        }

        // Level 0: assigned staff wins khi còn eligible; else first eligible staff.
        if (session.AssignedToStaffUserId is Guid assigned
            && eligible.Any(m => m.StaffUserId == assigned))
        {
            return new PriorityStaffRouteDecision(assigned, "assigned_staff", false);
        }

        var first = eligible.OrderBy(m => m.StaffUserId).First();
        return new PriorityStaffRouteDecision(first.StaffUserId, "on_shift", false);
    }
}
