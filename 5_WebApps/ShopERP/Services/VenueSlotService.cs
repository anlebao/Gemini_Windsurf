using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using System.Text.Json;
using VanAn.CoreHub.Infrastructure.Messaging;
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
    /// <summary>VS4: tạo nhanh loạt slot ban đầu — "ensure N tồn tại": code {prefix}{i}
    /// cho i = 1..count, bỏ qua mã đã có (kể cả inactive). Trả số slot mới tạo.
    /// Prefix mặc định B (thường) / V (VIP); owner chỉnh tay sau.</summary>
    Task<int> SeedSlotsAsync(int normalCount, int vipCount,
        string normalPrefix = "B", string vipPrefix = "V", CancellationToken ct = default);
    Task<VenueSlotBoardResult> GetStatusBoardAsync(CancellationToken ct = default);
    /// <summary>Map SlotCode → Label để kitchen badge hiển thị tên slot; fail-open = SlotCode.</summary>
    Task<Dictionary<string, string>> GetLabelMapAsync(CancellationToken ct = default);

    // --- VS3: đổi bàn (order kéo theo slot) ---
    /// <summary>Các đơn đang mở của một slot — board expand panel.</summary>
    Task<List<VenueSlotOrderDto>> GetSlotOrdersAsync(string slotCode, CancellationToken ct = default);
    /// <summary>Chuyển TẤT CẢ đơn đang mở từ slot này sang slot khác (khách đổi bàn
    /// kéo theo order). Trả số đơn đã chuyển. Đơn completed/cancelled giữ nguyên
    /// (lịch sử). Mỗi đơn enqueue 1 OrderSlotChanged → PG sync (D-VS3).</summary>
    Task<int> MoveSlotOrdersAsync(string fromCode, string toCode, CancellationToken ct = default);
    /// <summary>Chuyển 1 đơn đang mở sang slot khác (đơn nhầm bàn).</summary>
    Task MoveOrderAsync(Guid orderId, string toCode, CancellationToken ct = default);
}

/// <summary>Đơn mở gắn slot — board panel đổi bàn (VS3).</summary>
public record VenueSlotOrderDto(Guid Id, decimal TotalPrice, string? PaymentStatus, DateTime CreatedAt);

public record VenueSlotStatusDto(
    VenueSlot Slot,
    bool IsOccupied,
    int OpenOrderCount,
    decimal OpenOrderTotal,
    bool HasUnpaidOrder,
    DateTime? OldestOpenOrderAt,
    /// <summary>VS4: mọi đơn mở đều còn "pending" (đặt trước/QR chưa xác nhận) — filter Đặt trước.</summary>
    bool HasOnlyPendingOrders);

public record VenueSlotBoardResult(
    IReadOnlyList<VenueSlotStatusDto> Slots,
    /// <summary>Đơn mở có SlotCode không match slot nào (free-text / chưa đăng ký).</summary>
    IReadOnlyList<UnassignedSlotGroup> Unassigned);

public record UnassignedSlotGroup(string SlotCode, int OpenOrderCount, decimal OpenOrderTotal, bool HasUnpaidOrder);

