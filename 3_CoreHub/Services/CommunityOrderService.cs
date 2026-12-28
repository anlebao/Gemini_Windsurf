using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using VanAn.CoreHub.Infrastructure;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Aggregates.TenantAggregate;

namespace VanAn.CoreHub.Services;

/// <summary>
/// CC-S1-T1/T2 (Sprint 1): Community Order Service implementation.
/// Nearby orders (Haversine) + accept (concurrency-safe via DeliveryTask unique constraint).
/// Queries Gateway PG directly (IVanAnDbContext) — cross-tenant (no TenantId filter).
/// </summary>
public class CommunityOrderService(
    IVanAnDbContext dbContext,
    IWalletService walletService,
    ILogger<CommunityOrderService> logger) : ICommunityOrderService
{
    private readonly IVanAnDbContext _dbContext = dbContext;
    private readonly IWalletService _walletService = walletService;
    private readonly ILogger<CommunityOrderService> _logger = logger;

    // COD risk control (G1) — SystemSetting key. Decimal; 0 = gate disabled,
    // missing/unparseable = default 3tr (pattern CommerceModeService settings).
    private const string KeyMaxCodOutstanding = "Community_MaxCodOutstanding";
    private const decimal DefaultMaxCodOutstanding = 3_000_000m;

    // COD risk control (G3) — shipper bond (ký quỹ). RequireShipperBond=false
    // default → rollout không block shipper cũ; BondAmount = mức quỹ tối thiểu.
    private const string KeyRequireShipperBond = "Community_RequireShipperBond";
    private const string KeyShipperBondAmount = "Community_ShipperBondAmount";
    private const decimal DefaultShipperBondAmount = 1_000_000m;

    public async Task<List<NearbyOrderDto>> GetNearbyOrdersAsync(double lat, double lng, int radiusKm, Guid shipperId)
    {
        // Query DELIVERY orders, cross-tenant (IgnoreQueryFilters).
        // Status is a value object (OrderStatusId) — filter by Status.Value in-memory (EF can't translate .Value).
        var orders = await _dbContext.Orders
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(o => o.OrderType == "DELIVERY")
            .ToListAsync();

        // Filter by status in-memory (confirmed/ready only)
        var acceptStatuses = new[] { "confirmed", "ready" };
        var candidates = orders.Where(o => acceptStatuses.Contains(o.Status.Value)).ToList();

        // Exclude orders with active DeliveryTask (Assigned/PickedUp/OutForDelivery)
        var activeStatuses = new[] { DeliveryTaskStatus.Assigned, DeliveryTaskStatus.PickedUp, DeliveryTaskStatus.OutForDelivery };
        var orderIds = candidates.Select(o => o.Id).ToList();
        var assignedOrderIds = (await _dbContext.DeliveryTasks
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(dt => orderIds.Contains(dt.OrderId) && activeStatuses.Contains(dt.Status))
            .Select(dt => dt.OrderId)
            .ToListAsync()).ToHashSet();

        candidates = candidates.Where(o => !assignedOrderIds.Contains(o.Id)).ToList();

        // Load tenants for shop info (cross-tenant)
        var tenantIds = candidates.Select(o => o.TenantId).Distinct().ToList();
        var tenants = await _dbContext.Tenants
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(t => tenantIds.Contains(t.Id))
            .ToListAsync();

        var tenantMap = tenants.ToDictionary(t => t.Id, t => t);

        // Calculate Haversine distance + filter by radius.
        // 2026-09-20 fix: distance is measured from the shipper to the DELIVERY POINT
        // (DeliveryLat/Lng — where the shipper actually has to go), falling back to the
        // shop coordinates for orders without delivery coordinates. Previously it was always
        // measured to the SHOP, so a delivery far from the shop (e.g. 28km) never showed up
        // for shippers standing near the delivery point.
        // radiusKm <= 0 → "không giới hạn khoảng cách" (shipper option, skip distance filter).
        var result = new List<NearbyOrderDto>();
        foreach (var order in candidates)
        {
            if (!tenantMap.TryGetValue(order.TenantId, out var tenant))
                continue;

            var shopLat = tenant.Settings?.Latitude ?? 0;
            var shopLng = tenant.Settings?.Longitude ?? 0;

            var targetLat = order.DeliveryLat ?? shopLat;
            var targetLng = order.DeliveryLng ?? shopLng;
            if (targetLat == 0 && targetLng == 0)
                continue; // no reference point (no shop coords, no delivery coords) — skip

            var distance = CalculateHaversineKm(lat, lng, targetLat, targetLng);
            if (radiusKm > 0 && distance > radiusKm)
                continue;

            result.Add(new NearbyOrderDto
            {
                OrderId = order.Id,
                TenantId = order.TenantId.Value,
                ShopName = tenant.Name ?? "Unknown Shop",
                ShopLat = shopLat,
                ShopLng = shopLng,
                DeliveryAddress = order.DeliveryAddress,
                DeliveryLat = order.DeliveryLat,
                DeliveryLng = order.DeliveryLng,
                TotalAmount = order.TotalAmount,
                Status = order.Status.Value,
                DistanceKm = Math.Round(distance, 2)
            });
        }

        // Sort by distance ascending
        return result.OrderBy(r => r.DistanceKm).ToList();
    }

    public async Task<DeliveryTask?> AcceptOrderAsync(Guid orderId, Guid shipperId)
    {
        // Load order (cross-tenant — IgnoreQueryFilters)
        var order = await _dbContext.Orders
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(o => o.Id == orderId);

        if (order == null)
        {
            _logger.LogWarning("AcceptOrder: Order {OrderId} not found", orderId);
            return null;
        }

        // Check status — only confirmed/ready can be accepted
        var acceptStatuses = new[] { "confirmed", "ready" };
        if (!acceptStatuses.Contains(order.Status.Value))
        {
            _logger.LogWarning("AcceptOrder: Order {OrderId} status {Status} not accept-able", orderId, order.Status.Value);
            return null;
        }

        // Check no active DeliveryTask already exists (concurrency safety)
        var activeStatuses = new[] { DeliveryTaskStatus.Assigned, DeliveryTaskStatus.PickedUp, DeliveryTaskStatus.OutForDelivery };
        var existingTask = await _dbContext.DeliveryTasks
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(dt => dt.OrderId == orderId && activeStatuses.Contains(dt.Status));

        if (existingTask != null)
        {
            _logger.LogWarning("AcceptOrder: Order {OrderId} already has active DeliveryTask {TaskId}", orderId, existingTask.Id);
            return null; // 409 Conflict
        }

        // CC-RC-1 (G1): COD outstanding cap — shipper giữ COD chưa nộp quá ngưỡng
        // thì không được nhận thêm đơn thu hộ tiền.
        // Phân biệt đơn COD: tại thời điểm accept, CodAmount + PaymentMethod đều
        // CHƯA được ghi (chỉ set bởi MarkCodCollected/ConfirmPayment lúc thu tiền).
        // Đơn shipper phải thu hộ tiền tại cửa = PaymentStatus != "Paid" — cùng
        // ngữ nghĩa ConfirmCodAsync ("already paid — no COD to collect"). Đơn
        // prepaid (VIETQR/EXTERNAL → Paid) không bị chặn vì shipper không ôm tiền.
        if (order.PaymentStatus != "Paid")
        {
            var maxCodOutstanding = await GetSettingDecimalAsync(KeyMaxCodOutstanding, DefaultMaxCodOutstanding);
            if (maxCodOutstanding > 0) // 0 = gate disabled
            {
                var pending = await _walletService.GetPendingRemittancesAsync(shipperId);
                var outstanding = pending.Sum(r => r.Amount);
                if (outstanding >= maxCodOutstanding)
                {
                    _logger.LogWarning(
                        "AcceptOrder: Shipper {ShipperId} blocked — outstanding COD {Outstanding} >= cap {Cap}",
                        shipperId, outstanding, maxCodOutstanding);
                    throw new InvalidOperationException(
                        $"Bạn đang giữ {outstanding:N0}đ COD chưa nộp — nộp trước khi nhận đơn mới.");
                }
            }

            // CC-RC (G3): shipper bond — khi RequireShipperBond ON, đơn COD yêu cầu
            // shipper có ký quỹ >= Community_ShipperBondAmount trước khi nhận.
            if (await GetSettingBoolAsync(KeyRequireShipperBond))
            {
                var requiredBond = await GetSettingDecimalAsync(KeyShipperBondAmount, DefaultShipperBondAmount);
                var bondBalance = await _walletService.GetBondBalanceAsync(shipperId);
                if (bondBalance < requiredBond)
                {
                    _logger.LogWarning(
                        "AcceptOrder: Shipper {ShipperId} blocked — bond {Bond} < required {Required}",
                        shipperId, bondBalance, requiredBond);
                    throw new InvalidOperationException(
                        $"Bạn cần ký quỹ COD tối thiểu {requiredBond:N0}đ để nhận đơn thu hộ tiền (hiện có {bondBalance:N0}đ).");
                }
            }
        }

        // Load tenant for shop coordinates
        var tenant = await _dbContext.Tenants
            .IgnoreQueryFilters()
            .AsNoTracking()
            .FirstOrDefaultAsync(t => t.Id == order.TenantId);

        var shopLat = tenant?.Settings?.Latitude ?? 0;
        var shopLng = tenant?.Settings?.Longitude ?? 0;

        // Create DeliveryTask
        var deliveryTask = new DeliveryTask(
            order.TenantId,
            orderId,
            shipperId,
            shopLat,
            shopLng,
            order.DeliveryLat,
            order.DeliveryLng);

        _dbContext.DeliveryTasks.Add(deliveryTask);

        // Set order shipper + delivery location + status → delivering (CC-S1-T0)
        order.AssignShipper(shipperId);
        if (order.DeliveryLat.HasValue && order.DeliveryLng.HasValue)
            order.SetDeliveryLocation(order.DeliveryLat.Value, order.DeliveryLng.Value);
        string prevStatus = order.Status.Value;
        order.UpdateOrderStatus(new OrderStatusId("delivering"));

        // Issue #195 (Q2): shipper accept 是直接改状态路径 — 补写 OrderStatusHistory。
        await _dbContext.OrderStatusHistories.AddAsync(
            new OrderStatusHistory(order.TenantId, order.Id, prevStatus, "delivering", $"shipper:{shipperId}", "shipper_accept"));

        // CC-S3 fix: If conversation already exists (customer chatted before shipper accepted),
        // update ShipperId from placeholder Guid.Empty to the actual shipper.
        var existingConversation = await _dbContext.Conversations
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(c => c.OrderId == orderId);

        if (existingConversation != null && existingConversation.ShipperId == Guid.Empty)
        {
            existingConversation.AssignShipper(shipperId);
            _logger.LogInformation("AcceptOrder: Updated conversation {ConvId} ShipperId → {ShipperId}",
                existingConversation.Id, shipperId);
        }

        await _dbContext.SaveChangesAsync();

        _logger.LogInformation("AcceptOrder: Order {OrderId} accepted by shipper {ShipperId} → DeliveryTask {TaskId}",
            orderId, shipperId, deliveryTask.Id);

        return deliveryTask;
    }

    /// <summary>
    /// COD risk control: đọc SystemSetting (global, cross-tenant) dạng decimal —
    /// cùng mechanism CommerceModeService.GetSettingValueAsync.
    /// </summary>
    private async Task<decimal> GetSettingDecimalAsync(string key, decimal defaultValue)
    {
        var raw = await _dbContext.SystemSettings
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(s => s.Key == key)
            .Select(s => s.Value)
            .FirstOrDefaultAsync();
        return decimal.TryParse(raw, out var value) ? value : defaultValue;
    }

    /// <summary>CC-RC (G3): bool SystemSetting — "true"/"1" (case-insensitive); missing → false.</summary>
    private async Task<bool> GetSettingBoolAsync(string key)
    {
        var raw = await _dbContext.SystemSettings
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(s => s.Key == key)
            .Select(s => s.Value)
            .FirstOrDefaultAsync();
        return string.Equals(raw, "true", StringComparison.OrdinalIgnoreCase) || raw == "1";
    }

    /// <summary>
    /// Haversine formula — calculate distance between two lat/lng points in km.
    /// </summary>
    private static double CalculateHaversineKm(double lat1, double lng1, double lat2, double lng2)
    {
        const double R = 6371; // Earth radius km
        var dLat = (lat2 - lat1) * Math.PI / 180;
        var dLng = (lng2 - lng1) * Math.PI / 180;
        var a = Math.Sin(dLat / 2) * Math.Sin(dLat / 2) +
                Math.Cos(lat1 * Math.PI / 180) * Math.Cos(lat2 * Math.PI / 180) *
                Math.Sin(dLng / 2) * Math.Sin(dLng / 2);
        var c = 2 * Math.Atan2(Math.Sqrt(a), Math.Sqrt(1 - a));
        return R * c;
    }
}
