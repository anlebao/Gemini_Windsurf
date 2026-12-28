using Microsoft.Extensions.Logging;
using VanAn.Shared.Services;
using Microsoft.EntityFrameworkCore;
using VanAn.CoreHub.Repositories;
using VanAn.CoreHub.Interfaces;
using IInventoryService = VanAn.CoreHub.Interfaces.IInventoryService;
using VanAn.CoreHub.Infrastructure;
using VanAn.CoreHub.Infrastructure.Messaging;
using VanAn.CoreHub.Common;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Aggregates.KhachLinkAggregate;
using VanAn.Shared.Domain.Aggregates.MembershipAggregate;
using UUIDNext;
using VanAn.CoreHub.Commands;
using Tenant = VanAn.Shared.Domain.Aggregates.TenantAggregate.Tenant;

namespace VanAn.CoreHub.Services
{
    /// <summary>
    /// Order Service implementation with accounting integration
    /// Phase 2.2: Order to Accounting Integration
    /// </summary>
    public class OrderService(
        IOrderRepository orderRepository,
        IAccountingService accountingService,
        IHKDBookRepository hkdBookRepository,
        IAccountingEntryRepository accountingEntryRepository,
        ILogger<OrderService> logger,
        IInventoryService? inventoryService = null,
        ITemplateFactory? templateFactory = null,
        IOrderHub? orderHub = null,
        IVanAnDbContext? dbContext = null,
        IOrderNotificationService? orderNotificationService = null,
        IShopFeatureSettingsService? shopFeatureSettingsService = null,
        IOutboxRepository? outboxRepository = null,
        IProductRepository? productRepository = null,
        ICommerceModeService? commerceModeService = null,
        IFeatureFlagService? featureFlagService = null,
        VanAnDbContext? pgDbContext = null,
        INotificationCenterService? notificationCenter = null,
        VanAn.CoreHub.Infrastructure.IAccountingDbContext? accountingDbContext = null,
        // CAFE TAKE-AWAY W3-1 (D1): mã lấy đồ — sinh tại create cho TAKEAWAY orders
        IPickupCodeService? pickupCodeService = null,
        // PA-10 (FR-9): số biên lai local RC-<cellcode>-<seq> — chỉ có impl trên cell deploy.
        ILocalReceiptNumberService? localReceiptNumberService = null,
        // PR2D (VanAn Priority): resolve tenant fee config tại checkout — PG replica.
        VanAn.CoreHub.Services.Priority.ITenantPriorityConfigService? priorityConfigService = null,
        // CC-RC (card 04): fraud flag khi Reseller margin âm — optional như các dep khác.
        IFraudFlagService? fraudFlagService = null) : IOrderService
    {
        // EXISTING DEPENDENCIES (keep)
        private readonly IOrderRepository _orderRepository = orderRepository;
        private readonly IAccountingService _accountingService = accountingService;
        private readonly IHKDBookRepository _hkdBookRepository = hkdBookRepository;
        private readonly IAccountingEntryRepository _accountingEntryRepository = accountingEntryRepository;
        private readonly ILogger<OrderService> _logger = logger;
        // PR2D: phí ưu tiên VAT-inclusive @10% → divisor tách net/VAT. FEE-VAT-RATE (card §4.3).
        private const decimal PriorityFeeVatDivisor = 1.1m;
        // W2-T6: Shop feature settings — for accounting sync toggle bypass
        private readonly IShopFeatureSettingsService? _shopFeatureSettingsService = shopFeatureSettingsService;

        // NEW DEPENDENCIES
        private readonly IInventoryService _inventoryService = inventoryService;
        private readonly ITemplateFactory _templateFactory = templateFactory;
        private readonly IOrderHub _orderHub = orderHub;

        // Wave 5: DbContext for Tenant.DefaultIndustrySector lookup (Order.IndustrySector ?? Tenant.DefaultIndustrySector)
        private readonly IVanAnDbContext? _dbContext = dbContext;
        // 2026-10-03 (RV fix): PG context cho quyết định HTX (standard + member) trên path ShopERP —
        // ở ShopERP, IVanAnDbContext = ShopERPDbContext (SQLite) nhưng AccountingStandard/Members là
        // PG-only (MarkAsHtx không sync SQLite; Members KHÔNG sync). Bút toán ghi PG nên quyết định
        // phải đọc PG — dùng pgDbContext (VanAnDbContext) nếu có, fallback _dbContext (Gateway/tests).
        private readonly VanAnDbContext? _pgDbContext = pgDbContext;

        // RC-7: Product repository for snapshotting ProductName + VatRate into OrderItem at creation time.
        // TT 152/2025/TT-BTC: VAT must come from server-side Product entity, not client claim.
        private readonly IProductRepository? _productRepository = productRepository;

        // W0-T5: SignalR notification service (null in ShopERP scope — Gateway has OrderHub)
        private readonly IOrderNotificationService? _orderNotificationService = orderNotificationService;

        // Sync: Outbox for publishing OrderCreated events (Gateway → NATS → ShopERP SQLite)
        private readonly IOutboxRepository? _outboxRepository = outboxRepository;

        // CAFE TAKE-AWAY W3-1 (D1): mã lấy đồ per-tenant per-day (app layer)
        private readonly IPickupCodeService? _pickupCodeService = pickupCodeService;

        // PA-10 (FR-9): local receipt numbering — null trên central/Gateway (không có impl).
        private readonly ILocalReceiptNumberService? _localReceiptNumberService = localReceiptNumberService;

        // PR2D (VanAn Priority service fee): null → checkout không resolve fee (byte-identical legacy).
        private readonly VanAn.CoreHub.Services.Priority.ITenantPriorityConfigService? _priorityConfigService = priorityConfigService;

        // Sprint 7: Commerce mode service — resolves Marketplace/Reseller at order creation + snapshots pricing
        private readonly ICommerceModeService? _commerceModeService = commerceModeService;

        // VALCN v2.0 Phase 2: Feature flag for per-tenant PlatformFee on Marketplace orders (default OFF)
        private readonly IFeatureFlagService? _featureFlagService = featureFlagService;

        // CC-RC (card 04): FraudFlag khi Reseller margin âm (cost price misconfigured).
        private readonly IFraudFlagService? _fraudFlagService = fraudFlagService;

        // CC-RC (cards 04/05): SystemSetting keys — đọc trực tiếp theo pattern
        // GetPlatformAccountingTenantIdAsync (tránh interface churn trên ICommerceModeService).
        private const string KeyResellerRequireCostPrice = "Reseller_RequireCostPrice";
        private const string KeyResellerRequireOwnerTenant = "Reseller_RequireOwnerTenant";
        private const string KeyResellerFallbackOwnerTenantId = "Reseller_FallbackOwnerTenantId";

        // Issue #194: Notification Hub — ghi TenantNotification "Đơn hàng mới" vào PG khi tạo đơn.
        // Fail-safe bên trong service (không bao giờ throw / không làm hỏng tạo đơn).
        private readonly INotificationCenterService? _notificationCenter = notificationCenter;

        // SRS v1.2 W4/C2 (M8): OrderPayments — PG accounting context (null ở ShopERP scope nếu
        // chưa đăng ký → payment recording skip, entries vẫn tạo qua legacy path).
        private readonly VanAn.CoreHub.Infrastructure.IAccountingDbContext? _accountingDbContext = accountingDbContext;

        /// <summary>
        /// Get today's order count for a specific tenant
        /// </summary>
        public async Task<int> GetTodayOrderCountAsync(Guid tenantId)
        {
            TenantId tenantIdObj = new(tenantId);
            DateTime today = DateTime.UtcNow.Date;
            DateTime tomorrow = today.AddDays(1);

            return await _orderRepository.GetCountByDateRangeAsync(tenantIdObj, today, tomorrow);
        }

        /// <summary>
        /// Get orders by date range for a tenant
        /// </summary>
        public async Task<IEnumerable<Order>> GetOrdersByDateRangeAsync(Guid tenantId, DateTime startDate, DateTime endDate)
        {
            TenantId tenantIdObj = new(tenantId);
            return await _orderRepository.GetByDateRangeAsync(tenantIdObj, startDate, endDate);
        }

        /// <summary>SystemAdmin: Get ALL orders across all tenants (no tenant filter).</summary>
        public async Task<IEnumerable<Order>> GetAllOrdersByDateRangeAsync(DateTime startDate, DateTime endDate)
        {
            if (_dbContext == null)
                return new List<Order>();
            return await _dbContext.Orders
                .IgnoreQueryFilters()
                .Where(o => o.CreatedAt.Date >= startDate.Date && o.CreatedAt.Date <= endDate.Date)
                .OrderByDescending(o => o.CreatedAt)
                .ToListAsync();
        }

        /// <summary>SystemAdmin: Get ALL orders by status across all tenants.</summary>
        public async Task<List<Order>> GetAllOrdersByStatusAsync(OrderStatusId status)
        {
            if (_dbContext == null)
                return new List<Order>();
            return await _dbContext.Orders
                .IgnoreQueryFilters()
                .Where(o => o.Status == status)
                .OrderByDescending(o => o.CreatedAt)
                .ToListAsync();
        }

        /// <summary>
        /// Get order by ID
        /// </summary>
        public async Task<Order?> GetOrderByIdAsync(Guid orderId, Guid tenantId)
        {
            OrderId orderIdObj = new(orderId);
            TenantId tenantIdObj = new(tenantId);
            return await _orderRepository.GetByIdAsync(orderIdObj, tenantIdObj);
        }

        /// <summary>
        /// Issue #195 (2.4): server-side paged order list. Include Items để list page hiển thị
        /// mà không cần N+1; Status VO có converter nên so sánh chuỗi qua OrderStatusId.
        /// </summary>
        public async Task<(List<Order> Orders, int TotalCount)> GetOrdersPageAsync(
            Guid tenantId, string? status, DateTime? from, DateTime? to, int page, int pageSize,
            CancellationToken cancellationToken = default)
        {
            if (_dbContext == null) return (new List<Order>(), 0);
            var tid = new TenantId(tenantId);
            IQueryable<Order> q = _dbContext.Orders.Where(o => o.TenantId == tid);
            q = ApplyOrderListFilters(q, status, from, to);
            int total = await q.CountAsync(cancellationToken);
            List<Order> items = await q
                .OrderByDescending(o => o.OrderDate)
                .Skip(Math.Max(0, page - 1) * pageSize)
                .Take(pageSize)
                .Include(o => o.Items)
                .ToListAsync(cancellationToken);
            return (items, total);
        }

        /// <summary>SystemAdmin: paged list across ALL tenants — IgnoreQueryFilters.</summary>
        public async Task<(List<Order> Orders, int TotalCount)> GetAllOrdersPageAsync(
            string? status, DateTime? from, DateTime? to, int page, int pageSize,
            CancellationToken cancellationToken = default)
        {
            if (_dbContext == null) return (new List<Order>(), 0);
            IQueryable<Order> q = _dbContext.Orders.IgnoreQueryFilters();
            q = ApplyOrderListFilters(q, status, from, to);
            int total = await q.CountAsync(cancellationToken);
            List<Order> items = await q
                .OrderByDescending(o => o.OrderDate)
                .Skip(Math.Max(0, page - 1) * pageSize)
                .Take(pageSize)
                .Include(o => o.Items)
                .ToListAsync(cancellationToken);
            return (items, total);
        }

        private static IQueryable<Order> ApplyOrderListFilters(IQueryable<Order> q, string? status, DateTime? from, DateTime? to)
        {
            if (!string.IsNullOrWhiteSpace(status) && status != "ALL")
            {
                var statusId = new OrderStatusId(status);
                q = q.Where(o => o.Status == statusId);
            }
            if (from.HasValue) q = q.Where(o => o.OrderDate >= from.Value);
            if (to.HasValue) q = q.Where(o => o.OrderDate < to.Value);
            return q;
        }

        /// <summary>
        /// Create new order. Accounting entries are NOT generated here.
        /// Sprint B: Accounting entries generated only after payment confirmed via ConfirmPaymentAsync().
        /// TT 152/2025/TT-BTC: doanh thu ghi nhận theo thực thu (cash-basis accounting).
        /// </summary>
        public async Task<Order> CreateOrderAsync(Order order, Guid tenantId)
        {
            TenantId tenant = new(tenantId);

            try
            {
                // TT 71/2024 (2026-10-02, user directive): tenant bán là HTX → xác định giao dịch
                // nội bộ (buyer = customer sở hữu tenant là member active của HTX) → 512/612; ngoài → 511/611.
                await ApplyHtxInternalTagAsync(order, tenant);

                // 1. Create order using repository (NO accounting entries — see ConfirmPaymentAsync)
                Order newOrder = await _orderRepository.AddAsync(order);

                _logger.LogInformation("Created order {OrderId} for tenant {TenantId}. Accounting pending payment confirmation.",
                    newOrder.Id, tenantId);

                await RecordOrderCreatedHistoryAsync(newOrder);
                await NotifyOwnerOrderCreatedAsync(newOrder);

                return newOrder;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error creating order for tenant {TenantId}", tenantId);
                throw;
            }
        }

        /// <summary>
        /// Issue #194: ghi thông báo "Đơn hàng mới" cho owner tenant (Notification Hub — PG).
        /// Gọi sau khi order đã commit. ReferenceType "OrderCreated" phân biệt với "Order"
        /// (thông báo đổi trạng thái — PushNotificationBackgroundService) để không dính dedupe.
        /// Fail-safe: CreateForOwnerAsync tự swallow exception — không làm hỏng luồng tạo đơn.
        /// </summary>
        /// <summary>
        /// Issue #195 (approved Q2): ghi bản ghi tạo đơn vào OrderStatusHistory
        /// (FromStatus="" → trạng thái hiện tại). Best-effort — không làm hỏng tạo đơn.
        /// </summary>
        private async Task RecordOrderCreatedHistoryAsync(Order order)
        {
            if (_dbContext == null) return;
            try
            {
                _ = await _dbContext.OrderStatusHistories.AddAsync(
                    new OrderStatusHistory(order.TenantId, order.Id, "", order.Status.Value, "system", "order_created"));
                _ = await _dbContext.SaveChangesAsync();
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "OrderStatusHistory write failed for order {OrderId} — non-blocking", order.Id);
            }
        }

