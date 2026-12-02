using Microsoft.EntityFrameworkCore;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Common;
using VanAn.ShopERP.Infrastructure;

namespace VanAn.ShopERP.Modules.CustomerContext;

public interface IPreferenceLabelService
{
    Task<List<CustomerContextLabelDto>> GetAsync(Guid tenantId, Guid customerId, CancellationToken ct = default);

    /// <summary>Sinh đề xuất (Proposed) từ rule — idempotent, trả số nhãn mới tạo.</summary>
    Task<int> ProposeFromOrdersAsync(Guid tenantId, Guid customerId, CancellationToken ct = default);

    Task<bool> ConfirmAsync(Guid tenantId, Guid labelId, Guid? staffId, CancellationToken ct = default);
    Task<bool> RejectAsync(Guid tenantId, Guid labelId, Guid? staffId, CancellationToken ct = default);
}

/// <summary>
/// CC-W3 (SRS §7.4): nhãn gu 2 tầng. AI/rule chỉ tạo Proposed; nhân viên Confirm/Reject.
/// Hết hạn 6 tháng (INV-10). Tenant-scoped tường minh (INV-02).
/// </summary>
public class PreferenceLabelService(ShopERPDbContext db) : IPreferenceLabelService
{
    private const int OrderSample = 15;
    private static readonly TimeSpan RejectCooldown = TimeSpan.FromDays(180);

    public async Task<List<CustomerContextLabelDto>> GetAsync(
        Guid tenantId, Guid customerId, CancellationToken ct = default)
    {
        if (tenantId == Guid.Empty || customerId == Guid.Empty)
            return new List<CustomerContextLabelDto>();

        var tenant = new TenantId(tenantId);
        var now = DateTime.UtcNow;

        var rows = await db.CustomerPreferenceLabels
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(l => !l.IsDeleted && l.TenantId == tenant && l.CustomerId == customerId
                && l.Status != PreferenceLabelStatus.Rejected
                && (l.ExpiresAt == null || l.ExpiresAt > now))
            .OrderBy(l => l.Kind)
            .ThenByDescending(l => l.ConfirmedAt ?? l.CreatedAt)
            .ToListAsync(ct);

        return rows.Select(Map).ToList();
    }

    public async Task<int> ProposeFromOrdersAsync(
        Guid tenantId, Guid customerId, CancellationToken ct = default)
    {
        if (tenantId == Guid.Empty || customerId == Guid.Empty)
            return 0;

        var tenant = new TenantId(tenantId);

        var orders = await db.Orders
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(o => !o.IsDeleted && o.TenantId == tenant && o.CustomerId == customerId)
            .OrderByDescending(o => o.CreatedAt)
            .Take(OrderSample)
            .Select(o => o.Items.Select(i => i.ItemNoteText))
            .ToListAsync(ct);

        var notes = orders
            .SelectMany(i => i)
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .Select(n => n!)
            .ToList();

        var proposals = PreferenceRuleEngine.Propose(notes, orders.Count);
        if (proposals.Count == 0)
            return 0;

        var existing = await db.CustomerPreferenceLabels
            .IgnoreQueryFilters()
            .Where(l => !l.IsDeleted && l.TenantId == tenant && l.CustomerId == customerId
                && l.Status != PreferenceLabelStatus.Expired)
            .Select(l => new { l.Kind, l.Label, l.Status, l.ConfirmedAt, l.CreatedAt })
            .ToListAsync(ct);

        var created = 0;
        foreach (var p in proposals)
        {
            var same = existing.FirstOrDefault(e => e.Kind == p.Kind && e.Label == p.Label);
            if (same is not null)
            {
                // Rejected trong 6 tháng → không đề xuất lại (FR-PF-6).
                if (same.Status == PreferenceLabelStatus.Rejected
                    && (same.ConfirmedAt ?? same.CreatedAt) > DateTime.UtcNow - RejectCooldown)
                    continue;
                // Đã Proposed/Confirmed → không tạo trùng.
                continue;
            }

            db.CustomerPreferenceLabels.Add(new CustomerPreferenceLabel(
                tenant, customerId, p.Kind, p.Label, p.Evidence, PreferenceProposedBy.Rule));
            created++;
        }

        if (created > 0)
            await db.SaveChangesAsync(ct);

        return created;
    }

    public async Task<bool> ConfirmAsync(
        Guid tenantId, Guid labelId, Guid? staffId, CancellationToken ct = default)
    {
        var label = await FindAsync(tenantId, labelId, ct);
        if (label is null)
            return false;

        label.Confirm(staffId ?? Guid.Empty);
        await db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<bool> RejectAsync(
        Guid tenantId, Guid labelId, Guid? staffId, CancellationToken ct = default)
    {
        var label = await FindAsync(tenantId, labelId, ct);
        if (label is null)
            return false;

        label.Reject(staffId ?? Guid.Empty);
        await db.SaveChangesAsync(ct);
        return true;
    }

    private async Task<CustomerPreferenceLabel?> FindAsync(Guid tenantId, Guid labelId, CancellationToken ct)
    {
        if (tenantId == Guid.Empty || labelId == Guid.Empty)
            return null;

        var tenant = new TenantId(tenantId);
        return await db.CustomerPreferenceLabels
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(l => !l.IsDeleted && l.TenantId == tenant && l.Id == labelId, ct);
    }

    internal static CustomerContextLabelDto Map(CustomerPreferenceLabel l) => new()
    {
        Id = l.Id,
        Kind = l.Kind.ToString(),
        Label = l.Label,
        Value = l.Value,
        Evidence = l.Evidence,
        Status = l.Status.ToString(),
        ProposedBy = l.ProposedBy.ToString(),
        ConfirmedAt = l.ConfirmedAt,
        ExpiresAt = l.ExpiresAt
    };
}