public class VenueSlotService(
    ShopERPDbContext db,
    ITenantProvider tenant,
    ILogger<VenueSlotService> logger,
    IOutboxRepository? outbox = null) : IVenueSlotService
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
            .Select(o => new { o.SlotCode, o.TotalPrice, o.PaymentStatus, o.CreatedAt, o.Status })
            .ToListAsync(ct);

        var byCode = openOrders
            .GroupBy(o => o.SlotCode!)
            .ToDictionary(g => g.Key, g => new
            {
                Count = g.Count(),
                Total = g.Sum(o => o.TotalPrice),
                Unpaid = g.Any(o => o.PaymentStatus != "Paid"),
                Oldest = g.Min(o => o.CreatedAt),
                PendingOnly = g.All(o => o.Status == OrderStatusId.Pending)
            }, StringComparer.OrdinalIgnoreCase);

        var slots = await ListAsync(includeInactive: false, ct);
        var slotDtos = slots.Select(s =>
        {
            var found = byCode.TryGetValue(s.Code, out var agg);
            return new VenueSlotStatusDto(s, found, found ? agg!.Count : 0,
                found ? agg!.Total : 0m, found && agg!.Unpaid, found ? agg!.Oldest : null,
                found && agg!.PendingOnly);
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

    // ==================== VS4: AUTO-SEED ====================

    public async Task<int> SeedSlotsAsync(int normalCount, int vipCount,
        string normalPrefix = "B", string vipPrefix = "V", CancellationToken ct = default)
    {
        if (normalCount < 0 || vipCount < 0)
            throw new ArgumentException("Số lượng slot phải >= 0.");
        var tenantId = CurrentTenant;
        var existingCodes = await db.VenueSlots
            .Where(s => s.TenantId == tenantId)
            .Select(s => s.Code)
            .ToListAsync(ct);
        var existing = new HashSet<string>(existingCodes, StringComparer.OrdinalIgnoreCase);

        var created = 0;
        async Task AddRangeAsync(int count, string prefix, VenueSlotTier tier, int sortBase)
        {
            for (var i = 1; i <= count; i++)
            {
                var code = $"{prefix.Trim().ToUpperInvariant()}{i}";
                if (!existing.Add(code)) continue; // đã có (kể cả inactive) — bỏ qua
                db.VenueSlots.Add(VenueSlot.Create(tenantId, code, null, tier, sortBase + i));
                created++;
            }
        }
        // SortOrder: VIP sau block thường (sortBase 1000) để board nhóm tự nhiên.
        await AddRangeAsync(normalCount, normalPrefix, VenueSlotTier.Normal, 0);
        await AddRangeAsync(vipCount, vipPrefix, VenueSlotTier.VIP, 1000);

        if (created > 0) await db.SaveChangesAsync(ct);
        logger.LogInformation("VenueSlot seed: {Created} slot mới (tenant {TenantId})", created, tenantId.Value);
        return created;
    }

    // ==================== VS3: ĐỔI BÀN ====================

    public async Task<List<VenueSlotOrderDto>> GetSlotOrdersAsync(string slotCode, CancellationToken ct = default)
        => await db.Orders.AsNoTracking()
            .Where(o => o.TenantId == CurrentTenant && o.SlotCode == slotCode
                        && o.Status != OrderStatusId.Completed && o.Status != OrderStatusId.Cancelled)
            .OrderBy(o => o.CreatedAt)
            .Select(o => new VenueSlotOrderDto(o.Id, o.TotalPrice, o.PaymentStatus, o.CreatedAt))
            .ToListAsync(ct);

    public async Task<int> MoveSlotOrdersAsync(string fromCode, string toCode, CancellationToken ct = default)
    {
        var target = NormalizeTargetCode(toCode);
        var source = fromCode?.Trim().ToUpperInvariant();
        if (string.IsNullOrEmpty(source) || string.Equals(source, target, StringComparison.Ordinal))
            return 0;

        var tenantId = CurrentTenant;
        // Đơn mở của slot — load về để gọi domain mutator (normalize + audit),
        // không ExecuteUpdate bypass domain. Số đơn mở/slot nhỏ → load là đủ.
        var openOrders = await db.Orders
            .Where(o => o.TenantId == tenantId && o.SlotCode == source
                        && o.Status != OrderStatusId.Completed && o.Status != OrderStatusId.Cancelled)
            .ToListAsync(ct);
        if (openOrders.Count == 0) return 0;

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        foreach (var order in openOrders)
        {
            order.SetSlotCode(target);
            await EnqueueSlotChangedAsync(order, source, target, ct);
        }
        await db.SaveChangesAsync(ct); // orders + outbox events cùng transaction
        await tx.CommitAsync(ct);

        logger.LogInformation("VenueSlot move: {Count} đơn {From} → {To} (tenant {TenantId})",
            openOrders.Count, source, target, tenantId.Value);
        return openOrders.Count;
    }

    public async Task MoveOrderAsync(Guid orderId, string toCode, CancellationToken ct = default)
    {
        var target = NormalizeTargetCode(toCode);
        var order = await db.Orders
            .FirstOrDefaultAsync(o => o.Id == orderId && o.TenantId == CurrentTenant, ct)
            ?? throw new KeyNotFoundException($"Đơn {orderId} không tồn tại.");
        if (order.Status == OrderStatusId.Completed || order.Status == OrderStatusId.Cancelled)
            throw new InvalidOperationException("Đơn đã đóng (completed/cancelled) — không đổi chỗ được.");
        if (string.Equals(order.SlotCode, target, StringComparison.Ordinal)) return;

        var fromCode = order.SlotCode;
        order.SetSlotCode(target);
        await EnqueueSlotChangedAsync(order, fromCode, target, ct);
        await db.SaveChangesAsync(ct);
        logger.LogInformation("VenueSlot move: đơn {OrderId} {From} → {To}", orderId, fromCode ?? "∅", target);
    }

    private static string NormalizeTargetCode(string? code)
    {
        if (string.IsNullOrWhiteSpace(code))
            throw new ArgumentException("Mã chỗ ngồi đích là bắt buộc.", nameof(code));
        var normalized = code.Trim().ToUpperInvariant();
        if (normalized.Length > 32)
            throw new ArgumentException("Mã chỗ ngồi đích quá dài (max 32).", nameof(code));
        return normalized;
    }

    /// <summary>
    /// VS3: enqueue OrderSlotChanged → NatsSyncWorker publish "vanan.shoperp.order.slot.changed"
    /// → Gateway DataSyncSubscriber cập nhật SlotCode trên PG (giữ replica PG đúng).
    /// Pattern giống OrderWorkflowService.EnqueueOrderStatusChangedEventAsync.
    /// </summary>
    private async Task EnqueueSlotChangedAsync(Order order, string? fromCode, string toCode, CancellationToken ct)
    {
        if (outbox == null)
        {
            logger.LogWarning("OutboxRepository not available — OrderSlotChanged for order {OrderId} not persisted (PG sẽ drift)",
                order.Id);
            return;
        }
        var payload = new
        {
            orderId = order.Id,
            tenantId = order.TenantId.Value,
            slotCode = toCode,
            fromSlotCode = fromCode,
            timestamp = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ")
        };
        await outbox.EnqueueAsync(new OutboxEvent(
            order.TenantId,
            new ElectronicInvoiceId(Guid.Empty),
            "OrderSlotChanged",
            JsonSerializer.Serialize(payload),
            correlationId: order.Id), ct);
    }
}