        private async Task NotifyOwnerOrderCreatedAsync(Order order)
        {
            if (_notificationCenter is null) return;
            string shortId = order.Id.ToString()[..8];
            string customerName = order.CustomerInfo?.FullName;
            string body = string.IsNullOrWhiteSpace(customerName)
                ? $"Đơn mới {order.TotalAmount:N0}đ (#{shortId})"
                : $"{customerName} — đơn mới {order.TotalAmount:N0}đ (#{shortId})";
            await _notificationCenter.CreateForOwnerAsync(
                order.TenantId,
                NotificationCategory.OrderStatus,
                "Đơn hàng mới",
                body,
                $"/orders/{order.Id}",
                "OrderCreated", order.Id);
        }

        /// <summary>
        /// Generate accounting entries for order
        /// Phase 2.2: Order to Accounting Integration
        /// Wave 5: Pass IndustrySector (Order.IndustrySector ?? Tenant.DefaultIndustrySector) to accounting entries.
        /// </summary>
        /// <summary>
        /// PA-11: đọc per-tenant posting toggle. Fail-open (default ON) khi service vắng
        /// (legacy ctor/tests) hoặc khi lookup lỗi — giữ đúng semantics W2-T6 hiện có.
        /// </summary>
        private async Task<bool> IsAccountingPostingEnabledAsync(TenantId tenantId)
        {
            if (_shopFeatureSettingsService == null)
            {
                return true;
            }
            try
            {
                return await _shopFeatureSettingsService.IsEnabledAsync(
                    tenantId.Value,
                    nameof(ShopFeatureSettingsDto.Accounting_Sync_Enabled));
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex,
                    "IsAccountingPostingEnabledAsync: toggle lookup failed for tenant {TenantId} — defaulting to ON",
                    tenantId.Value);
                return true;
            }
        }

        /// <summary>
        /// Phase 3.5: Made PUBLIC for PaymentConfirmedSubscriber to call after receiving NATS event.
        /// Creates Revenue + COGS accounting entries for an already-Paid order.
        /// Idempotent: caller should check JournalEntry.Reference before calling (subscriber does this).
        /// </summary>
        public async Task GenerateAccountingEntriesAsync(Order order, TenantId tenantId)
        {
            // PA-11: per-tenant posting gate (ShopFeatureSettings.Accounting_Sync_Enabled).
            // OFF → events vẫn ghi nhận (Paid, payment row, sync) nhưng 0 AccountingEntry mới.
            // Gate ở đây = choke point cho MỌI caller: ConfirmPaymentAsync, PaymentConfirmedSubscriber,
            // WalletService, AccountingPostingIntentWorker replay (no retro-post: intent kết thúc
            // không entries → MarkAsProcessed → backlog bị drop, đúng policy PO chốt).
            if (!await IsAccountingPostingEnabledAsync(tenantId))
            {
                _logger.LogInformation(
                    "GenerateAccountingEntriesAsync: accounting posting disabled for tenant {TenantId} — order {OrderId} skipped (no retro-post)",
                    tenantId.Value, order.Id);
                return;
            }

            // W0-T6 (H4): Use OrderDate (not UtcNow) — entry belongs to the period when order was placed.
            AccountingPeriod period = AccountingPeriod.Create(order.OrderDate.Year, order.OrderDate.Month);
            string orderRef = order.Id.ToString();

            try
            {
                // Fix (2026-09-17): True idempotency by reference — skip entirely when this order
                // already has accounting entries (exact reference or reseller "{orderId}-XXX" suffix).
                // The old guard (CheckDuplicateEntryAsync 5-min window, no reference) wrongly blocked
                // DISTINCT orders with identical amounts — production bug: 5 orders paid within
                // 5 minutes, only the first got revenue entries (tenant "Vạn An Cafe (HKD Group 1)").
                if (await _accountingEntryRepository.ExistsByReferenceAsync(tenantId, orderRef))
                {
                    _logger.LogInformation(
                        "GenerateAccountingEntriesAsync: entries already exist for order {OrderId} (reference {Reference}) — skipping",
                        order.Id, orderRef);
                    return;
                }

                // Wave 5: Resolve industry sector — per-order override falls back to Tenant default
                // Phase 3.5 fix: Select only DefaultIndustrySector (not full Tenant entity) to avoid
                // SQLite "no such column: t.ShopInstanceId" error (ShopInstanceId is PG-only column).
                IndustrySector? sector = order.IndustrySector;
                if (sector == null && _dbContext != null)
                {
                    sector = await _dbContext.Tenants
                        .Where(t => t.Id == tenantId)
                        .Select(t => t.DefaultIndustrySector)
                        .FirstOrDefaultAsync();
                }

                // R2.2 — Reseller Accounting-Cashflow Alignment (M2+ approved 2026-09-05).
                // Reseller mode generates 3 tenant booksets: Supplier + Reseller + Platform (when Reseller ≠ Vạn An).
                // Standard "mua-bán qua đại lý": Supplier issues VAT on costPrice, Reseller issues VAT on sellPrice.
                // Idempotency: check for existing Reseller entries via reference suffix before creating.
                if (order.CommerceMode == CommerceMode.Reseller)
                {
                    await GenerateResellerAccountingEntriesAsync(order, tenantId, period, sector);
                    return;
                }

                // W4/C2 (M8): ghi nhận payment chính (tiền thu lần này = Total − cọc đã thu trước)
                // rồi tạo entries per-payment. Reuse payment đã ghi (vd. ConfirmPaymentAsync path
                // đã record theo transactionId nhưng entries fail) — tránh payment trùng + priorCash
                // lệch khi retry. SourceEventId = "order-{id}" — idempotent.
                decimal netRevenue0 = order.SubTotal - order.DiscountAmount;
                decimal dep0 = order.DepositPaidAmount > 0 ? Math.Min(order.DepositPaidAmount, netRevenue0) : 0m;
                var payment = _accountingDbContext != null
                    ? await _accountingDbContext.OrderPayments
                        .Where(p => p.TenantId == tenantId && p.OrderId == order.Id)
                        .OrderBy(p => p.PaidAt)
                        .FirstOrDefaultAsync()
                    : null;
                payment ??= await RecordOrderPaymentAsync(order, order.TotalAmount - dep0,
                    order.PaymentMethod, $"order-{order.Id}");
                await GenerateForPaymentAsync(order, payment!, tenantId);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error generating accounting entries for order {OrderId}", order.Id);
                throw;
            }
        }

        /// <inheritdoc />
        public async Task<VanAn.CoreHub.Infrastructure.Entities.OrderPaymentEntity?> RecordOrderPaymentAsync(
            Order order, decimal amount, string? method, string sourceEventId,
            string? reference = null, CancellationToken cancellationToken = default)
        {
            if (amount < 0) throw new ArgumentOutOfRangeException(nameof(amount), "Amount cannot be negative");
            if (string.IsNullOrWhiteSpace(sourceEventId)) throw new ArgumentException("SourceEventId is required", nameof(sourceEventId));

            // Idempotent theo SourceEventId — trả payment cũ nếu đã ghi (ACC12-004).
            if (_accountingDbContext != null)
            {
                var existing = await _accountingDbContext.OrderPayments.IgnoreQueryFilters()
                    .FirstOrDefaultAsync(p => p.TenantId == order.TenantId && p.SourceEventId == sourceEventId, cancellationToken);
                if (existing != null)
                {
                    return existing;
                }
            }

            var payment = new VanAn.CoreHub.Infrastructure.Entities.OrderPaymentEntity(
                order.TenantId, order.Id, amount, method, sourceEventId, reference: reference);

            if (_accountingDbContext == null)
            {
                // ShopERP scope chưa đăng ký IAccountingDbContext → transient entity
                // (GenerateForPaymentAsync vẫn hoạt động — dedupe qua entry reference).
                return payment;
            }

            _accountingDbContext.OrderPayments.Add(payment);
            await _accountingDbContext.SaveChangesAsync(cancellationToken);
            _logger.LogInformation("OrderPayment recorded: order {OrderId} amount {Amount} method {Method} ({SourceEventId})",
                order.Id, amount, method, sourceEventId);
            return payment;
        }

        /// <inheritdoc />
        /// <remarks>
        /// Allocation (quyết định IMPLEMENT — task card §2.4): VAT phân bổ TRƯỚC trên mỗi payment;
        /// phần còn lại là net revenue (trừ cọc ở payment đầu — cọc là tiền đã thu, offset 3387→511);
        /// COGS ghi 1 LẦN duy nhất khi payment đạt fulfillment (Σpayments ≥ Total − cọc);
        /// phần dư sau khi đủ → entry 3387 "Thu thừa/trả trước" (KHÔNG doanh thu — ACC12-006).
        /// Single-payment (Amount = Total − cọc) → output hệt legacy: net−dep + VAT đủ + offset + COGS.
        /// </remarks>
        public async Task GenerateForPaymentAsync(Order order, VanAn.CoreHub.Infrastructure.Entities.OrderPaymentEntity payment, TenantId tenantId)
        {
            // PA-11: posting gate — same toggle, choke point cho payment-level posting
            // (covers AccountingPostingIntentWorker replay → drop = no retro-post policy).
            if (!await IsAccountingPostingEnabledAsync(tenantId))
            {
                _logger.LogInformation(
                    "GenerateForPaymentAsync: accounting posting disabled for tenant {TenantId} — payment {PaymentId} skipped (no retro-post)",
                    tenantId.Value, payment.Id);
                return;
            }

            AccountingPeriod period = AccountingPeriod.Create(order.OrderDate.Year, order.OrderDate.Month);
            string orderRef = order.Id.ToString();
            string paymentRef = $"{orderRef}-PMT-{payment.Id:N}";

            try
            {
                // Idempotency theo PAYMENT (ACC12-004): prefix-match bắt cả suffix DEPOSIT-OFFSET/ADVANCE.
                if (await _accountingEntryRepository.ExistsByReferenceAsync(tenantId, paymentRef))
                {
                    _logger.LogInformation(
                        "GenerateForPaymentAsync: entries already exist for payment {PaymentId} (reference {Reference}) — skipping",
                        payment.Id, paymentRef);
                    return;
                }

                // Reseller giữ nguyên path cũ (single-shot 3 booksets).
                if (order.CommerceMode == CommerceMode.Reseller)
                {
                    await GenerateAccountingEntriesAsync(order, tenantId);
                    return;
                }

                IndustrySector? sector = order.IndustrySector;
                if (sector == null && _dbContext != null)
                {
                    sector = await _dbContext.Tenants
                        .Where(t => t.Id == tenantId)
                        .Select(t => t.DefaultIndustrySector)
                        .FirstOrDefaultAsync();
                }

                string revenueAccount = "511";
                string cogsAccount = "632";
                if (await IsHtxSellingTenantAsync(tenantId))
                {
                    bool internalTx = order.IsInternalToHtx == true;
                    revenueAccount = internalTx ? "512" : "511";
                    cogsAccount = internalTx ? "612" : "611";
                }

                decimal netRevenue = order.SubTotal - order.DiscountAmount;
                decimal totalVat = order.TotalVatAmount;
                // PR2D: phụ thu ưu tiên VAT-inclusive (đã nằm trong TotalAmount) — slice cuối
                // của payment waterfall (sau VAT → net, trước trả thừa).
                decimal feeOwed = order.PriorityServiceFee ?? 0m;
                // Issue #195: cọc = tiền đã thu trước — payment đầu ghi offset Nợ 3387/Có 511,
                // phần NET còn thu bằng tiền = netRevenue − cọc.
                decimal depositOffset = order.DepositPaidAmount > 0 ? Math.Min(order.DepositPaidAmount, netRevenue) : 0m;
                decimal cashOwed = netRevenue - depositOffset + totalVat + feeOwed;

                // C2: priorCash = Σ payments KHÁC của order (persisted; transient-scope → 0).
                // Client-side Sum — SQLite không hỗ trợ Sum(decimal) server-side.
                decimal priorCash = _accountingDbContext != null
                    ? (await _accountingDbContext.OrderPayments
                        .Where(p => p.TenantId == tenantId && p.OrderId == order.Id && p.Id != payment.Id)
                        .Select(p => p.Amount)
                        .ToListAsync())
                        .Sum()
                    : 0m;

                // VAT trước → net sau → priority fee → excess = trả thừa.
                decimal amt = payment.Amount;
                decimal vatThis = Math.Min(amt, Math.Max(0m, totalVat - Math.Min(priorCash, totalVat)));
                decimal netThis = Math.Min(amt - vatThis, Math.Max(0m, netRevenue - depositOffset - Math.Max(0m, priorCash - totalVat)));
                // PR2D: fee đã trả trước đó = phần priorCash vượt quá (VAT + net còn lại sau cọc).
                decimal priorFeePaid = Math.Min(feeOwed,
                    Math.Max(0m, priorCash - totalVat - (netRevenue - depositOffset)));
                decimal feeThis = Math.Min(amt - vatThis - netThis, Math.Max(0m, feeOwed - priorFeePaid));
                decimal excess = amt - vatThis - netThis - feeThis;
                bool isFirstPayment = priorCash <= 0m;
                bool fulfillment = priorCash + amt >= cashOwed;

                if (netThis > 0)
                {
                    _ = await _accountingService.CreateRevenueEntryAsync(
                        tenantId, period, netThis,
                        $"Doanh thu bán hàng (net) #{order.Id}",
                        accountCode: revenueAccount,
                        reference: paymentRef,
                        industrySector: sector,
                        paymentMethod: payment.Method);
                }

                if (isFirstPayment && depositOffset > 0)
                {
                    _ = await _accountingService.CreateDepositOffsetEntryAsync(
                        tenantId, period, depositOffset,
                        $"Đối trừ cọc đã thu #{order.Id}",
                        accountCode: revenueAccount,
                        reference: $"{paymentRef}-DEPOSIT-OFFSET",
                        industrySector: sector);
                }

                if (vatThis > 0)
                {
                    _ = await _accountingService.CreateRevenueEntryAsync(
                        tenantId, period, vatThis,
                        $"Thuế GTGT đầu ra #{order.Id}",
                        accountCode: "3331",
                        reference: paymentRef,
                        industrySector: sector);
                }

                if (excess > 0)
                {
                    // ACC12-006: trả thừa → trả trước (3387), KHÔNG doanh thu.
                    _ = await _accountingService.CreateRevenueEntryAsync(
                        tenantId, period, excess,
                        $"Thu thừa / trả trước #{order.Id}",
                        accountCode: "3387",
                        reference: $"{paymentRef}-ADVANCE",
                        industrySector: sector,
                        paymentMethod: payment.Method);
                }

                // PR2D: phụ thu ưu tiên — VAT-inclusive, tách net (511) + VAT (3331) @ 10%.
                // OQ-4 (HKD TT152 account mapping) pending → tạm map cùng revenueAccount của đơn.
                if (feeThis > 0)
                {
                    decimal feeNet = Math.Round(feeThis / PriorityFeeVatDivisor, 0, MidpointRounding.AwayFromZero);
                    decimal feeVat = feeThis - feeNet;
                    if (feeNet > 0)
                    {
                        _ = await _accountingService.CreateRevenueEntryAsync(
                            tenantId, period, feeNet,
                            $"Phí dịch vụ ưu tiên #{order.Id}",
                            accountCode: revenueAccount,
                            reference: $"{paymentRef}-FEE",
                            industrySector: sector,
                            paymentMethod: payment.Method);
                    }
                    if (feeVat > 0)
                    {
                        _ = await _accountingService.CreateRevenueEntryAsync(
                            tenantId, period, feeVat,
                            $"Thuế GTGT phí ưu tiên #{order.Id}",
                            accountCode: "3331",
                            reference: $"{paymentRef}-FEE-VAT",
                            industrySector: sector);
                    }
                }

                // COGS 1 lần duy nhất khi order đủ fulfillment (ref cố định theo order → dedupe).
                if (fulfillment && !await _accountingEntryRepository.ExistsByReferenceAsync(tenantId, $"{orderRef}-COGS"))
                {
                    decimal cogsAmount = CalculateCogsAmount(order);
                    if (cogsAmount > 0)
                    {
                        _ = await _accountingService.CreateExpenseEntryAsync(
                            tenantId, period, cogsAmount,
                            $"Giá vốn hàng bán #{order.Id}",
                            accountCode: cogsAccount,
                            reference: $"{orderRef}-COGS",
                            industrySector: sector);
                    }
                }

                _logger.LogInformation(
                    "Generated entries for payment {PaymentId} of order {OrderId}: net {Net} vat {Vat} excess {Excess} (sector {Sector})",
                    payment.Id, order.Id, netThis, vatThis, excess, sector?.ToString() ?? "NULL");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error generating entries for payment {PaymentId} of order {OrderId}", payment.Id, order.Id);
                throw;
            }
        }

        /// <summary>
        /// PR2D (AC-9): refund một payment → reversal entries cho TOÀN BỘ allocation của payment đó
        /// (net/deposit-offset/VAT/fee/fee-VAT/excess) — Amount = −original, reference "{origRef}-REV".
        /// Reversal-only: AccountingEntry immutable — KHÔNG sửa/xóa entry gốc.
        /// Recompute cùng waterfall với GenerateForPaymentAsync (priorCash loại payment này → split y hệt).
        /// </summary>
        public async Task GenerateRefundForPaymentAsync(
            Order order, VanAn.CoreHub.Infrastructure.Entities.OrderPaymentEntity payment, TenantId tenantId, string reason)
        {
            AccountingPeriod period = AccountingPeriod.Create(order.OrderDate.Year, order.OrderDate.Month);
            string paymentRef = $"{order.Id}-PMT-{payment.Id:N}";

            // Recompute identical allocation (deterministic waterfall — priorCash excludes this payment).
            decimal netRevenue = order.SubTotal - order.DiscountAmount;
            decimal totalVat = order.TotalVatAmount;
            decimal feeOwed = order.PriorityServiceFee ?? 0m;
            decimal depositOffset = order.DepositPaidAmount > 0 ? Math.Min(order.DepositPaidAmount, netRevenue) : 0m;

            decimal priorCash = _accountingDbContext != null
                ? (await _accountingDbContext.OrderPayments
                    .Where(p => p.TenantId == tenantId && p.OrderId == order.Id && p.Id != payment.Id)
                    .Select(p => p.Amount)
                    .ToListAsync())
                    .Sum()
                : 0m;

            decimal amt = payment.Amount;
            decimal vatThis = Math.Min(amt, Math.Max(0m, totalVat - Math.Min(priorCash, totalVat)));
            decimal netThis = Math.Min(amt - vatThis, Math.Max(0m, netRevenue - depositOffset - Math.Max(0m, priorCash - totalVat)));
            decimal priorFeePaid = Math.Min(feeOwed, Math.Max(0m, priorCash - totalVat - (netRevenue - depositOffset)));
            decimal feeThis = Math.Min(amt - vatThis - netThis, Math.Max(0m, feeOwed - priorFeePaid));
            decimal excess = amt - vatThis - netThis - feeThis;

            IndustrySector? sector = order.IndustrySector;
            if (sector == null && _dbContext != null)
            {
                sector = await _dbContext.Tenants
                    .Where(t => t.Id == tenantId)
                    .Select(t => t.DefaultIndustrySector)
                    .FirstOrDefaultAsync();
            }
            string revenueAccount = "511";
            if (await IsHtxSellingTenantAsync(tenantId))
            {
                revenueAccount = order.IsInternalToHtx == true ? "512" : "511";
            }

            async Task ReverseAsync(decimal amount, string suffix, string description, string? account)
            {
                if (amount <= 0) return;
                _ = await _accountingService.CreateRevenueEntryAsync(
                    tenantId, period, -amount,
                    $"Đảo: {description} ({reason})",
                    accountCode: account,
                    reference: $"{paymentRef}{suffix}-REV",
                    industrySector: sector);
            }

            await ReverseAsync(netThis, "-NET", $"Doanh thu bán hàng (net) #{order.Id}", revenueAccount);
            if (priorCash <= 0m && depositOffset > 0)
                await ReverseAsync(depositOffset, "-DEPOSIT-OFFSET", $"Đối trừ cọc đã thu #{order.Id}", revenueAccount);
            await ReverseAsync(vatThis, "-VAT", $"Thuế GTGT đầu ra #{order.Id}", "3331");
            if (feeThis > 0)
            {
                decimal feeNet = Math.Round(feeThis / PriorityFeeVatDivisor, 0, MidpointRounding.AwayFromZero);
                await ReverseAsync(feeNet, "-FEE", $"Phí dịch vụ ưu tiên #{order.Id}", revenueAccount);
                await ReverseAsync(feeThis - feeNet, "-FEE-VAT", $"Thuế GTGT phí ưu tiên #{order.Id}", "3331");
            }
            await ReverseAsync(excess, "-ADVANCE", $"Thu thừa / trả trước #{order.Id}", "3387");

            _logger.LogInformation(
                "Refund reversal for payment {PaymentId} of order {OrderId}: net {Net} vat {Vat} fee {Fee} excess {Excess} ({Reason})",
                payment.Id, order.Id, -netThis, -vatThis, -feeThis, -excess, reason);
        }

        /// <summary>
        /// R2.2 — Generate Reseller-mode accounting entries (3 tenant booksets).
        /// Business model (standard "mua-bán qua đại lý"):
        ///   Supplier (order.TenantId) sells to Reseller at CostPrice → Revenue=CostPrice, VAT=VAT(CostPrice)
        ///   Reseller (order.OwnerTenantId) sells to customer at SellPrice → Revenue=SellPrice, VAT=VAT(SellPrice)
        ///   Reseller COGS = CostPrice (giá mua từ supplier), VAT input 1331 = VAT(CostPrice) — khấu trừ
        ///   Platform (SystemSetting "PlatformAccountingTenantId") — chỉ khi Reseller ≠ Vạn An:
        ///     Revenue = PlatformFee + CommunityFund (dịch vụ đại lý)
        /// Idempotency: reference suffix #{orderId}-SUP/-RES/-PLT — guard checks existing entries.
        /// TT 152/2025/TT-BTC: cash-basis — revenue = actual cash received (Supplier=CostPrice, Reseller=SellPrice).
        /// </summary>
        private async Task GenerateResellerAccountingEntriesAsync(
            Order order, TenantId supplierTenantId, AccountingPeriod period, IndustrySector? sector)
        {
            string orderRef = order.Id.ToString();
            var costPrice = order.CostPrice ?? 0m;
            var sellPrice = order.SellPrice ?? order.SubTotal - order.DiscountAmount;
            var margin = order.PlatformMargin ?? 0m;
            var platformFeeRate = order.PlatformFeeRate ?? 0m;
            var communityFundRate = order.CommunityFundRate ?? 0m;

            // Derive VAT rate from order: VatRate = TotalVatAmount / (SubTotal - DiscountAmount)
            decimal netSellPrice = order.SubTotal - order.DiscountAmount;
            decimal vatRate = netSellPrice > 0 ? order.TotalVatAmount / netSellPrice : 0m;
            decimal costPriceVat = costPrice * vatRate;      // Supplier output VAT / Reseller input VAT
            decimal sellPriceVat = order.TotalVatAmount;     // Reseller output VAT (already on order)

            // R2.2 Idempotency: Reference suffix #{orderId}-SUP/-RES/-PLT for traceability.
            // Duplicate prevention: AccountingEntryService.CheckDuplicateEntryAsync blocks identical
            // (tenantId, amount, accountCode, entryType) within 5-min window — covers NATS retry scenarios.
            // For stronger reference-based idempotency, a GetByReferenceAsync could be added to
            // IAccountingEntryRepository in a future iteration.

            // === 1. Supplier tenant's books (order.TenantId) ===
            // Revenue 511 = CostPrice (actual cash received via Wallet Settlement — TT 152 cash-basis)
            _ = await _accountingService.CreateRevenueEntryAsync(
                supplierTenantId, period, costPrice,
                $"Doanh thu bán cho reseller #{order.Id}",
                accountCode: "511", reference: $"{orderRef}-SUP-REV", industrySector: sector);

            if (costPriceVat > 0)
            {
                _ = await _accountingService.CreateRevenueEntryAsync(
                    supplierTenantId, period, costPriceVat,
                    $"Thuế GTGT đầu ra (bán cho reseller) #{order.Id}",
                    accountCode: "3331", reference: $"{orderRef}-SUP-VAT", industrySector: sector);
            }

            // COGS 632 = production cost (unchanged — supplier's actual cost of goods)
            decimal supplierCogs = CalculateCogsAmount(order);
            if (supplierCogs > 0)
            {
                _ = await _accountingService.CreateExpenseEntryAsync(
                    supplierTenantId, period, supplierCogs,
                    $"Giá vốn hàng bán (supplier) #{order.Id}",
                    accountCode: "632", reference: $"{orderRef}-SUP-COGS", industrySector: sector);
            }

            // === 2. Reseller tenant's books (order.OwnerTenantId) ===
            // Skip if OwnerTenantId is null (degraded mode — no KhachLinkInstance lookup at snapshot time)
            if (order.OwnerTenantId.HasValue && order.OwnerTenantId.Value != Guid.Empty)
            {
                var resellerTenantId = new TenantId(order.OwnerTenantId.Value);

                // Revenue 511 = SellPrice (what customer pays — TT 152 cash-basis)
                _ = await _accountingService.CreateRevenueEntryAsync(
                    resellerTenantId, period, netSellPrice,
                    $"Doanh thu bán cho customer #{order.Id}",
                    accountCode: "511", reference: $"{orderRef}-RES-REV", industrySector: sector);

                if (sellPriceVat > 0)
                {
                    _ = await _accountingService.CreateRevenueEntryAsync(
                        resellerTenantId, period, sellPriceVat,
                        $"Thuế GTGT đầu ra (bán cho customer) #{order.Id}",
                        accountCode: "3331", reference: $"{orderRef}-RES-VAT", industrySector: sector);
                }

                // COGS 632 = CostPrice (giá mua từ supplier)
                if (costPrice > 0)
                {
                    _ = await _accountingService.CreateExpenseEntryAsync(
                        resellerTenantId, period, costPrice,
                        $"Giá vốn hàng bán (mua từ supplier) #{order.Id}",
                        accountCode: "632", reference: $"{orderRef}-RES-COGS", industrySector: sector);
                }

                // VAT input 1331 = VAT trên CostPrice (khấu trừ — hóa đơn từ supplier)
                if (costPriceVat > 0)
                {
                    _ = await _accountingService.CreateRevenueEntryAsync(
                        resellerTenantId, period, costPriceVat,
                        $"Thuế GTGT đầu vào (khấu trừ từ supplier) #{order.Id}",
                        accountCode: "1331", reference: $"{orderRef}-RES-VATIN", industrySector: sector);
                }

                // === 3. Platform (Vạn An) tenant's books — only when Reseller ≠ Vạn An ===
                var platformTenantId = await GetPlatformAccountingTenantIdAsync();
                if (platformTenantId.HasValue
                    && platformTenantId.Value != Guid.Empty
                    && platformTenantId.Value != order.OwnerTenantId.Value)
                {
                    decimal platformFee = margin * platformFeeRate;
                    decimal communityFund = margin * communityFundRate;
                    decimal platformIncome = platformFee + communityFund;

                    if (platformIncome > 0)
                    {
                        var platformTenantIdValue = new TenantId(platformTenantId.Value);
                        _ = await _accountingService.CreateRevenueEntryAsync(
                            platformTenantIdValue, period, platformIncome,
                            $"Doanh thu dịch vụ đại lý #{order.Id}",
                            accountCode: "511", reference: $"{orderRef}-PLT-REV", industrySector: sector);
                    }
                }
                else if (!platformTenantId.HasValue || platformTenantId.Value == Guid.Empty)
                {
                    // Settlement Batch-2 (B5): missing config previously skipped silently —
                    // platform fee income was never booked. Surface loudly (was LogDebug).
                    _logger.LogWarning(
                        "Reseller order {OrderId}: SystemSetting 'PlatformAccountingTenantId' not configured — platform fee income (fee={PlatformFee}, fund={CommunityFund}) NOT booked. SysAdmin must configure PlatformAccountingTenantId (1-time setup).",
                        order.Id, margin * platformFeeRate, margin * communityFundRate);
                }
            }
            else
            {
                _logger.LogWarning(
                    "GenerateResellerAccountingEntriesAsync: Order {OrderId} Reseller mode but OwnerTenantId is null — only supplier entries created",
                    order.Id);
            }

            _logger.LogInformation(
                "Generated Reseller accounting entries for order {OrderId} — CostPrice={CostPrice} SellPrice={SellPrice} Margin={Margin} OwnerTenantId={OwnerTenantId}",
                order.Id, costPrice, sellPrice, margin, order.OwnerTenantId);
        }

        /// <summary>
        /// R2.2 — Read PlatformAccountingTenantId from SystemSetting (Vạn An's dedicated accounting tenant).
        /// Returns null if setting not configured — Platform entries skipped (degrades gracefully).
        /// SysAdmin configures via admin UI (1-time setup).
        /// </summary>
        private async Task<Guid?> GetPlatformAccountingTenantIdAsync()
        {
            if (_dbContext == null)
                return null;

            const string key = "PlatformAccountingTenantId";
            var setting = await _dbContext.SystemSettings
                .IgnoreQueryFilters()
                .AsNoTracking()
                .FirstOrDefaultAsync(s => s.Key == key);

            if (setting == null || !Guid.TryParse(setting.Value, out var guid) || guid == Guid.Empty)
            {
                _logger.LogDebug("GetPlatformAccountingTenantIdAsync: SystemSetting '{Key}' not configured — Platform entries will be skipped", key);
                return null;
            }

            return guid;
        }

        /// <summary>CC-RC (cards 04/05): read a raw SystemSetting value (cross-tenant, global scope).</summary>
        private async Task<string?> GetSystemSettingRawAsync(string key)
        {
            if (_dbContext == null)
                return null;

            var setting = await _dbContext.SystemSettings
                .IgnoreQueryFilters()
                .AsNoTracking()
                .FirstOrDefaultAsync(s => s.Key == key);
            return setting?.Value;
        }

        /// <summary>CC-RC: bool SystemSetting — accepts "true"/"1" (case-insensitive); missing → false.</summary>
        private async Task<bool> GetBoolSettingAsync(string key)
        {
            var raw = await GetSystemSettingRawAsync(key);
            return string.Equals(raw, "true", StringComparison.OrdinalIgnoreCase) || raw == "1";
        }

        /// <summary>
        /// W0-T4 (C1): Shared COGS calculation — syncs Path A (AccountingEntry) and Path B (JournalEntry).
        /// Uses actual Product.CostPrice per item; falls back to 70% of UnitPrice for legacy products
        /// (CostPrice not set); ultimate fallback 70% of TotalPrice when Items not loaded.
        /// </summary>
        /// <summary>
        /// TT 71 (2026-10-02/03): tag giao dịch nội bộ HTX — dùng chung CreateOrderAsync + CreateOrderFromCommandAsync.
        /// Tenant bán là HTX (TT71) + buyer sở hữu tenant là member Active → nội bộ (512/612); ngược lại ngoài (511/611).
        /// Đọc PG (pgDbContext ?? _dbContext) — AccountingStandard/Members là PG-only.
        /// </summary>
        private async Task ApplyHtxInternalTagAsync(Order order, TenantId tenantId)
        {
            var db = _pgDbContext ?? _dbContext;
            if (db is null) return;
            var sellingTenant = await db.Tenants
                .IgnoreQueryFilters()
                .AsNoTracking()
                .FirstOrDefaultAsync(t => t.Id == tenantId);
            if (sellingTenant is not null
                && sellingTenant.AccountingStandard == AccountingStandard.TT71_2024)
            {
                order.SetHtxInternalFlag(await IsBuyerHtxMemberAsync(tenantId, order.CustomerId));
            }
        }

        /// <summary>TT 71 (2026-10-02): tenant bán có AccountingStandard == TT71_2024?
        /// Đọc PG (pgDbContext ?? _dbContext) — AccountingStandard là PG-only (MarkAsHtx không sync SQLite).</summary>
        private async Task<bool> IsHtxSellingTenantAsync(TenantId tenantId)
        {
            var db = _pgDbContext ?? _dbContext;
            if (db is null) return false;
            return await db.Tenants
                .IgnoreQueryFilters()
                .AsNoTracking()
                .AnyAsync(t => t.Id == tenantId && t.AccountingStandard == AccountingStandard.TT71_2024);
        }

        /// <summary>
        /// TT 71 (2026-10-02) + QC #221 fix (2026-12-25): buyer là thành viên CHÍNH THỨC ACTIVE của HTX bán?
        /// ① trực tiếp: MemberCustomerId == order.CustomerId (cá nhân — trường hợp phổ biến, trước đây bị bỏ sót
        ///    → mọi đơn nội bộ của member cá nhân hạch toán sai 511 thay vì 512);
        /// ② gián tiếp: Tenants.OwnerCustomerId == order.CustomerId → MemberTenantId (pattern Settlement S1).
        /// Phải check MembershipType == OfficialMember — liên kết (kể cả góp vốn) là NGOẠI theo chốt Đ4.1
        /// (đồng nhất với TransactionClassifierService.ResolveBuyerMemberAsync).
        /// Đọc PG — Members là PG-only (không sync SQLite).
        /// </summary>
        private async Task<bool> IsBuyerHtxMemberAsync(TenantId htxTenantId, Guid? customerId)
        {
            var db = _pgDbContext ?? _dbContext;
            if (db is null || customerId is null || customerId == Guid.Empty) return false;

            // ① Buyer cá nhân là member trực tiếp của HTX.
            var directOfficial = await db.Members
                .IgnoreQueryFilters()
                .AsNoTracking()
                .AnyAsync(m => m.TenantId == htxTenantId
                    && m.MemberCustomerId == customerId.Value
                    && m.Status == MemberStatus.Active
                    && m.MembershipType == MembershipType.OfficialMember);
            if (directOfficial) return true;

            // ② Buyer sở hữu tenant (HKD/DN) là member của HTX.
            var buyerTenant = await db.Tenants
                .IgnoreQueryFilters()
                .AsNoTracking()
                .FirstOrDefaultAsync(t => t.OwnerCustomerId == customerId);
            if (buyerTenant is null) return false;
            return await db.Members
                .IgnoreQueryFilters()
                .AsNoTracking()
                .AnyAsync(m => m.TenantId == htxTenantId
                    && m.MemberTenantId == buyerTenant.Id
                    && m.Status == MemberStatus.Active
                    && m.MembershipType == MembershipType.OfficialMember);
        }

        private static decimal CalculateCogsAmount(Order order)
        {
            if (order.Items.Any())
            {
                return order.Items.Sum(item =>
                {
                    decimal costPrice = item.Product?.CostPrice ?? 0m;
                    decimal effectiveCost = costPrice > 0 ? costPrice : item.UnitPrice * 0.7m; // Fallback for legacy products
                    return item.Quantity * effectiveCost;
                });
            }
            return order.TotalPrice * 0.7m; // Ultimate fallback when Items not loaded
        }

        /// <summary>
        /// Update order status
        /// </summary>
        /// <remarks>
        /// [Obsolete] Section 5 fix (2026-07-23): All order status updates should go through
        /// <see cref="IOrderWorkflowService.TransitionStatusAsync"/> for unified state-machine validation
        /// + Outbox event sync. This method bypasses transition validation and is kept only for
        /// backward compatibility with existing callers + tests. New callers MUST use
        /// OrderWorkflowService.TransitionStatusAsync.
        /// </remarks>
        [Obsolete("Use OrderWorkflowService.TransitionStatusAsync for unified state-machine validation + Outbox sync. See Section 5 of featured_product_picker_master_plan.md.")]
        public async Task<bool> UpdateOrderStatusAsync(Guid orderId, string newStatus, Guid tenantId)
        {
            OrderId orderIdObj = new(orderId);
            TenantId tenantIdObj = new(tenantId);
            Order? order = await _orderRepository.GetByIdAsync(orderIdObj, tenantIdObj);

            if (order == null)
            {
                _logger.LogWarning("Order {OrderId} not found for tenant {TenantId}", orderId, tenantId);
                return false;
            }

            OrderStatusId oldStatus = order.Status;
            order.UpdateOrderStatus(new OrderStatusId(newStatus));

            _ = await _orderRepository.UpdateAsync(order);

            // Issue #195 (Q2): obsolete 兼容路径也补写 OrderStatusHistory。
            if (_dbContext != null)
            {
                _ = await _dbContext.OrderStatusHistories.AddAsync(
                    new OrderStatusHistory(order.TenantId, order.Id, oldStatus.Value, newStatus, "legacy-api", null));
            }

            // Enqueue Outbox event so NatsSyncWorker publishes "vanan.shoperp.order.status.changed"
            // → Gateway DataSyncSubscriber updates PostgreSQL → KhachLink OrderTracking sees new status.
            if (_outboxRepository != null)
            {
                var payload = new
                {
                    orderId = order.Id,
                    tenantId = order.TenantId.Value,
                    oldStatus = oldStatus.Value,
                    newStatus = newStatus,
                    timestamp = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ")
                };
                string eventData = System.Text.Json.JsonSerializer.Serialize(payload);
                var outboxEvent = new OutboxEvent(
                    order.TenantId,
                    new ElectronicInvoiceId(Guid.Empty),
                    "OrderStatusChanged",
                    eventData);
                await _outboxRepository.EnqueueAsync(outboxEvent);
            }
            else
            {
                _logger.LogWarning("OutboxRepository not available — OrderStatusChanged event for order {OrderId} not persisted", orderId);
            }

            await _orderRepository.SaveChangesAsync();

            _logger.LogInformation("Updated order {OrderId} status to {Status}", orderId, newStatus);
            return true;
        }

        public async Task<bool> UpdateOrderVoiceNoteAsync(Guid orderId, string voiceNoteText, Guid tenantId)
        {
            OrderId orderIdObj = new(orderId);
            TenantId tenantIdObj = new(tenantId);
            Order? order = await _orderRepository.GetByIdAsync(orderIdObj, tenantIdObj);

            if (order == null)
            {
                _logger.LogWarning("Order {OrderId} not found for tenant {TenantId}", orderId, tenantId);
                return false;
            }

            order.UpdateVoiceNotes(voiceNoteText, null);

            _ = await _orderRepository.UpdateAsync(order);
            await _orderRepository.SaveChangesAsync();

            _logger.LogInformation("Updated voice note for order {OrderId}", orderId);
            return true;
        }

        // NEW METHODS

        public async Task<Order> CreateOrderWithQueueAsync(Order order, Guid tenantId)
        {
            TenantId tenant = new(tenantId);

            try
            {
                // Validate order with business rules
                await ValidateOrderAsync(order, tenant);

                // Save to database with queue priority
                using Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction transaction = await _orderRepository.BeginTransactionAsync();

                Order savedOrder = await _orderRepository.AddAsync(order);

                // Issue #195 (approved Q2): bản ghi đầu tiên của OrderStatusHistory — cùng transaction.
                await RecordOrderCreatedHistoryAsync(savedOrder);

                // Sprint B: Accounting entries removed from order creation.
                // They are generated only after payment confirmed via ConfirmPaymentAsync().
                // TT 152/2025/TT-BTC: cash-basis — doanh thu ghi nhận theo thực thu.

                // Create HKD books (operational — not accounting, safe to generate here)
                await GenerateHKDBooksAsync(savedOrder, tenant);

                await transaction.CommitAsync();

                // Real-time notifications
                if (_orderHub != null)
                {
                    await _orderHub.NotifyStaffAsync(savedOrder);
                }

                await NotifyOwnerOrderCreatedAsync(savedOrder);

                _logger.LogInformation("Created order {OrderId} with queue for tenant {TenantId}",
                    savedOrder.Id, tenantId);

                return savedOrder;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error creating order with queue for tenant {TenantId}", tenantId);
                throw;
            }
        }

        public async Task<List<Order>> GetQueuedOrdersAsync(Guid tenantId)
        {
            TenantId tenantIdObj = new(tenantId);
            IEnumerable<Order> orders = await _orderRepository.GetByStatusAsync(tenantIdObj, "Pending");
            return [.. orders.OrderBy(o => o.CreatedAt)];
        }

        public async Task<bool> IsTransitionValidAsync(OrderStatusId currentStatus, OrderStatusId newStatus)
        {
            // Define valid transitions
            Dictionary<OrderStatusId, List<OrderStatusId>> validTransitions = new()
            {
                [OrderStatusId.Pending] = [OrderStatusId.Processing, OrderStatusId.Cancelled],
                [OrderStatusId.Processing] = [OrderStatusId.Completed, OrderStatusId.Cancelled],
                [OrderStatusId.Completed] = [], // Final state
                [OrderStatusId.Cancelled] = [] // Final state
            };

            return validTransitions.ContainsKey(currentStatus) &&
                   validTransitions[currentStatus].Contains(newStatus);
        }

        public async Task<List<Order>> GetOrdersByStatusAsync(OrderStatusId status, Guid tenantId)
        {
            TenantId tenantIdObj = new(tenantId);
            IEnumerable<Order> orders = await _orderRepository.GetByStatusAsync(tenantIdObj, status.Value);
            return [.. orders.OrderByDescending(o => o.CreatedAt)];
        }

        public async Task<OrderDashboardData> GetDashboardDataAsync(Guid tenantId)
        {
            TenantId tenantIdObj = new(tenantId);
            DateTime today = DateTime.UtcNow.Date;
            DateTime tomorrow = today.AddDays(1);

            IEnumerable<Order> orders = await _orderRepository.GetByDateRangeAsync(tenantIdObj, today, tomorrow);

            return new OrderDashboardData
            {
                TodayOrderCount = orders.Count(),
                TodayRevenue = orders.Where(o => o.Status == OrderStatusId.Completed).Sum(o => o.TotalPrice),
                PendingOrders = orders.Count(o => o.Status == OrderStatusId.Pending),
                ProcessingOrders = orders.Count(o => o.Status == OrderStatusId.Processing),
                CompletedOrders = orders.Count(o => o.Status == OrderStatusId.Completed)
            };
        }

        public async Task<OrderSummary> GetOrderSummaryAsync(Guid orderId, Guid tenantId)
        {
            Order? order = await _orderRepository.GetByIdWithIncludesAsync(orderId);

            return order == null
                ? new OrderSummary()
                : new OrderSummary
                {
                    OrderId = order.Id,
                    CustomerId = order.CustomerId?.ToString() ?? string.Empty,
                    Status = order.Status,
                    CreatedAt = order.CreatedAt,
                    TotalAmount = order.TotalPrice,
                    ItemCount = order.Items.Count,
                    Items = order.Items.Select(i => new OrderItemSummary
                    {
                        ProductId = i.ProductId,
                        Quantity = i.Quantity,
                        UnitPrice = i.UnitPrice,
                        TotalPrice = i.TotalPrice
                    }).ToList()
                };
        }

        public async Task<List<AccountingEntry>> GetEntriesByOrderAsync(Guid orderId, TenantId tenantId)
        {
            AccountingEntryId accountingEntryId = new(orderId);
            IEnumerable<AccountingEntry> entries = await _accountingEntryRepository.GetByTenantAsync(tenantId);
            return
            [
                .. entries
                                .Where(e => e.Id.Equals(accountingEntryId) || (e.ReversalEntryId.HasValue && e.ReversalEntryId.Value.Equals(accountingEntryId)))
                                .OrderByDescending(e => e.CreatedAt)
,
            ];
        }

        // HELPER METHODS

        private async Task ValidateOrderAsync(Order order, TenantId tenantId)
        {
            // Business rule validation
            if (order.Items.Count == 0)
            {
                throw new ArgumentException("Order must have at least one item");
            }

            if (order.TotalPrice <= 0)
            {
                throw new ArgumentException("Order total must be positive");
            }

            // Inventory validation (if applicable)
            if (_inventoryService != null)
            {
                bool canFulfill = await _inventoryService.CanFulfillOrderAsync(order, [], []);
                if (!canFulfill)
                {
                    throw new InvalidOperationException("Insufficient inventory for order");
                }
            }
        }


        private async Task GenerateHKDBooksAsync(Order order, TenantId tenantId)
        {
            if (_templateFactory == null)
            {
                _logger.LogWarning("TemplateFactory not available, skipping HKD book generation");
                return;
            }

            AccountingPeriod period = AccountingPeriod.Create(order.OrderDate.Year, order.OrderDate.Month);

            try
            {
                // Get journal entries for this order
                List<AccountingEntry> entries = await GetEntriesByOrderAsync(order.Id, tenantId);

                // Generate HKD books using template system
                List<string> templates = await _templateFactory.GetTemplatesForTenant(tenantId);

                foreach (string templateName in templates)
                {
                    await _templateFactory.GenerateHKDBookAsync(order, tenantId);
                }

                _logger.LogInformation("Generated HKD books for order {OrderId}", order.Id);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error generating HKD books for order {OrderId}", order.Id);
                // Don't throw - HKD books should not block order creation
            }
        }

        /// <summary>
        /// Create order from Gateway Command - Clean Architecture Pattern
        /// Phase 2.5.4: Unified API Integration - Single Backend Service
        /// Phase 3 (Multi-VPS Checkout): Uses client-provided ProductName + VatRate snapshot.
        /// Falls back to LoadProductsForSnapshotAsync when ProductName is empty (legacy callers).
        /// routingKey: when set, Outbox event NATS subject includes the routing key (ShopInstanceId).
        /// </summary>
        public async Task<Order> CreateOrderFromCommandAsync(CreateOrderCommand command, Guid tenantId, string? routingKey = null)
        {
            try
            {
                // Create domain entity using DDD compliant factory methods
                Guid orderId = Uuid.NewDatabaseFriendly(Database.PostgreSql);
                TenantId tenantIdObj = new(tenantId);

                // Phase 3: Use client-provided snapshot (ProductName + VatRate) when available.
                // Only load products from DB when the client didn't provide a snapshot (legacy fallback).
                // This eliminates the broken PG product lookup that caused the KhachLink checkout bug.
                bool needsProductLookup = command.Items.Any(i => string.IsNullOrEmpty(i.ProductName));
                Dictionary<Guid, Product> productLookup = needsProductLookup
                    ? await LoadProductsForSnapshotAsync(command.Items, tenantIdObj)
                    : [];

                // F25: tenant declares catalog prices gross (incl. VAT, VN retail default)
                // or net (VAT added on top). Stored OrderItem.UnitPrice is ALWAYS net —
                // convert the client/product price once at this boundary so the order
                // total equals the displayed menu price in gross mode.
                bool priceIncludesVat = _shopFeatureSettingsService != null
                    && await _shopFeatureSettingsService.IsEnabledAsync(
                        tenantId, nameof(ShopFeatureSettingsDto.Price_Includes_Vat));

                // Create OrderItems using DDD factory methods — pass snapshot ProductName + VatRate.
                List<OrderItem> orderItems = [];
                foreach (var i in command.Items)
                {
                    string productName = i.ProductName;
                    decimal vatRate = i.VatRate;

                    // Backward compat: if client didn't provide snapshot, load from DB
                    if (string.IsNullOrEmpty(productName))
                    {
                        if (!productLookup.TryGetValue(i.ProductId, out Product? product))
                        {
                            throw new KeyNotFoundException(
                                $"Product {i.ProductId} not found for tenant {tenantId}. Order creation aborted — " +
                                "cannot snapshot ProductName/VatRate. Ensure the product exists before checkout " +
                                "OR provide ProductName + VatRate in the command (Phase 3 client snapshot).");
                        }
                        productName = product.Name;
                        vatRate = product.VatRate;
                    }

                    decimal netUnitPrice = VatPricing.ToNetUnitPrice(i.UnitPrice, vatRate, priceIncludesVat);
                    var orderItem = OrderItem.Create(Guid.NewGuid(), tenantIdObj, orderId, i.ProductId, i.Quantity, netUnitPrice, productName, vatRate);
                    // CAFE TAKE-AWAY W1-4 (FR-B5): note per-item từ QuickSheet chips
                    // ("Size L, ít đường, ít đá...") — domain method có sẵn (OrderItem.Notes)
                    if (!string.IsNullOrWhiteSpace(i.Notes))
                    {
                        orderItem.UpdateItemNotes(i.Notes, null);
                    }
                    orderItems.Add(orderItem);
                }

                // Create Order using DDD factory method.
                // customerId: when the checkout is performed by a logged-in customer (KhachLink
                // sends command.CustomerId from localStorage), pass it so the order is linked to
                // the Customer entity and appears in /api/customerorders history.
                // For anonymous/guest checkout, CustomerId is null — only CustomerDeviceId is set.
                // Previously command.CustomerDeviceId (Guid) was passed as customerId, causing
                // FK_Orders_Customers_CustomerId violations for guest checkout (no Customer row exists).
                // Bucket A feature fix (approved 2026-07-07): pass null customerId, set device id separately.
                Guid? customerId = command.CustomerId;

                // Bug 1a fix (2026-07-17): Validate CustomerId exists in DB before passing to Order.Create.
                // If Customer entity doesn't exist (e.g., user logged in via OAuth but no Customer row was
                // created), set CustomerId to null to avoid FK_Orders_Customers_CustomerId violation.
                // Order will still be created and linked via CustomerDeviceId for order history.
                if (customerId.HasValue && _dbContext != null)
                {
                    bool customerExists = await _dbContext.Customers
                        .AnyAsync(c => c.Id == customerId.Value);
                    if (!customerExists)
                    {
                        _logger.LogWarning(
                            "Checkout: CustomerId {CustomerId} not found in DB — falling back to guest mode (CustomerId=null). " +
                            "Order will be linked via CustomerDeviceId only.",
                            customerId.Value);
                        customerId = null;
                    }
                }

                Order order = Order.Create(orderId, tenantIdObj, customerId, orderItems);
                order.SetCustomerDeviceId(command.CustomerDeviceId.ToString());

                // CC-S1: Set order type (DINEIN/TAKEAWAY/DELIVERY) from checkout selection.
                // When DELIVERY, also sets delivery address/lat/lng/shipping fee.
                // When null/empty, Order keeps default DINEIN.
                order.SetOrderType(command.OrderType, command.DeliveryAddress, command.DeliveryLat, command.DeliveryLng, command.ShippingFee);

                // Issue #195: nguồn tạo đơn (pos/checkout/booking) — resolve OrderFlowProfile theo nguồn.
                order.SetSourceType(command.SourceType);

                // Issue #195 follow-up: cọc booking đã thu — thanh toán cuối trừ đi (UI hiển thị số còn lại).
                if (command.DepositPaidAmount > 0)
                    order.SetDepositPaidAmount(command.DepositPaidAmount);

                // Bucket A feature (approved 2026-07-07): attach guest customer info if provided.
                // CustomerInfo value object is persisted via OwnsOne (columns already exist).
                if (!string.IsNullOrWhiteSpace(command.CustomerName)
                    || !string.IsNullOrWhiteSpace(command.CustomerPhone)
                    || !string.IsNullOrWhiteSpace(command.CustomerAddress))
                {
                    var info = new CustomerInfo(
                        command.CustomerName ?? string.Empty,
                        command.CustomerPhone ?? string.Empty,
                        email: string.Empty,
                        address: command.CustomerAddress);
                    order.SetCustomerInfo(info);
                }

                // Issue 4: Save customer note from checkout (cart page note input).
                if (!string.IsNullOrWhiteSpace(command.CustomerNotes))
                {
                    order.SetCustomerNotes(command.CustomerNotes.Trim());
                }

                // Campaign conversion: set tracking code from checkout (from /c/{trackingCode}).
                if (!string.IsNullOrWhiteSpace(command.TrackingCode))
                {
                    order.SetTrackingCode(command.TrackingCode.Trim());
                }

                // TRACK A T2 (spec §16.10): snapshot điểm bán — nullable pass-through.
                // Null ≡ single-outlet tenant; không force, không validate (Outlet management deferred).
                if (command.OutletId.HasValue)
                {
                    order.SetOutletId(command.OutletId);
                }

                // VS1 (venue-slots): mã chỗ ngồi free-form — nullable pass-through, normalize
                // trong domain (trim/upper/max-32). Gọi luôn cả null → SetSlotCode coalesce null.
                order.SetSlotCode(command.SlotCode);

                // TT 71/2024 (2026-10-03, RV fix): path đặt hàng thật (checkout) — tag nội bộ/ngoài.
                // Trước đây chỉ CreateOrderAsync (POS) có tag → đơn checkout IsInternalToHtx luôn null
                // → internal không bao giờ định khoản 512/612 trên production.
                await ApplyHtxInternalTagAsync(order, tenantIdObj);

                // CC-S4: Salesman referral — Gateway resolved the composite code to (salesmanId, productId)
                // before calling this. Stored on the order so SalesReferral commission can be created when
                // the order completes (OrderWorkflowService.HandleOrderCompletedAsync).
                if (command.SalesmanId.HasValue && command.ReferralProductId.HasValue
                    && !string.IsNullOrWhiteSpace(command.ReferralCode))
                {
                    order.SetSalesmanReferral(
                        command.SalesmanId.Value,
                        command.ReferralProductId.Value,
                        command.ReferralCode.Trim());
                }

                // Sprint 7: Commerce Mode snapshot — resolve mode for tenant + set Reseller pricing if applicable.
                // All fields are snapshotted at creation time (immutable for this order's financial flow).
                // R2.2: Pass SourceDomain to look up KhachLinkInstance.OwnerTenantId (Reseller tenant).
                await SnapshotCommerceModeAsync(order, tenantId, command.Items, command.SourceDomain);

                // PR-C (VIP ops flow): link session ĐỘC LẬP fee — order của khách đang trong
                // session phải tracking được trong inbox kể cả khi fee không áp. Idempotent
                // domain-side; ApplyPriorityServiceFee set lại cùng giá trị khi fee áp → no-op.
                if (command.PrioritySessionId is Guid linkSid && linkSid != Guid.Empty)
                {
                    order.LinkPrioritySession(linkSid);
                }

                // PR2D (VanAn Priority): phụ thu dịch vụ — flag ON + opt-in + config → snapshot fee.
                // Fail-safe: bất kỳ lỗi resolve nào cũng KHÔNG chặn order (log + skip fee).
                await ApplyPriorityServiceFeeIfEligibleAsync(order, tenantIdObj, command);

                // Save order + Outbox event atomically (RC-1 fix: single transaction).
                // Previously: AddAsync (SaveChangesAsync) then EnqueueAsync + SaveChangesAsync (2nd save).
                // If 2nd save failed, order was committed but Outbox event was lost → sync never runs.
                //
                // C1 fix (2026-09-14): stage entities FIRST (change tracker only — idempotent, same
                // instances re-saved if the strategy retries), then run BeginTransaction → SaveChanges →
                // Commit as ONE retriable unit inside the EF execution strategy. Gateway PG runs
                // NpgsqlRetryingExecutionStrategy (Phase 1 Scaling) which rejects user-initiated
                // transactions outside CreateExecutionStrategy — this broke ALL Gateway checkouts
                // from 2026-08-22 (last successful order 2026-08-21 14:41).
                Order createdOrder = await _orderRepository.AddAsyncNoSave(order);

                // Issue #195 (approved Q2): bản ghi đầu tiên của OrderStatusHistory (""→trạng thái tạo)
                // — stage cùng change tracker → commit atomic với order + outbox.
                if (_dbContext != null)
                {
                    _ = await _dbContext.OrderStatusHistories.AddAsync(
                        new OrderStatusHistory(createdOrder.TenantId, createdOrder.Id, "", createdOrder.Status.Value, "system", "order_created"));
                }

                // Sync: Enqueue OrderCreated event to Outbox for NATS → ShopERP SQLite sync
                // Gateway writes to PostgreSQL; ShopERP reads from SQLite (Owner UI).
                // Without this, ShopERP Owner cannot see orders created via Gateway (KhachLink checkout).
                if (_outboxRepository != null)
                {
                    // NF-4: resolve tenant owner for the "đơn mới" push — the ShopERP consumer
                    // reads OwnerCustomerId from the payload (SQLite Tenants row may be stale).
                    // Best-effort: a lookup failure must never block order creation.
                    Guid? ownerCustomerId = null;
                    try
                    {
                        if (_dbContext != null)
                        {
                            ownerCustomerId = await _dbContext.Tenants
                                .Where(t => t.Id == tenantIdObj)
                                .Select(t => t.OwnerCustomerId)
                                .FirstOrDefaultAsync();
                        }
                    }
                    catch (Exception ownerEx)
                    {
                        _logger.LogWarning(ownerEx, "Checkout: could not resolve OwnerCustomerId for tenant {TenantId} — owner push will be skipped", tenantId);
                    }

                    // CAFE TAKE-AWAY W3-1 (D1): mã lấy đồ — sinh cho TAKEAWAY orders (app layer,
                    // không đụng Order/domain). Fail-open: lỗi sinh mã không chặn order.
                    string? pickupCode = null;
                    if (_pickupCodeService != null
                        && string.Equals(createdOrder.OrderType, "TAKEAWAY", StringComparison.OrdinalIgnoreCase))
                    {
                        try
                        {
                            pickupCode = await _pickupCodeService.GetOrCreateCodeAsync(
                                createdOrder.TenantId.Value, createdOrder.Id);
                        }
                        catch (Exception pickupEx)
                        {
                            _logger.LogWarning(pickupEx, "PickupCode generation failed for order {OrderId} — bỏ qua mã lấy đồ", createdOrder.Id);
                        }
                    }

                    var orderCreatedEvent = new
                    {
                        EventId = Guid.NewGuid(),
                        OrderId = createdOrder.Id,
                        TenantId = createdOrder.TenantId.Value,
                        CustomerId = createdOrder.CustomerId,
                        // NF-4: role fan-out fields — owner push on ShopERP; salesman referral
                        // fields keep the SQLite replica attributable for completed-order pushes.
                        OwnerCustomerId = ownerCustomerId,
                        SalesmanId = createdOrder.SalesmanId,
                        ReferralProductId = createdOrder.ReferralProductId,
                        ReferralCode = createdOrder.ReferralCode,
                        CustomerDeviceId = createdOrder.CustomerDeviceId ?? string.Empty,
                        Status = createdOrder.Status.Value,
                        TotalAmount = createdOrder.TotalAmount,
                        SubTotal = createdOrder.SubTotal,
                        TotalVatAmount = createdOrder.TotalVatAmount,
                        PaymentStatus = createdOrder.PaymentStatus,
                        // TT 71 (2026-10-03, RV fix): sync IsInternalToHtx → SQLite mirror — subscriber
                        // sinh bút toán từ SQLite, thiếu flag → nội bộ (512/612) không bao giờ kích hoạt.
                        IsInternalToHtx = createdOrder.IsInternalToHtx,
                        // TRACK A T2: sync OutletId → SQLite mirror (replica fidelity — subscriber
                        // đọc defensive TryGetProperty, null cũng hợp lệ).
                        OutletId = createdOrder.OutletId,
                        // VS1: sync SlotCode → SQLite mirror cho status board/kitchen badge.
                        SlotCode = createdOrder.SlotCode,
                        OrderType = createdOrder.OrderType ?? "DineIn",
                        // Issue #195: sync SourceType → SQLite mirror + PG sync payload.
                        SourceType = createdOrder.SourceType,
                        // Issue #195 follow-up: cọc booking đã thu — sync để UI hiển thị số còn lại.
                        DepositPaidAmount = createdOrder.DepositPaidAmount,
                        // CC-S2 fix (Issue #2): include delivery fields in Outbox event so ShopERP
                        // subscriber can call SetOrderType with full delivery info (address, lat/lng
                        // for shipper distance calculation). Previously missing → DELIVERY orders
                        // synced to SQLite lost delivery address + coordinates.
                        DeliveryAddress = createdOrder.DeliveryAddress,
                        DeliveryLat = createdOrder.DeliveryLat,
                        DeliveryLng = createdOrder.DeliveryLng,
                        ShippingFee = createdOrder.ShippingFee,
                        OrderDate = createdOrder.OrderDate,
                        CreatedAt = createdOrder.CreatedAt,
                        TrackingCode = createdOrder.TrackingCode,
                        // Bug 2 fix: include CustomerNotes in payload so ShopERP SQLite sync preserves notes.
                        // Without this, notes set at KhachLink checkout are lost when order syncs PG→SQLite.
                        CustomerNotes = createdOrder.CustomerNotes ?? "",
                        // CAFE TAKE-AWAY W3-1 (D1): mã lấy đồ cho TAKEAWAY — ShopERP seller board (W2) đọc từ đây
                        PickupCode = pickupCode,
                        // F9b/F9c (QC 2026-12-25): sync priority session + fee snapshot cả 2 chiều —
                        // trước đây payload thiếu → replica mất link session/fee (POS order lên PG
                        // trắng customer context; đơn checkout xuống SQLite mất link cho inbox).
                        PrioritySessionId = createdOrder.PrioritySessionId,
                        PriorityServiceFee = createdOrder.PriorityServiceFee,
                        PriorityServiceFeeConfigVersion = createdOrder.PriorityServiceFeeConfigVersion,
                        CustomerInfo = new
                        {
                            FullName = createdOrder.CustomerInfo?.FullName ?? "",
                            PhoneNumber = createdOrder.CustomerInfo?.PhoneNumber ?? "",
                            Email = createdOrder.CustomerInfo?.Email ?? "",
                            Address = createdOrder.CustomerInfo?.Address ?? ""
                        },
                        Items = createdOrder.Items.Select(i => new
                        {
                            ItemId = i.Id,
                            ProductId = i.ProductId,
                            // RC-7: ProductName is now snapshot at creation — no "Unknown" fallback needed.
                            ProductName = i.ProductName,
                            Quantity = i.Quantity,
                            UnitPrice = i.UnitPrice,
                            TotalAmount = i.TotalAmount,
                            VatRate = i.VatRate
                        }).ToList()
                    };

                    string eventData = System.Text.Json.JsonSerializer.Serialize(orderCreatedEvent);
                    var outboxEvent = new OutboxEvent(
                        createdOrder.TenantId,
                        new ElectronicInvoiceId(Guid.Empty),
                        "OrderCreated",
                        eventData,
                        routingKey,
                        correlationId: createdOrder.Id);  // VALCN v2.0 Phase 1 — trace root
                    await _outboxRepository.EnqueueAsync(outboxEvent);
                    _logger.LogInformation("Enqueued OrderCreated event to Outbox for order {OrderId}", createdOrder.Id);
                }
                else
                {
                    _logger.LogWarning("OutboxRepository not available — OrderCreated event for order {OrderId} not persisted", createdOrder.Id);
                }

                // Single SaveChangesAsync commits both order + outbox event atomically.
                // C1 fix (2026-09-14): wrapped in the execution strategy — see comment above.
                async Task CommitAtomicallyAsync()
                {
                    using Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction transaction =
                        await _orderRepository.BeginTransactionAsync();
                    if (_dbContext != null)
                    {
                        await _dbContext.SaveChangesAsync();
                    }
                    await transaction.CommitAsync();
                }

                if (_dbContext != null)
                {
                    await _dbContext.ExecuteAtomicAsync(CommitAtomicallyAsync);
                }
                else
                {
                    await CommitAtomicallyAsync();
                }

                _logger.LogInformation("Created order {OrderId} from Gateway command", createdOrder.Id);

                await NotifyOwnerOrderCreatedAsync(createdOrder);

                return createdOrder;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error creating order from Gateway command");
                throw;
            }
        }

        /// <summary>
        /// RC-7: Load Product entities for all distinct ProductIds in the command to snapshot
        /// ProductName + VatRate into OrderItem. Uses IProductRepository when available (preferred —
        /// tenant-filtered). Falls back to IVanAnDbContext.Products query when repository is null
        /// but DbContext is available. Returns empty dictionary when neither is wired (legacy tests).
        /// </summary>
        private async Task<Dictionary<Guid, Product>> LoadProductsForSnapshotAsync(
            List<OrderItemRequest> items, TenantId tenantIdObj)
        {
            if (items.Count == 0) return [];

            HashSet<Guid> productIds = items.Select(i => i.ProductId).ToHashSet();

            // Path A: IProductRepository (preferred — explicit tenant filter via GetByIdAsync).
            if (_productRepository != null)
            {
                var lookup = new Dictionary<Guid, Product>();
                foreach (Guid pid in productIds)
                {
                    Product? product = await _productRepository.GetByIdAsync(new ProductId(pid), tenantIdObj);
                    if (product != null) lookup[pid] = product;
                }
                return lookup;
            }

            // Path B: IVanAnDbContext (fallback — global query filter applies tenant scope).
            if (_dbContext != null)
            {
                List<Product> products = await _dbContext.Products
                    .Where(p => productIds.Contains(p.Id))
                    .ToListAsync();
                return products.ToDictionary(p => p.Id);
            }

            // Path C: neither wired (legacy unit tests without product snapshot) — return empty.
            _logger.LogWarning("LoadProductsForSnapshotAsync: neither IProductRepository nor IVanAnDbContext available — OrderItem ProductName/VatRate will use factory defaults");
            return [];
        }

        /// <summary>
        /// Sprint 7: Commerce Mode snapshot — resolves effective mode for tenant at order creation time.
        /// If Reseller: queries ProductCostPrice per item, calculates CostPrice/SellPrice/Margin,
        /// gets default rates (PlatformFeeRate, CommunityFundRate, DeliveryFee), and calls SetResellerPricing.
        /// If Marketplace: no-op (Order.CommerceMode defaults to Marketplace).
        /// All fields are snapshotted — immutable for this order's financial flow (WalletService reads them at COD/external payment).
        /// R2.2: sourceDomain — KhachLink instance domain, used to look up KhachLinkInstance.OwnerTenantId (Reseller tenant).
        /// </summary>
        // internal for VanAn.Core.Tests (InternalsVisibleTo) — CC-RC cards 04/05 coverage.
        internal async Task SnapshotCommerceModeAsync(Order order, Guid tenantId, List<OrderItemRequest> items, string? sourceDomain = null)
        {
            // If CommerceModeService not wired (unit tests, legacy), skip — order stays Marketplace (default).
            if (_commerceModeService == null)
            {
                _logger.LogDebug("SnapshotCommerceModeAsync: ICommerceModeService not available — order stays Marketplace (default)");
                return;
            }

            try
            {
                var mode = await _commerceModeService.ResolveModeForTenantAsync(tenantId);

                // VALCN v2.0 Phase 2: Marketplace branch — feature-flagged (default OFF = existing no-op behavior)
                if (mode != CommerceMode.Reseller)
                {
                    // When ValcnV2_PlatformFee is ON: set PlatformFeeRate + PlatformFeeAmount on Marketplace orders.
                    // When OFF (default): existing behavior (no-op, PlatformFeeRate/Amount remain null).
                    if (_featureFlagService != null
                        && await _featureFlagService.IsEnabledAsync("ValcnV2_PlatformFee"))
                    {
                        var marketplaceRate = await GetPlatformFeeRateAsync(tenantId);
                        order.SetMarketplacePlatformFee(marketplaceRate);
                        _logger.LogInformation(
                            "SnapshotCommerceModeAsync: Order {OrderId} Marketplace PlatformFee ON — Rate={Rate} Amount={Amount}",
                            order.Id, marketplaceRate, order.PlatformFeeAmount);
                    }
                    return;
                }

                if (_dbContext == null)
                {
                    _logger.LogWarning("SnapshotCommerceModeAsync: Reseller mode but IVanAnDbContext not available — cannot query ProductCostPrice. Order will have null Reseller fields.");
                    return;
                }

                // Query ProductCostPrice for each product in the order (cross-tenant — IgnoreQueryFilters)
                var productIds = items.Select(i => i.ProductId).Distinct().ToList();
                var tenantIdValue = new TenantId(tenantId);

                var costPriceLookup = await _dbContext.ProductCostPrices
                    .IgnoreQueryFilters()
                    .AsNoTracking()
                    .Where(p => p.TenantId == tenantIdValue && productIds.Contains(p.ProductId))
                    .ToDictionaryAsync(p => p.ProductId, p => p.CostPrice);

                // CC-RC (card 04): missing ProductCostPrice rows contribute 0đ → margin overstated
                // silently. Detect explicitly: warn always, block when strict setting ON.
                var missingProductIds = productIds.Where(id => !costPriceLookup.ContainsKey(id)).ToList();
                if (missingProductIds.Count > 0)
                {
                    _logger.LogWarning(
                        "SnapshotCommerceModeAsync: Order {OrderId} Reseller — {Count} products missing ProductCostPrice: {Ids}. CostPrice understated → margin overstated.",
                        order.Id, missingProductIds.Count, string.Join(",", missingProductIds));

                    if (await GetBoolSettingAsync(KeyResellerRequireCostPrice))
                        throw new ResellerPricingException(
                            $"Reseller order requires ProductCostPrice for all items — missing {missingProductIds.Count} product(s): {string.Join(",", missingProductIds)}");
                }

                // Calculate total CostPrice = sum(qty × costPrice per product)
                decimal totalCostPrice = 0m;
                foreach (var item in items)
                {
                    if (costPriceLookup.TryGetValue(item.ProductId, out var cp))
                        totalCostPrice += item.Quantity * cp;
                }

                // SellPrice = order.TotalAmount (what customer pays for products — SubTotal + VAT)
                decimal sellPrice = order.TotalAmount;
                decimal platformMargin = sellPrice - totalCostPrice;

                // CC-RC (card 04): negative margin = anomaly (cost > sell) — always flag for review.
                if (platformMargin < 0m)
                {
                    _logger.LogWarning(
                        "SnapshotCommerceModeAsync: Order {OrderId} Reseller negative margin {Margin} (SellPrice={SellPrice} CostPrice={CostPrice}) — flagging for review",
                        order.Id, platformMargin, sellPrice, totalCostPrice);
                    if (_fraudFlagService != null)
                    {
                        try
                        {
                            await _fraudFlagService.CreateFlagAsync(
                                tenantId,
                                FraudEntityType.Order,
                                order.Id,
                                null,
                                FraudFlagType.HighRiskScore,
                                80,
                                $"{{\"reason\":\"negative_margin\",\"margin\":{platformMargin}}}",
                                $"Reseller order {order.Id} has negative platform margin ({platformMargin:N0}đ) — cost price likely misconfigured.");
                        }
                        catch (Exception fex)
                        {
                            _logger.LogWarning(fex, "SnapshotCommerceModeAsync: failed to create fraud flag for order {OrderId}", order.Id);
                        }
                    }
                }

                // Get default rates (PlatformFeeRate, CommunityFundRate, DeliveryFee) from SystemSetting
                var (platformFeeRate, communityFundRate, deliveryFee) = await _commerceModeService.GetDefaultRatesAsync();

                // R2.2: Look up KhachLinkInstance by source domain to get OwnerTenantId (Reseller tenant).
                // The Reseller tenant issues VAT to the customer — distinct from TenantId (supplier).
                // CC-RC (card 05): fallback chain — domain → Reseller_FallbackOwnerTenantId → platform
                // tenant. Trong BOM Cấp 1 platform là reseller mặc định; null chỉ khi cả 3 tầng fail.
                Guid? ownerTenantId = null;
                string? ownerSource = null;
                if (!string.IsNullOrWhiteSpace(sourceDomain))
                {
                    var normalizedDomain = sourceDomain.Trim().ToLowerInvariant();
                    var kli = await _dbContext.KhachLinkInstances
                        .IgnoreQueryFilters()
                        .AsNoTracking()
                        .FirstOrDefaultAsync(k => k.CustomDomain == normalizedDomain && k.IsActive);

                    if (kli?.OwnerTenantId != null && kli.OwnerTenantId.Value != Guid.Empty)
                    {
                        ownerTenantId = kli.OwnerTenantId.Value;
                        ownerSource = "domain";
                        _logger.LogInformation(
                            "SnapshotCommerceModeAsync: Order {OrderId} Reseller OwnerTenantId={OwnerTenantId} resolved from domain {Domain}",
                            order.Id, ownerTenantId, normalizedDomain);
                    }
                }

                if (ownerTenantId == null)
                {
                    var fallbackRaw = await GetSystemSettingRawAsync(KeyResellerFallbackOwnerTenantId);
                    if (Guid.TryParse(fallbackRaw, out var fallbackId) && fallbackId != Guid.Empty)
                    {
                        ownerTenantId = fallbackId;
                        ownerSource = KeyResellerFallbackOwnerTenantId;
                    }
                }

                if (ownerTenantId == null)
                {
                    ownerTenantId = await GetPlatformAccountingTenantIdAsync();
                    if (ownerTenantId != null)
                        ownerSource = "PlatformAccountingTenantId";
                }

                if (ownerTenantId == null)
                {
                    _logger.LogError(
                        "SnapshotCommerceModeAsync: Order {OrderId} Reseller — OwnerTenantId unresolved after fallback chain (domain={Domain}) — reseller bookset will be skipped",
                        order.Id, sourceDomain);
                    if (await GetBoolSettingAsync(KeyResellerRequireOwnerTenant))
                        throw new ResellerPricingException(
                            $"Reseller order {order.Id} requires an owner tenant — no KhachLinkInstance mapping, Reseller_FallbackOwnerTenantId, or PlatformAccountingTenantId configured.");
                }
                else if (ownerSource != "domain")
                {
                    _logger.LogInformation(
                        "SnapshotCommerceModeAsync: Order {OrderId} Reseller OwnerTenantId={OwnerTenantId} resolved via {Source} (domain={Domain})",
                        order.Id, ownerTenantId, ownerSource, sourceDomain);
                }

                // Snapshot all Reseller pricing fields on the order
                order.SetResellerPricing(totalCostPrice, sellPrice, platformMargin, deliveryFee, platformFeeRate, communityFundRate, ownerTenantId);

                _logger.LogInformation(
                    "SnapshotCommerceModeAsync: Order {OrderId} snapshotted as Reseller — CostPrice={CostPrice} SellPrice={SellPrice} Margin={Margin} DeliveryFee={DeliveryFee} PlatformFeeRate={PlatformFeeRate} CommunityFundRate={CommunityFundRate} OwnerTenantId={OwnerTenantId}",
                    order.Id, totalCostPrice, sellPrice, platformMargin, deliveryFee, platformFeeRate, communityFundRate, ownerTenantId);
            }
            catch (ResellerPricingException)
            {
                // CC-RC (cards 04/05): strict-mode validation must propagate — checkout rejects
                // the order instead of silently creating a mispriced Reseller order.
                throw;
            }
            catch (Exception ex)
            {
                // Non-fatal: if snapshot fails, order stays Marketplace (default) — financial flow degrades gracefully.
                // Logged as Error so admin can investigate — but order creation should not fail due to commerce mode snapshot issue.
                _logger.LogError(ex, "SnapshotCommerceModeAsync: Failed to snapshot commerce mode for order {OrderId} tenant {TenantId} — order stays Marketplace (default)", order.Id, tenantId);
            }
        }

        /// <summary>
        /// PR2D (VanAn Priority service fee): áp phụ thu khi ĐỦ 3 điều kiện —
        /// (1) tenant flag Priority_Enabled ON, (2) khách opt-in (command signal hoặc
        /// Customer.PriorityEnabled PR1D), (3) tenant có TenantPriorityConfig đang hiệu lực.
        /// Thiếu bất kỳ điều nào → order totals byte-identical (không fee, không snapshot).
        /// Fail-safe: mọi lỗi resolve đều catch + log — KHÔNG chặn order creation.
        /// </summary>
        private async Task ApplyPriorityServiceFeeIfEligibleAsync(Order order, TenantId tenantId, CreateOrderCommand command)
        {
            if (_priorityConfigService == null)
            {
                return; // service not wired (unit tests / legacy scope) — no fee path.
            }

            try
            {
                // Opt-in resolution (card §4.3 step 2): command flag hoặc Customer.PriorityEnabled.
                // Fallback an toàn: không có signal priority → không phụ thu.
                bool optedIn = command.CustomerPriorityOptIn;
                // F9a (QC 2026-12-25): order đã link priority session ⇒ khách chắc chắn opt-in —
                // session chỉ tồn tại khi check-in thành công, mà check-in gate đã require opt-in
                // server-side. Không phụ thuộc replica Customers.PriorityEnabled (SQLite replica
                // không sync flag này → POS order của khách VIP trước đây không bao giờ thu được phí).
                if (!optedIn && order.PrioritySessionId is Guid linkedSid && linkedSid != Guid.Empty)
                {
                    optedIn = true;
                }
                if (!optedIn && order.CustomerId.HasValue && _dbContext != null)
                {
                    optedIn = await _dbContext.Customers
                        .Where(c => c.Id == order.CustomerId.Value)
                        .Select(c => c.PriorityEnabled == true)
                        .FirstOrDefaultAsync();
                }
                if (!optedIn)
                {
                    return;
                }

                bool flagOn = _shopFeatureSettingsService != null
                    && await _shopFeatureSettingsService.IsEnabledAsync(
                        tenantId.Value, nameof(VanAn.Shared.Services.ShopFeatureSettingsDto.Priority_Enabled));

                var resolution = await _priorityConfigService.ResolveAndComputeAsync(
                    tenantId, order.OrderDate, order.SubTotal, order.DiscountAmount, flagOn);

                if (resolution.Applies && resolution.ConfigVersion.HasValue)
                {
                    order.ApplyPriorityServiceFee(
                        resolution.FeeAmount, resolution.ConfigVersion.Value, order.PrioritySessionId);
                    _logger.LogInformation(
                        "Priority service fee applied: order {OrderId} tenant {TenantId} fee={Fee} configV{Version} session={SessionId}",
                        order.Id, tenantId.Value, resolution.FeeAmount, resolution.ConfigVersion, order.PrioritySessionId);
                }
                else if (order.PrioritySessionId is not null)
                {
                    // F9 observability (QC 2026-12-25): order link session mà fee không áp — trước
                    // đây skip im lặng, quán mất tiền không hay biết. Lý do thường gặp: chưa xác
                    // nhận checklist kế toán trưởng (PR3A blocking gate) hoặc tenant flag off.
                    _logger.LogWarning(
                        "Priority service fee NOT applied despite linked session: order {OrderId} tenant {TenantId} session={SessionId} flagOn={FlagOn} — kiểm tra accountant confirmation/config",
                        order.Id, tenantId.Value, order.PrioritySessionId, flagOn);
                }
            }
            catch (Exception ex)
            {
                // Fail-safe: fee resolve lỗi KHÔNG chặn tạo đơn (giống SnapshotCommerceModeAsync).
                _logger.LogError(ex,
                    "ApplyPriorityServiceFeeIfEligibleAsync: fee resolve failed for order {OrderId} tenant {TenantId} — order continues without fee",
                    order.Id, tenantId.Value);
            }
        }

        /// <summary>
        /// VALCN v2.0 Phase 2: Get per-tenant PlatformFeeRate with fallback to global SystemSetting.
        /// Per-tenant: ShopFeatureSettingsEntity.PlatformFeeRate (Phase 1 field, default 5%).
        /// Fallback: CommerceModeService.GetDefaultRatesAsync() — global DefaultPlatformFeeRate (default 30%).
        /// </summary>
        private async Task<decimal> GetPlatformFeeRateAsync(Guid tenantId)
        {
            // Per-tenant rate from ShopFeatureSettings (Phase 1 field)
            if (_shopFeatureSettingsService != null)
            {
                try
                {
                    var settings = await _shopFeatureSettingsService.GetSettingsAsync(tenantId);
                    if (settings.PlatformFeeRate.HasValue)
                    {
                        return settings.PlatformFeeRate.Value;
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "GetPlatformFeeRateAsync: Failed to read per-tenant PlatformFeeRate for tenant {TenantId}. Falling back to global.", tenantId);
                }
            }

            // Fallback: global SystemSetting DefaultPlatformFeeRate (existing, default 30%)
            if (_commerceModeService != null)
            {
                var (globalRate, _, _) = await _commerceModeService.GetDefaultRatesAsync();
                return globalRate;
            }

            // Ultimate fallback: 5% per BOM v2.0
            return 0.05m;
        }

        /// <summary>
        /// Phase 3.5: MarkPaidAsync — sets order status=Paid + optionally enqueues OrderPaymentConfirmed Outbox event.
        /// Called by Gateway WebhookController (enqueuePaymentConfirmedEvent=true) → NATS → ShopERP PaymentConfirmedSubscriber.
        /// Does NOT create accounting entries (those are created by ShopERP subscriber via GenerateAccountingEntriesAsync).
        /// Idempotent: second call for same orderId returns without duplicate action.
        /// </summary>
        public async Task MarkPaidAsync(Guid orderId, Guid tenantId, string transactionId, bool enqueuePaymentConfirmedEvent = false, CancellationToken cancellationToken = default)
        {
            TenantId tenantIdObj = new(tenantId);
            OrderId orderIdObj = new(orderId);

            Order? order = await _orderRepository.GetByIdAsync(orderIdObj, tenantIdObj);

            if (order == null)
            {
                _logger.LogWarning("MarkPaidAsync: Order {OrderId} not found for tenant {TenantId}", orderId, tenantId);
                throw new KeyNotFoundException($"Order {orderId} not found for tenant {tenantId}");
            }

            // Idempotency guard: if already paid, do not enqueue duplicate event
            if (order.PaymentStatus == "Paid")
            {
                _logger.LogInformation("MarkPaidAsync: Order {OrderId} already paid (idempotent noop)", orderId);
                return;
            }

            // 1. Mark order as paid (Domain method)
            order.ConfirmPayment(transactionId, order.PaymentMethod ?? PaymentMethodConstants.Cash);

            // PA-10 (FR-9): cấp số biên lai local TRƯỚC SaveChanges — sequence increment +
            // order.LocalReceiptNumber nằm trong cùng change tracker → commit atomic
            // (order paid + số đã dùng cùng commit → rollback không đốt số → gap-free).
            if (_localReceiptNumberService != null)
            {
                await _localReceiptNumberService.StageReceiptNumberAsync(order, cancellationToken);
            }

            await _orderRepository.UpdateAsync(order);
            await _orderRepository.SaveChangesAsync();

            // 2. Enqueue OrderPaymentConfirmed Outbox event (if requested by Gateway webhook)
            if (enqueuePaymentConfirmedEvent && _outboxRepository != null)
            {
                // Phase 3.5: Lookup ShopInstanceId for routing key
                string? routingKey = null;
                if (_dbContext != null)
                {
                    var shopInstanceId = await _dbContext.Tenants
                        .IgnoreQueryFilters()
                        .Where(t => t.Id == tenantIdObj && t.ShopInstanceId.HasValue)
                        .Select(t => t.ShopInstanceId!.Value)
                        .FirstOrDefaultAsync(cancellationToken);
                    if (shopInstanceId != Guid.Empty)
                        routingKey = shopInstanceId.ToString();
                }

                var paymentConfirmedEvent = new
                {
                    EventId = Guid.NewGuid(),
                    OrderId = order.Id,
                    TenantId = tenantId,
                    TransactionId = transactionId,
                    PaymentMethod = order.PaymentMethod ?? PaymentMethodConstants.Cash,
                    PaidAt = DateTime.UtcNow,
                    // PA-10: receipt mirror → central CellReceipts upsert (null trên non-cell).
                    LocalReceiptNumber = order.LocalReceiptNumber,
                    CellCode = _localReceiptNumberService?.CellCode
                };

                string eventData = System.Text.Json.JsonSerializer.Serialize(paymentConfirmedEvent);
                var outboxEvent = new OutboxEvent(
                    tenantIdObj,
                    new ElectronicInvoiceId(Guid.Empty),
                    "OrderPaymentConfirmed",
                    eventData,
                    routingKey);
                await _outboxRepository.EnqueueAsync(outboxEvent);
                await _orderRepository.SaveChangesAsync();
                _logger.LogInformation("MarkPaidAsync: Enqueued OrderPaymentConfirmed event for order {OrderId}, routingKey={RoutingKey}", orderId, routingKey ?? "(none)");
            }

            // 3. Broadcast SignalR PaymentConfirmed notification (best-effort — customer sees "Paid" immediately)
            if (_orderNotificationService != null)
            {
                _ = _orderNotificationService.NotifyPaymentConfirmedAsync(order.Id, tenantId, transactionId);
            }

            _logger.LogInformation("MarkPaidAsync: Order {OrderId} marked as Paid", orderId);
        }

        /// <summary>
        /// Sprint B: Payment confirmation — triggers accounting entry generation
        /// Called by WebhookController after bank/VietQR confirms payment.
        /// Idempotent: second call for same orderId returns without creating duplicate entries.
        /// TT 152/2025/TT-BTC: doanh thu ghi nhận theo thực thu (cash-basis accounting).
        /// Phase 3.5: Now a backward-compat wrapper — calls MarkPaidAsync (no event) + GenerateAccountingEntriesAsync.
        /// POS Payment.razor uses this (entries created locally in SQLite, no NATS event needed).
        /// </summary>
        public async Task ConfirmPaymentAsync(Guid orderId, Guid tenantId, string transactionId, CancellationToken cancellationToken = default)
        {
            TenantId tenantIdObj = new(tenantId);
            OrderId orderIdObj = new(orderId);

            // Phase 3.5: Check idempotency BEFORE calling MarkPaidAsync.
            // If order is already Paid, this is a duplicate call → skip entirely (no MarkPaid, no accounting).
            Order? existingOrder = await _orderRepository.GetByIdAsync(orderIdObj, tenantIdObj, cancellationToken);
            if (existingOrder == null)
            {
                _logger.LogWarning("ConfirmPaymentAsync: Order {OrderId} not found for tenant {TenantId}", orderId, tenantId);
                throw new KeyNotFoundException($"Order {orderId} not found for tenant {tenantId}");
            }

            if (existingOrder.PaymentStatus == "Paid")
            {
                _logger.LogInformation("ConfirmPaymentAsync: Order {OrderId} already paid (idempotent noop)", orderId);
                return;
            }

            // Phase 3.5: Delegate to MarkPaidAsync (no Outbox event — POS creates entries locally)
            await MarkPaidAsync(orderId, tenantId, transactionId, enqueuePaymentConfirmedEvent: false, cancellationToken);

            // Reload order with Items + Product for COGS calculation (C-3: use actual CostPrice)
            Order? orderWithItems = await _orderRepository.GetByIdWithIncludesAsync(orderId, cancellationToken);
            if (orderWithItems == null) return;
            Order accountingOrder = orderWithItems;

            // Generate accounting entries (Revenue + COGS) — only after payment confirmed
            // W2-T6: Skip if Accounting_Sync_Enabled toggle is OFF for this tenant
            bool accountingEnabled = true;
            if (_shopFeatureSettingsService != null)
            {
                try
                {
                    accountingEnabled = await _shopFeatureSettingsService.IsEnabledAsync(
                        tenantId,
                        nameof(ShopFeatureSettingsDto.Accounting_Sync_Enabled));
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "ConfirmPaymentAsync: Failed to fetch Accounting_Sync_Enabled toggle for tenant {TenantId} — defaulting to ON", tenantId);
                }
            }

            if (accountingEnabled)
            {
                // ISSUE #5 FIX: Wrap accounting entry generation in try-catch.
                // Order status is already saved as Paid. Accounting entries are
                // secondary — if they fail, the payment confirmation should still succeed.
                try
                {
                    // W4/C2 (M8): ghi nhận payment event theo transactionId (idempotent) → entries per-payment.
                    // Fallback legacy nếu chưa có accounting context (transient payment vẫn post được).
                    decimal depC2 = accountingOrder.DepositPaidAmount > 0
                        ? Math.Min(accountingOrder.DepositPaidAmount, accountingOrder.SubTotal - accountingOrder.DiscountAmount)
                        : 0m;
                    var paymentC2 = await RecordOrderPaymentAsync(accountingOrder,
                        accountingOrder.TotalAmount - depC2, accountingOrder.PaymentMethod,
                        transactionId, cancellationToken: cancellationToken);
                    await GenerateForPaymentAsync(accountingOrder, paymentC2!, tenantIdObj);
                }
                catch (Exception ex) when (ex is not KeyNotFoundException)
                {
                    if (_outboxRepository != null)
                    {
                        try
                        {
                            var postingIntentPayload = new
                            {
                                orderId,
                                tenantId,
                                transactionId,
                                paymentMethod = accountingOrder.PaymentMethod,
                                totalAmount = accountingOrder.TotalAmount,
                                subTotal = accountingOrder.SubTotal,
                                discountAmount = accountingOrder.DiscountAmount,
                                totalVatAmount = accountingOrder.TotalVatAmount,
                                depositPaidAmount = accountingOrder.DepositPaidAmount,
                                orderDate = accountingOrder.OrderDate,
                                schemaVersion = 1,
                                status = "Pending",
                                reason = "CentralizedAccountingUnreachable",
                                occurredAt = DateTime.UtcNow
                            };
                            string eventData = System.Text.Json.JsonSerializer.Serialize(postingIntentPayload);
                            var postingIntentEvent = new OutboxEvent(
                                tenantIdObj,
                                new ElectronicInvoiceId(Guid.Empty),
                                "AccountingPostingRequested",
                                eventData,
                                correlationId: orderId);
                            await _outboxRepository.EnqueueAsync(postingIntentEvent, cancellationToken);
                            await _orderRepository.SaveChangesAsync(cancellationToken);
                            _logger.LogWarning("ConfirmPaymentAsync: Persisted durable AccountingPostingRequested intent for order {OrderId}", orderId);
                        }
                        catch (Exception intentEx)
                        {
                            _logger.LogError(intentEx, "ConfirmPaymentAsync: Failed to persist AccountingPostingRequested intent for order {OrderId}", orderId);
                        }
                    }
                    else
                    {
                        _logger.LogError("ConfirmPaymentAsync: OutboxRepository unavailable — accounting divergence for order {OrderId} is not durable", orderId);
                    }

                    _logger.LogError(ex, "ConfirmPaymentAsync: Accounting entry generation failed for order {OrderId} — order is already marked Paid. Accounting entries will be retried from durable posting intent when available.", orderId);
                }
            }
            else
            {
                _logger.LogInformation("ConfirmPaymentAsync: Accounting sync disabled for tenant {TenantId} — skipping entry generation for order {OrderId}", tenantId, orderId);
            }

            // Sync: Enqueue OrderPaymentStatusChanged event to Outbox for SQLite→PG sync.
            // NatsSyncWorker publishes "vanan.shoperp.order.payment.status.changed" →
            // Gateway DataSyncSubscriber.SyncPaymentStatusAsync updates PostgreSQL →
            // KhachLink OrderTracking sees updated payment status.
            if (_outboxRepository != null)
            {
                var payload = new
                {
                    orderId = orderId,
                    tenantId = tenantId,
                    paymentStatus = "Paid",
                    timestamp = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ"),
                    // PA-10: receipt mirror → central CellReceipts upsert (null trên non-cell).
                    localReceiptNumber = orderWithItems.LocalReceiptNumber,
                    cellCode = _localReceiptNumberService?.CellCode
                };
                string eventData = System.Text.Json.JsonSerializer.Serialize(payload);
                var outboxEvent = new OutboxEvent(
                    tenantIdObj,
                    new ElectronicInvoiceId(Guid.Empty),
                    "OrderPaymentStatusChanged",
                    eventData);
                await _outboxRepository.EnqueueAsync(outboxEvent);
                await _orderRepository.SaveChangesAsync();
                _logger.LogInformation("Enqueued OrderPaymentStatusChanged event to Outbox for order {OrderId}", orderId);
            }
            else
            {
                _logger.LogWarning("OutboxRepository not available — OrderPaymentStatusChanged event for order {OrderId} not persisted", orderId);
            }

            _logger.LogInformation("ConfirmPaymentAsync: Payment confirmed for order {OrderId}, accounting entries generated", orderId);
        }

        /// <summary>
        /// W6/Bucket D: Public tracking — fetch by Id only (no tenant filter).
        /// OrderId is globally unique Guid. Used by KhachLink customer-facing tracking page.
        /// Reuses GetByIdWithIncludesAsync (fetches by Id only, includes Items+Product+Customer).
        /// </summary>
        public async Task<Order?> GetOrderByIdForPublicTrackingAsync(Guid orderId, CancellationToken cancellationToken = default)
        {
            // Use IgnoreQueryFilters variant — public endpoint has no JWT/tenant context.
            // Safe: PublicOrderTrackingDto strips all sensitive fields before returning to client.
            return await _orderRepository.GetByIdWithIncludesIgnoreFiltersAsync(orderId, cancellationToken);
        }
    }
}
