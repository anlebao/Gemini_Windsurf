using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Common;
using VanAn.ShopERP.Infrastructure;

namespace VanAn.ShopERP.Services;

/// <summary>
/// VS2 (venue-slots): registry bàn/phòng/ghế + status board — ShopERP SQLite-only (D1).
///
/// Invariants:
/// - Code unique per tenant trong các row chưa soft-delete (filtered unique index + friendly pre-check)
/// - Trạng thái DERIVE từ Orders.SlotCode (free-form, VS1 D1) — không lifecycle hook, không stale state
/// - SlotCode không match registry vẫn hiện nhóm "Chưa gán slot" — không drop (D1)
/// - Multi-tenant: SQLite per-tenant file, mọi query vẫn filter TenantId explicit (defense-in-depth)
/// </summary>
public interface IVenueSlotService
{
    Task<List<VenueSlot>> ListAsync(bool includeInactive = false, CancellationToken ct = default);
    Task<VenueSlot?> GetAsync(Guid slotId, CancellationToken ct = default);
    Task<VenueSlot> CreateAsync(string code, string? label = null,
        VenueSlotTier tier = VenueSlotTier.Normal, int sortOrder = 0, CancellationToken ct = default);
    Task<VenueSlot> UpdateAsync(Guid slotId, string? label, VenueSlotTier tier, int sortOrder,
        CancellationToken ct = default);
    Task<VenueSlot> SetActiveAsync(Guid slotId, bool isActive, CancellationToken ct = default);
    Task<VenueSlotBoardResult> GetStatusBoardAsync(CancellationToken ct = default);
    /// <summary>Map SlotCode → Label để kitchen badge hiển thị tên slot; fail-open = SlotCode.</summary>
    Task<Dictionary<string, string>> GetLabelMapAsync(CancellationToken ct = default);
}

public record VenueSlotStatusDto(
    VenueSlot Slot,
    bool IsOccupied,
    int OpenOrderCount,
    decimal OpenOrderTotal,
    bool HasUnpaidOrder,
    DateTime? OldestOpenOrderAt);

public record VenueSlotBoardResult(
    IReadOnlyList<VenueSlotStatusDto> Slots,
    /// <summary>Đơn mở có SlotCode không match slot nào (free-text / chưa đăng ký).</summary>
    IReadOnlyList<UnassignedSlotGroup> Unassigned);

public record UnassignedSlotGroup(string SlotCode, int OpenOrderCount, decimal OpenOrderTotal, bool HasUnpaidOrder);

public class VenueSlotService(ShopERPDbContext db, ITenantProvider tenant, ILogger<VenueSlotService> logger) : IVenueSlotService
{
    private TenantId CurrentTenant => new(tenant.TenantId);

    public async Task<List<VenueSlot>> ListAsync(bool includeInactive = false, CancellationToken ct = default)
        => await db.VenueSlots
            .Where(s => s.TenantId == CurrentTenant && (includeInactive || s.IsActive))
            .OrderBy(s => s.SortOrder)
            .ThenBy(s => s.Code)
            .ToListAsync(ct);

    public async Task<VenueSlot?> GetAsync(Guid slotId, CancellationToken ct = default)
        => await db.VenueSlots
            .FirstOrDefaultAsync(s => s.Id == slotId && s.TenantId == CurrentTenant, ct);

    public async Task<VenueSlot> CreateAsync(string code, string? label = null,
        VenueSlotTier tier = VenueSlotTier.Normal, int sortOrder = 0, CancellationToken ct = default)
    {
        var tenantId = CurrentTenant;
        var slot = VenueSlot.Create(tenantId, code, label, tier, sortOrder);

        // Friendly pre-check; unique filtered index vẫn là source of truth cho race.
        var exists = await db.VenueSlots
            .AnyAsync(s => s.TenantId == tenantId && s.Code == slot.Code, ct);
        if (exists)
            throw new InvalidOperationException($"Mã \"{slot.Code}\" đã tồn tại.");

        db.VenueSlots.Add(slot);
        await db.SaveChangesAsync(ct);
        return slot;
    }

    public async Task<VenueSlot> UpdateAsync(Guid slotId, string? label, VenueSlotTier tier,
        int sortOrder, CancellationToken ct = default)
    {
        var slot = await RequireAsync(slotId, ct);
        slot.Update(label, tier, sortOrder);
        await db.SaveChangesAsync(ct);
        return slot;
    }

    public async Task<VenueSlot> SetActiveAsync(Guid slotId, bool isActive, CancellationToken ct = default)
    {
        var slot = await RequireAsync(slotId, ct);
        slot.SetActive(isActive);
        await db.SaveChangesAsync(ct);
        logger.LogInformation("VenueSlot {SlotId} ({Code}) → IsActive={IsActive}", slot.Id, slot.Code, isActive);
        return slot;
    }

    private async Task<VenueSlot> RequireAsync(Guid slotId, CancellationToken ct)
        => await db.VenueSlots.FirstOrDefaultAsync(s => s.Id == slotId && s.TenantId == CurrentTenant, ct)
           ?? throw new KeyNotFoundException($"Slot {slotId} không tồn tại.");

    public async Task<VenueSlotBoardResult> GetStatusBoardAsync(CancellationToken ct = default)
    {
        var tenantId = CurrentTenant;

        // Open = đơn chưa đóng (Completed/Cancelled). Status là OrderStatusId VO → string.
        var openOrders = await db.Orders.AsNoTracking()
            .Where(o => o.TenantId == tenantId && o.SlotCode != null
                        && o.Status != OrderStatusId.Completed && o.Status != OrderStatusId.Cancelled)
            .Select(o => new { o.SlotCode, o.TotalPrice, o.PaymentStatus, o.CreatedAt })
            .ToListAsync(ct);

        var byCode = openOrders
            .GroupBy(o => o.SlotCode!)
            .ToDictionary(g => g.Key, g => new
            {
                Count = g.Count(),
                Total = g.Sum(o => o.TotalPrice),
                Unpaid = g.Any(o => o.PaymentStatus != "Paid"),
                Oldest = g.Min(o => o.CreatedAt)
            }, StringComparer.OrdinalIgnoreCase);

        var slots = await ListAsync(includeInactive: false, ct);
        var slotDtos = slots.Select(s =>
        {
            var found = byCode.TryGetValue(s.Code, out var agg);
            return new VenueSlotStatusDto(s, found, found ? agg!.Count : 0,
                found ? agg!.Total : 0m, found && agg!.Unpaid, found ? agg!.Oldest : null);
        }).ToList();

        var knownCodes = new HashSet<string>(slots.Select(s => s.Code), StringComparer.OrdinalIgnoreCase);
        var unassigned = openOrders
            .Where(o => !knownCodes.Contains(o.SlotCode!))
            .GroupBy(o => o.SlotCode!)
            .Select(g => new UnassignedSlotGroup(g.Key, g.Count(), g.Sum(o => o.TotalPrice),
                g.Any(o => o.PaymentStatus != "Paid")))
            .OrderBy(g => g.SlotCode)
            .ToList();

        return new VenueSlotBoardResult(slotDtos, unassigned);
    }

    public async Task<Dictionary<string, string>> GetLabelMapAsync(CancellationToken ct = default)
        => await db.VenueSlots.AsNoTracking()
            .Where(s => s.TenantId == CurrentTenant && s.IsActive)
            .ToDictionaryAsync(s => s.Code, s => s.Label ?? s.Code,
                StringComparer.OrdinalIgnoreCase, ct);
}
