using Microsoft.EntityFrameworkCore;
using VanAn.ShopERP.Infrastructure;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Common;

namespace VanAn.ShopERP.Modules.Priority;

/// <summary>
/// PR-D (VIP ops flow): owner gán/gỡ nhân viên phục vụ VIP — phân luồng cứng.
/// SQLite-only per-tenant (edge-owned như VenueSlot); idempotent — gán lại người
/// đã có assignment active là no-op; soft-delete khi gỡ (audit trail giữ ai gán).
/// </summary>
public interface IVipStaffAssignmentService
{
    Task<IReadOnlySet<Guid>> GetVipStaffIdsAsync(Guid tenantId, CancellationToken ct);
    Task<bool> AssignAsync(Guid tenantId, Guid staffUserId, Guid assignedByUserId, CancellationToken ct);
    Task<bool> UnassignAsync(Guid tenantId, Guid staffUserId, CancellationToken ct);
}

public sealed class VipStaffAssignmentService(ShopERPDbContext db) : IVipStaffAssignmentService
{
    public async Task<IReadOnlySet<Guid>> GetVipStaffIdsAsync(Guid tenantId, CancellationToken ct)
    {
        if (tenantId == Guid.Empty) return new HashSet<Guid>();
        var tenant = new TenantId(tenantId);
        var ids = await db.VipStaffAssignments.IgnoreQueryFilters()
            .Where(v => v.TenantId == tenant && !v.IsDeleted)
            .Select(v => v.StaffUserId)
            .ToListAsync(ct);
        return ids.ToHashSet();
    }

    /// <summary>Idempotent: đã có active → false (no-op); soft-deleted cũ → revive thay vì
    /// insert trùng unique index (IsDeleted=0 filter).</summary>
    public async Task<bool> AssignAsync(Guid tenantId, Guid staffUserId, Guid assignedByUserId, CancellationToken ct)
    {
        if (tenantId == Guid.Empty || staffUserId == Guid.Empty || assignedByUserId == Guid.Empty)
            return false;
        var tenant = new TenantId(tenantId);

        var existing = await db.VipStaffAssignments.IgnoreQueryFilters()
            .FirstOrDefaultAsync(v => v.TenantId == tenant && v.StaffUserId == staffUserId, ct);
        if (existing is not null)
        {
            if (!existing.IsDeleted)
                return false; // đã active — no-op
            existing.Restore(); // revive — unique index (IsDeleted=0) không cho row mới
            db.VipStaffAssignments.Update(existing);
            await db.SaveChangesAsync(ct);
            return true;
        }

        db.VipStaffAssignments.Add(VipStaffAssignment.Create(tenant, staffUserId, assignedByUserId));
        await db.SaveChangesAsync(ct);
        return true;
    }

    /// <summary>Soft-delete — giữ audit ai đã gán. Không có row → false.</summary>
    public async Task<bool> UnassignAsync(Guid tenantId, Guid staffUserId, CancellationToken ct)
    {
        if (tenantId == Guid.Empty || staffUserId == Guid.Empty) return false;
        var tenant = new TenantId(tenantId);
        var existing = await db.VipStaffAssignments.IgnoreQueryFilters()
            .FirstOrDefaultAsync(v => v.TenantId == tenant && v.StaffUserId == staffUserId && !v.IsDeleted, ct);
        if (existing is null) return false;
        existing.SoftDelete();
        db.VipStaffAssignments.Update(existing);
        await db.SaveChangesAsync(ct);
        return true;
    }
}
