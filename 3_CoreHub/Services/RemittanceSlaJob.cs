using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using VanAn.CoreHub.Infrastructure;
using VanAn.Shared.Domain;

namespace VanAn.CoreHub.Services;

/// <summary>
/// COD risk control (G2): Remittance SLA Job — hourly HostedService.
/// Phát hiện shipper thu COD quá Community_RemitSlaHours (default 48h) mà chưa nộp
/// (không có leg WalletTransaction Remittance cho order) → FraudFlag(RemittanceOverdue)
/// + Deactivate CommunityRole(Shipper). Admin re-activate thủ công sau khi shipper
/// nộp đủ (re-activation qua community-roles admin).
/// Toggle: BackgroundServices:EnableRemittanceSlaJob (default ON) — pattern CoolingPeriodJob.
/// </summary>
public class RemittanceSlaJob : BackgroundService
{
    private readonly IServiceProvider _serviceProvider;
    private readonly ILogger<RemittanceSlaJob> _logger;
    private readonly IBackgroundServiceToggleService _toggleService;
    private static readonly TimeSpan Interval = TimeSpan.FromHours(1);

    // SystemSetting key — int hours; <=0 = job disabled; missing/unparseable = 48h.
    private const string KeyRemitSlaHours = "Community_RemitSlaHours";
    private const int DefaultRemitSlaHours = 48;

    /// <summary>Số đơn overdue, số flag tạo mới, số shipper bị suspend trong cycle.</summary>
    internal record CycleResult(int OverdueOrders, int FlagsCreated, int ShippersSuspended);

