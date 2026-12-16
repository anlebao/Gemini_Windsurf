using Microsoft.EntityFrameworkCore;
using VanAn.ShopERP.Infrastructure;
using VanAn.Shared.Domain;
using UserRole = VanAn.Shared.Domain.Aggregates.UserAggregate.UserRole;

namespace VanAn.ShopERP.Modules.Priority;

/// <summary>Eligible staff member — on-shift + role trong {Staff, Owner} + active.</summary>
public sealed record EligibleStaffMember(Guid StaffUserId, string DisplayName, string Role);

/// <summary>
/// PR2B (task card §4.3/B6): eligible staff = role Staff hoặc Owner, IsActive,
/// có Shift đang mở (EndTime == null) trong tenant hiện tại. Không Guard/Masterchef/
/// StoreKeeper mặc định. Owner ngoài ca KHÔNG nhận push (AC-07 — đúng ca).
/// </summary>
public interface IPriorityStaffEligibilityService
{
    Task<IReadOnlyList<EligibleStaffMember>> GetEligibleStaffAsync(Guid tenantId, CancellationToken ct);
    Task<bool> IsEligibleAsync(Guid tenantId, Guid staffUserId, CancellationToken ct);
}

public sealed class PriorityStaffEligibilityService(ShopERPDbContext db) : IPriorityStaffEligibilityService
{
    public async Task<IReadOnlyList<EligibleStaffMember>> GetEligibleStaffAsync(Guid tenantId, CancellationToken ct)
    {
        if (tenantId == Guid.Empty)
            return Array.Empty<EligibleStaffMember>();

        var tenant = new TenantId(tenantId);
        // B6: eligible = shift đang mở TRONG tenant này + user active + role Staff/Owner.
        // Không gate u.TenantId == tenant: user tenant A giữ ca ở tenant B vẫn phục vụ B
        // (multi-shop staff). Guard isolation: chỉ shift của tenant B mới đưa vào list B.
        var members = await (
            from s in db.Shifts.IgnoreQueryFilters()
            join u in db.Users.IgnoreQueryFilters() on s.StaffUserId equals u.Id
            where s.TenantId == tenant
               && s.EndTime == null
               && !s.IsDeleted
               && u.IsActive
               && !u.IsDeleted
               && (u.Role == UserRole.Staff || u.Role == UserRole.Owner)
            select new EligibleStaffMember(u.Id, u.DisplayName, u.Role.ToString()))
            .Distinct()
            .ToListAsync(ct);
        return members;
    }

    public async Task<bool> IsEligibleAsync(Guid tenantId, Guid staffUserId, CancellationToken ct)
    {
        if (tenantId == Guid.Empty || staffUserId == Guid.Empty)
            return false;

        var tenant = new TenantId(tenantId);
        return await (
            from s in db.Shifts.IgnoreQueryFilters()
            join u in db.Users.IgnoreQueryFilters() on s.StaffUserId equals u.Id
            where s.TenantId == tenant
               && s.EndTime == null
               && !s.IsDeleted
               && u.Id == staffUserId
               && u.IsActive
               && !u.IsDeleted
               && (u.Role == UserRole.Staff || u.Role == UserRole.Owner)
            select u.Id)
            .AnyAsync(ct);
    }
}