    public RemittanceSlaJob(IServiceProvider serviceProvider, ILogger<RemittanceSlaJob> logger, IBackgroundServiceToggleService toggleService)
    {
        _serviceProvider = serviceProvider;
        _logger = logger;
        _toggleService = toggleService;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("RemittanceSlaJob started — interval: {Interval}", Interval);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await RunCycleAsync(stoppingToken);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "RemittanceSlaJob error");
            }

            await Task.Delay(Interval, stoppingToken);
        }
    }

    /// <summary>
    /// Một cycle: runtime toggle → ProcessOverdueRemittancesAsync.
    /// Internal cho VanAn.Core.Tests (InternalsVisibleTo).
    /// </summary>
    internal async Task RunCycleAsync(CancellationToken ct)
    {
        // Runtime toggle — skip cycle if disabled via admin UI (/admin/background-services)
        if (await _toggleService.IsEnabledAsync("RemittanceSlaJob", ct))
            await ProcessOverdueRemittancesAsync(ct);
    }

    internal async Task<CycleResult> ProcessOverdueRemittancesAsync(CancellationToken ct)
    {
        using var scope = _serviceProvider.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<IVanAnDbContext>();
        // CC-RC (G3): wallet service cho bond forfeit — optional (tests không đăng ký → skip).
        var walletService = scope.ServiceProvider.GetService<IWalletService>();

        var slaHours = await GetRemitSlaHoursAsync(dbContext, ct);
        if (slaHours <= 0)
        {
            _logger.LogInformation("RemittanceSlaJob: disabled via {Key}={Hours} — skipping cycle", KeyRemitSlaHours, slaHours);
            return new CycleResult(0, 0, 0);
        }

        var now = DateTime.UtcNow;
        var cutoff = now.AddHours(-slaHours);

        // 1. Orders có COD đã thu trước cutoff. Status filter in-memory —
        //    OrderStatusId là value object (EF không translate .Value).
        var collectedOrders = await dbContext.Orders
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(o => o.CodCollectedAt != null && o.CodCollectedAt < cutoff)
            .ToListAsync(ct);

        var overdueOrders = collectedOrders
            .Where(o => o.Status != OrderStatusId.Cancelled)
            .ToList();
        if (overdueOrders.Count == 0)
            return new CycleResult(0, 0, 0);

        var orderIds = overdueOrders.Select(o => o.Id).ToList();

        // 2. "Chưa nộp" = KHÔNG có WalletTransaction Remittance cho order
        //    (cùng ngữ nghĩa WalletService.GetUnremittedCodTxsAsync).
        var remittedOrderIds = (await dbContext.WalletTransactions
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(w => w.Type == WalletTransactionType.Remittance
                && w.RelatedOrderId != null
                && orderIds.Contains(w.RelatedOrderId.Value))
            .Select(w => w.RelatedOrderId!.Value)
            .ToListAsync(ct)).ToHashSet();

        overdueOrders = overdueOrders.Where(o => !remittedOrderIds.Contains(o.Id)).ToList();
        if (overdueOrders.Count == 0)
            return new CycleResult(0, 0, 0);

        // 3. Resolve shipper = OwnerId của leg CODCollection cho order — chính xác
        //    hơn DeliveryTask.ShipperId khi order có nhiều task (re-assign/huỷ rồi tạo lại),
        //    và cho sẵn codAmount. Fallback DeliveryTask nếu thiếu tx (data anomaly).
        var overdueIds = overdueOrders.Select(o => o.Id).ToList();
        var codTxs = await dbContext.WalletTransactions
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(w => w.Type == WalletTransactionType.CODCollection
                && w.RelatedOrderId != null
                && overdueIds.Contains(w.RelatedOrderId.Value))
            .ToListAsync(ct);

        // COD tx đã bị reversal → shipper không còn giữ tiền → không tính overdue.
        var codTxIds = codTxs.Select(t => t.Id).ToList();
        var reversedCodTxIds = (await dbContext.WalletTransactions
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(w => w.Type == WalletTransactionType.Reversal
                && w.RelatedTransactionId != null
                && codTxIds.Contains(w.RelatedTransactionId.Value))
            .Select(w => w.RelatedTransactionId!.Value)
            .ToListAsync(ct)).ToHashSet();

        var codTxByOrder = codTxs
            .Where(t => !reversedCodTxIds.Contains(t.Id))
            .GroupBy(t => t.RelatedOrderId!.Value)
            .ToDictionary(g => g.Key, g => g.First());
        // Order có leg COD nhưng TẤT CẢ đã bị reversal → shipper không còn giữ tiền
        // → skip hẳn (KHÔNG fallback DeliveryTask, tránh flag oan).
        var allReversedOrderIds = codTxs
            .Where(t => reversedCodTxIds.Contains(t.Id))
            .Select(t => t.RelatedOrderId!.Value)
            .ToHashSet();

        var shipperByOrder = (await dbContext.DeliveryTasks
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(dt => overdueIds.Contains(dt.OrderId))
            .ToListAsync(ct))
            .GroupBy(dt => dt.OrderId)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(t => t.AssignedAt).First().ShipperId);

        var overdueByShipper = new Dictionary<Guid, List<(Order Order, Guid ShipperId, decimal CodAmount)>>();
        foreach (var order in overdueOrders)
        {
            // Order có leg COD nhưng TẤT CẢ đã bị reversal → shipper không còn giữ
            // tiền → skip hẳn (KHÔNG fallback DeliveryTask, tránh flag oan).
            if (!codTxByOrder.TryGetValue(order.Id, out var codTx) && allReversedOrderIds.Contains(order.Id))
                continue;

            var shipperId = codTx?.OwnerId
                ?? (shipperByOrder.TryGetValue(order.Id, out var s) ? s : Guid.Empty);
            if (shipperId == Guid.Empty)
            {
                _logger.LogWarning(
                    "RemittanceSlaJob: cannot resolve shipper for overdue order {OrderId} — skipped",
                    order.Id);
                continue;
            }

            var codAmount = codTx?.Amount ?? order.CodAmount ?? order.TotalAmount;
            if (!overdueByShipper.TryGetValue(shipperId, out var list))
                overdueByShipper[shipperId] = list = new List<(Order, Guid, decimal)>();
            list.Add((order, shipperId, codAmount));
        }

        if (overdueByShipper.Count == 0)
            return new CycleResult(overdueOrders.Count, 0, 0);

        // 4. Idempotency — load RemittanceOverdue flags đã tồn tại cho các shipper;
        //    dedupe theo orderId chứa trong RiskFactors JSON.
        var shipperIds = overdueByShipper.Keys.ToList();
        var existingFlags = await dbContext.FraudFlags
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(f => f.FlagType == FraudFlagType.RemittanceOverdue
                && f.EntityType == FraudEntityType.Customer
                && shipperIds.Contains(f.EntityId))
            .ToListAsync(ct);

        int flagsCreated = 0;
        foreach (var (shipperId, items) in overdueByShipper)
        {
            foreach (var (order, _, codAmount) in items)
            {
                var alreadyFlagged = existingFlags.Any(f =>
                    f.EntityId == shipperId && f.RiskFactors.Contains(order.Id.ToString()));
                if (alreadyFlagged)
                    continue;

                var overdueHours = (int)(now - order.CodCollectedAt!.Value).TotalHours;
                var riskFactors = JsonSerializer.Serialize(new
                {
                    orderId = order.Id,
                    codAmount,
                    overdueHours,
                    slaHours
                });
                var flag = new FraudFlag(
                    order.TenantId,
                    FraudEntityType.Customer,
                    shipperId,
                    shipperId,
                    FraudFlagType.RemittanceOverdue,
                    riskScore: 70, // trên ngưỡng hold (60), dưới auto-reject (80)
                    riskFactors,
                    $"Shipper {shipperId} giữ {codAmount:N0}đ COD của đơn {order.Id} quá {slaHours}h chưa nộp.");
                dbContext.FraudFlags.Add(flag);
                flagsCreated++;
            }
        }

        // 4.5. CC-RC (G3): forfeit bond TRƯỚC khi suspend — bù cho platform bằng ký quỹ
        //    (BondForfeit → PlatformWallet). Best-effort: không đủ/không có bond → skip,
        //    flag + suspend vẫn chạy. Per-order idempotent (guard trong ForfeitBondAsync).
        int bondsForfeited = 0;
        if (walletService != null)
        {
            foreach (var (shipperId, items) in overdueByShipper)
            {
                foreach (var (order, _, codAmount) in items)
                {
                    try
                    {
                        await walletService.ForfeitBondAsync(shipperId, order.Id, codAmount);
                        bondsForfeited++;
                        _logger.LogWarning(
                            "RemittanceSlaJob: forfeited bond of shipper {ShipperId} for overdue order {OrderId}",
                            shipperId, order.Id);
                    }
                    catch (InvalidOperationException)
                    {
                        // Không đủ bond / đã forfeit — bình thường, flag + suspend xử lý tiếp.
                    }
                    catch (Exception ex)
                    {
                        _logger.LogError(ex,
                            "RemittanceSlaJob: forfeit bond failed — Shipper={ShipperId} Order={OrderId}",
                            shipperId, order.Id);
                    }
                }
            }
        }

        // 5. Shipper có ≥1 đơn quá hạn → suspend CommunityRole(Shipper). Accept-order
        //    đã enforce IsActive qua CommunityController.CheckShipperRoleAsync →
        //    shipper không nhận đơn mới cho tới khi admin re-activate.
        int suspended = 0;
        var roles = await dbContext.CommunityRoles
            .IgnoreQueryFilters()
            .Where(r => shipperIds.Contains(r.CustomerId)
                && r.RoleType == CommunityRoleType.Shipper
                && r.IsActive)
            .ToListAsync(ct);
        foreach (var role in roles)
        {
            role.Deactivate();
            suspended++;
            _logger.LogWarning(
                "RemittanceSlaJob: shipper {ShipperId} suspended — {Count} overdue COD order(s)",
                role.CustomerId, overdueByShipper[role.CustomerId].Count);
        }

        await dbContext.SaveChangesAsync(ct);

        _logger.LogInformation(
            "RemittanceSlaJob: {Overdue} overdue orders, {Flags} fraud flags created, {Suspended} shippers suspended, {Forfeits} bonds forfeited (sla={SlaHours}h)",
            overdueOrders.Count, flagsCreated, suspended, bondsForfeited, slaHours);

        return new CycleResult(overdueOrders.Count, flagsCreated, suspended);
    }

    /// <summary>
    /// Đọc Community_RemitSlaHours (SystemSetting, global) — cùng mechanism
    /// CommerceModeService.GetSettingValueAsync. <=0 = job disabled.
    /// </summary>
    private static async Task<int> GetRemitSlaHoursAsync(IVanAnDbContext dbContext, CancellationToken ct)
    {
        var raw = await dbContext.SystemSettings
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(s => s.Key == KeyRemitSlaHours)
            .Select(s => s.Value)
            .FirstOrDefaultAsync(ct);
        return int.TryParse(raw, out var hours) ? hours : DefaultRemitSlaHours;
    }
}
