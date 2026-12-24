using Microsoft.AspNetCore.Authorization;
using VanAn.Shared.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using VanAn.CoreHub.Commands;
using VanAn.CoreHub.Infrastructure;
using VanAn.CoreHub.Services;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Common;
using VanAn.Shared.DTOs;

namespace VanAn.Gateway.Controllers
{
    [ApiController]
    [Route("api/public/orders")]
    [AllowAnonymous]
    // Phase 1 Scaling: checkout rate limit (10 req/min/IP) — prevents order spam from single IP.
    // Applied at controller level so both CreateGuestOrder and CreateCheckoutOrder are protected.
    [EnableRateLimiting("checkout")]
    public class PublicOrdersController(
        IOrderService orderService,
        ISocialCampaignService socialCampaignService,
        ITenantProvider tenantProvider,
        IVanAnDbContext? dbContext,
        IShopFeatureSettingsService? shopFeatureSettingsService,
        ISalesmanService? salesmanService,
        // Loyalty Points Integrity (Batch 4, T4.2): PG ledger read — banner shows the REAL
        // awarded points (decision D4), no more recompute.
        ILoyaltyPointLedgerService? loyaltyLedgerService,
        // CAFE TAKE-AWAY W3-1 (D1): mã lấy đồ — tra cứu cho Pickup Ticket
        IPickupCodeService? pickupCodeService,
        // PU4 (FR-PU4.3): live-only deal enforce — session Live + giá live server-side.
        ILivestreamService? livestreamService,
        // PR2D (VanAn Priority): fee preview — resolve TenantPriorityConfig replica (PG).
        VanAn.CoreHub.Services.Priority.ITenantPriorityConfigService? priorityConfigService,
        // PR-C (VIP ops flow): server-side auto-resolution active session khi tạo order.
        VanAn.Gateway.Services.Priority.IPriorityOrderSessionResolver? prioritySessionResolver,
        ILogger<PublicOrdersController> logger) : ControllerBase
    {
        private readonly IOrderService _orderService = orderService;
        private readonly ISocialCampaignService _socialCampaignService = socialCampaignService;
        private readonly ITenantProvider _tenantProvider = tenantProvider;
        private readonly IVanAnDbContext? _dbContext = dbContext;
        private readonly IShopFeatureSettingsService? _shopFeatureSettingsService = shopFeatureSettingsService;
        // CC-S4: Resolves the composite salesman referral code at checkout (Gateway-only service).
        private readonly ISalesmanService? _salesmanService = salesmanService;
        private readonly ILoyaltyPointLedgerService? _loyaltyLedgerService = loyaltyLedgerService;
        private readonly IPickupCodeService? _pickupCodeService = pickupCodeService;
        private readonly ILivestreamService? _livestreamService = livestreamService;
        private readonly VanAn.CoreHub.Services.Priority.ITenantPriorityConfigService? _priorityConfigService = priorityConfigService;
        private readonly VanAn.Gateway.Services.Priority.IPriorityOrderSessionResolver? _prioritySessionResolver = prioritySessionResolver;
        private readonly ILogger<PublicOrdersController> _logger = logger;

        [HttpPost]
        public async Task<ActionResult<Order>> CreateGuestOrder([FromBody] GuestOrderRequest request)
        {
            try
            {
                if (request == null
                    || string.IsNullOrWhiteSpace(request.TrackingCode)
                    || request.ProductId == Guid.Empty
                    || request.Quantity <= 0)
                {
                    return BadRequest(new { error = "Invalid order request" });
                }

                SocialCampaign? campaign = await _socialCampaignService.GetCampaignByTrackingCodeAsync(request.TrackingCode);
                if (campaign == null)
                {
                    return BadRequest(new { error = "Campaign not found" });
                }

                Guid customerDeviceId = Guid.TryParse(request.CustomerDeviceId, out Guid parsedId)
                    ? parsedId
                    : Guid.NewGuid();

                var command = new CreateOrderCommand
                {
                    CustomerDeviceId = customerDeviceId,
                    SourceType = "checkout", // Issue #195
                    Items =
                    [
                        new CoreHub.Commands.OrderItemRequest
                        {
                            ProductId = request.ProductId,
                            Quantity = request.Quantity,
                            UnitPrice = request.UnitPrice
                        }
                    ]
                };

                Order createdOrder = await _orderService.CreateOrderFromCommandAsync(command, campaign.TenantId.Value);

                _logger.LogInformation(
                    "Guest order {OrderId} created for campaign {TrackingCode} for tenant {TenantId}",
                    createdOrder.Id,
                    request.TrackingCode,
                    campaign.TenantId.Value);

                return Ok(createdOrder);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error creating guest order for campaign {TrackingCode}", request?.TrackingCode);
                return StatusCode(500, new { error = "Internal server error" });
            }
        }

        /// <summary>
        /// Phase 3 (Multi-VPS Checkout): Create order(s) from KhachLink checkout flow.
        /// No auth required — KhachLink is a customer-facing app.
        ///
        /// Multi-tenant grouping: if cart has items from 2 tenants, creates 2 separate orders.
        /// Client provides ProductName + VatRate snapshot — Gateway does NOT query Products table.
        /// Each order's Outbox event is routed to the correct ShopERP via ShopInstanceId routing key.
        /// </summary>
        [HttpPost("checkout")]
        public async Task<ActionResult<CheckoutResponse>> CreateCheckoutOrder([FromBody] CheckoutOrderRequest request)
        {
            try
            {
                if (request == null || request.Items == null || request.Items.Count == 0)
                {
                    return BadRequest(new { error = "Invalid checkout order request — items required" });
                }

                // Validate: each item must have TenantId + ProductName (Phase 3 client snapshot)
                var invalidItems = request.Items
                    .Where(i => i.TenantId == Guid.Empty || string.IsNullOrWhiteSpace(i.ProductName))
                    .ToList();
                if (invalidItems.Count > 0)
                {
                    return BadRequest(new
                    {
                        error = "Each checkout item must include TenantId and ProductName (Phase 3 client snapshot). " +
                                "Items missing these fields will trigger a broken product lookup."
                    });
                }

                // TIER 1 data (loaded BEFORE Tier 0): FeaturedProducts cross-check.
                // Free/Charity products must be recognised SERVER-SIDE, not only from the client flag:
                // products loaded from the ShopERP catalog (GET shoperp/api/products) have no
                // ProductType field, so a 0-price Free/Charity item arrives with IsFree=false and was
                // rejected by the Tier 0 price guard as "giá không hợp lệ" → the order could not be
                // created at all. The server is authoritative here.
                var featuredPrices = new List<(Guid ProductId, decimal DisplayPrice, string DisplayName, FeaturedProductType ProductType)>();
                var serverFreeMap = new Dictionary<Guid, bool>();
                if (_dbContext != null)
                {
                    var productIds = request.Items.Select(i => i.ProductId).Distinct().ToList();
                    var rows = await _dbContext.FeaturedProducts
                        .IgnoreQueryFilters()
                        .Where(fp => productIds.Contains(fp.ProductId) && fp.IsActive)
                        .Select(fp => new { fp.ProductId, fp.DisplayPrice, fp.DisplayName, fp.ProductType })
                        .ToListAsync();

                    featuredPrices = rows
                        .Select(r => (r.ProductId, r.DisplayPrice, r.DisplayName, r.ProductType))
                        .ToList();
                    serverFreeMap = rows.ToDictionary(r => r.ProductId, r => r.ProductType != FeaturedProductType.Paid);
                }

                // TIER 0: Sanity checks — reject obviously invalid prices/quantities instantly.
                // Protects against client bugs, DevTools manipulation, and corrupted cached data.
                // A 0 price is valid when the item is Free/Charity — either the client says so
                // (IsFree=true) or the server knows it (FeaturedProducts.ProductType != Paid).
                var sanityFailures = new List<string>();
                foreach (var item in request.Items)
                {
                    bool isFree = item.IsFree || serverFreeMap.GetValueOrDefault(item.ProductId, false);
                    if (!isFree && item.UnitPrice <= 0)
                        sanityFailures.Add($"Sản phẩm '{item.ProductName}': giá không hợp lệ (UnitPrice={item.UnitPrice}).");
                    if (item.UnitPrice < 0)
                        sanityFailures.Add($"Sản phẩm '{item.ProductName}': giá không được âm (UnitPrice={item.UnitPrice}).");
                    if (item.Quantity <= 0)
                        sanityFailures.Add($"Sản phẩm '{item.ProductName}': số lượng phải lớn hơn 0 (Quantity={item.Quantity}).");
                    if (item.VatRate < 0 || item.VatRate > 1.0m)
                        sanityFailures.Add($"Sản phẩm '{item.ProductName}': thuế suất không hợp lệ (VatRate={item.VatRate}, phải từ 0 đến 1.0).");
                }
                if (sanityFailures.Count > 0)
                {
                    _logger.LogWarning("Checkout rejected — Tier 0 sanity check failed: {Failures}", string.Join("; ", sanityFailures));
                    return BadRequest(new { error = "Dữ liệu đơn hàng không hợp lệ.", details = sanityFailures });
                }

                // PU4 (FR-PU4.3): live-only deal enforce — item đánh dấu liveOnly trong
                // pinned snapshot chỉ mua được khi session đang Live + đúng tenant.
                // livePrice là giá server-authoritative: override UnitPrice trước Tier 1
                // và skip FeaturedProducts cross-check cho các item đó (giá live ≠ giá thường).
                var livePriceApplied = new HashSet<Guid>();
                if (request.LiveSessionId.HasValue && _livestreamService != null)
                {
                    var check = await _livestreamService.CheckLiveOrderAsync(
                        request.LiveSessionId.Value,
                        request.Items.Select(i => i.ProductId));
                    var liveOnlyFailures = new List<string>();
                    foreach (var item in request.Items)
                    {
                        if (!check.LiveOnlyPrices.TryGetValue(item.ProductId, out var livePrice)) continue;
                        if (!check.SessionLive || check.SessionTenantId != item.TenantId)
                        {
                            liveOnlyFailures.Add(
                                $"Sản phẩm '{item.ProductName}': deal chỉ còn trong lúc shop đang live.");
                            continue;
                        }
                        if (livePrice.HasValue)
                        {
                            item.UnitPrice = livePrice.Value;
                            livePriceApplied.Add(item.ProductId);
                        }
                    }
                    if (liveOnlyFailures.Count > 0)
                    {
                        _logger.LogWarning("Checkout rejected — live-only deal expired/tenant mismatch: {Failures}", string.Join("; ", liveOnlyFailures));
                        return BadRequest(new { error = "Deal live đã kết thúc.", details = liveOnlyFailures });
                    }
                }

                // TIER 1: FeaturedProducts cross-check — compare client UnitPrice against
                // Gateway PG FeaturedProducts.DisplayPrice (local query, ~5ms).
                // Only applies to products that ARE in FeaturedProducts (QR-scanned products skip).
                // Tolerance: 5% — catches obvious manipulation (100k→1k) while allowing minor
                // price drift between featured time and checkout time.
                // Free/Charity products (ProductType != Paid) skip price cross-check — DisplayPrice=0 is valid.
                if (featuredPrices.Count > 0)
                {
                    var priceMismatches = new List<string>();
                    var typeMismatches = new List<string>();
                    foreach (var fp in featuredPrices)
                    {
                        var clientItem = request.Items.FirstOrDefault(i => i.ProductId == fp.ProductId);
                        if (clientItem == null) continue;

                        // Spoof guard: client claims Free/Charity but the server says Paid → reject.
                        // (The reverse — client says Paid for a Free/Charity product — is a client
                        // gap, not a spoof; the server already treats it as free, so it is allowed.)
                        bool serverIsFree = fp.ProductType != FeaturedProductType.Paid;
                        if (clientItem.IsFree && !serverIsFree)
                        {
                            typeMismatches.Add(
                                $"Sản phẩm '{fp.DisplayName}': loại sản phẩm không khớp (đơn hàng gửi Miễn phí, " +
                                "hệ thống ghi nhận Trả phí).");
                            continue;
                        }

                        // Price cross-check only for Paid products with DisplayPrice > 0.
                        // PU4: item đã áp livePrice server-side → skip (giá live ≠ giá thường by design).
                        if (fp.ProductType == FeaturedProductType.Paid && fp.DisplayPrice > 0
                            && !livePriceApplied.Contains(fp.ProductId))
                        {
                            decimal tolerance = fp.DisplayPrice * 0.05m; // 5% tolerance
                            decimal diff = Math.Abs(clientItem.UnitPrice - fp.DisplayPrice);
                            if (diff > tolerance)
                            {
                                priceMismatches.Add(
                                    $"Sản phẩm '{fp.DisplayName}': giá đã thay đổi (đơn hàng gửi {clientItem.UnitPrice:N0}đ, " +
                                    $"giá hiện tại {fp.DisplayPrice:N0}đ). Vui lòng tải lại trang để xem giá mới nhất.");
                            }
                        }
                    }
                    if (typeMismatches.Count > 0)
                    {
                        _logger.LogWarning("Checkout rejected — Tier 1 product type mismatch (possible spoof): {Mismatches}", string.Join("; ", typeMismatches));
                        return BadRequest(new { error = "Loại sản phẩm không hợp lệ.", details = typeMismatches });
                    }
                    if (priceMismatches.Count > 0)
                    {
                        _logger.LogWarning("Checkout rejected — Tier 1 price mismatch: {Mismatches}", string.Join("; ", priceMismatches));
                        return BadRequest(new { error = "Giá sản phẩm đã thay đổi.", details = priceMismatches });
                    }
                }

                Guid customerDeviceId = Guid.TryParse(request.CustomerDeviceId, out Guid parsedId)
                    ? parsedId
                    : Guid.NewGuid();

                // Group items by TenantId — each tenant group becomes a separate order.
                var tenantGroups = request.Items
                    .GroupBy(i => i.TenantId)
                    .ToList();

                var response = new CheckoutResponse();

                // Pre-fetch ShopInstance IDs + Tenant names for all tenants in the cart (single query, IgnoreQueryFilters)
                Dictionary<Guid, Guid> tenantToShopInstance = [];
                Dictionary<Guid, string> tenantNames = [];
                if (_dbContext != null)
                {
                    var tenantIds = tenantGroups.Select(g => g.Key).ToList();
                    // Convert to List<TenantId> for LINQ translation (Tenant.Id is TenantId value object
                    // with HasConversion — Known Error Pattern #1: never use EF.Property<Guid> or .Value
                    // in Where. Contains with matching type translates correctly.)
                    var tenantIdValues = tenantIds.Select(id => new TenantId(id)).ToList();
                    var tenants = await _dbContext.Tenants
                        .IgnoreQueryFilters()
                        .Where(t => tenantIdValues.Contains(t.Id))
                        .Select(t => new { TenantId = t.Id.Value, t.ShopInstanceId, t.Name })
                        .ToListAsync();
                    tenantToShopInstance = tenants
                        .Where(t => t.ShopInstanceId.HasValue)
                        .ToDictionary(t => t.TenantId, t => t.ShopInstanceId!.Value);
                    tenantNames = tenants
                        .ToDictionary(t => t.TenantId, t => t.Name ?? string.Empty);

                    // Fallback: if any tenant has no ShopInstanceId (or doesn't exist in Tenants table),
                    // route to the first active ShopInstance. This ensures orders are never lost in
                    // single-VPS deployments where the tenant record may be missing or incomplete.
                    var unresolvedTenantIds = tenantGroups
                        .Select(g => g.Key)
                        .Where(tid => !tenantToShopInstance.ContainsKey(tid))
                        .ToList();
                    if (unresolvedTenantIds.Count > 0)
                    {
                        var fallbackShopInstanceId = await _dbContext.ShopInstances
                            .IgnoreQueryFilters()
                            .Where(s => s.IsActive)
                            .OrderBy(s => s.Id)
                            .Select(s => s.Id)
                            .FirstOrDefaultAsync();
                        if (fallbackShopInstanceId != Guid.Empty)
                        {
                            foreach (var tid in unresolvedTenantIds)
                            {
                                tenantToShopInstance[tid] = fallbackShopInstanceId;
                            }
                            _logger.LogWarning(
                                "Checkout: {Count} tenant(s) have no ShopInstanceId — routing to fallback {FallbackShopInstanceId}",
                                unresolvedTenantIds.Count, fallbackShopInstanceId);
                        }
                    }
                }

                // CC-S4: Resolve the salesman referral code (if the customer scanned a salesman QR).
                // Safe-fail: an invalid/unresolvable code must NOT block checkout — the order is still
                // created, just without salesman attribution.
                Guid? referralSalesmanId = null;
                Guid? referralProductId = null;
                string? referralCode = null;
                if (!string.IsNullOrWhiteSpace(request.ReferralCode))
                {
                    if (_salesmanService == null)
                    {
                        _logger.LogWarning("Checkout: ReferralCode supplied but ISalesmanService not registered — skipping referral");
                    }
                    else
                    {
                        try
                        {
                            // PU5: bare "?ref=CODE" storefront link resolves via the tenant's default
                            // referral config; composite "{code}|{shortCode}" keeps the QR path.
                            // Both resolve to the same (salesmanId, productId, compositeCode) shape.
                            (Guid salesmanId, Guid productId)? resolved;
                            string? resolvedComposite = null;
                            var trimmedCode = request.ReferralCode.Trim();
                            if (trimmedCode.Contains('|'))
                            {
                                resolved = await _salesmanService.ResolveCompositeReferralCodeAsync(trimmedCode);
                                resolvedComposite = trimmedCode;
                            }
                            else
                            {
                                var bare = await _salesmanService.ResolveBareSalesmanCodeAsync(trimmedCode);
                                resolved = bare == null ? null : (bare.Value.salesmanId, bare.Value.productId);
                                resolvedComposite = bare?.compositeCode;
                            }
                            if (resolved != null)
                            {
                                // Self-referral guard: a salesman must not earn commission on their own
                                // purchase. Drop the attribution here (order is still created) instead of
                                // creating a commission that would have to be rejected downstream.
                                if (request.CustomerId.HasValue && request.CustomerId.Value == resolved.Value.salesmanId)
                                {
                                    _logger.LogWarning(
                                        "Checkout: referral code {Code} resolves to the buyer ({CustomerId}) — self-referral dropped, order not attributed",
                                        request.ReferralCode, request.CustomerId);
                                }
                                else
                                {
                                    referralSalesmanId = resolved.Value.salesmanId;
                                    referralProductId = resolved.Value.productId;
                                    referralCode = resolvedComposite;
                                    _logger.LogInformation(
                                        "Checkout: referral code {Code} resolved to salesman {SalesmanId}, product {ProductId}",
                                        referralCode, referralSalesmanId, referralProductId);
                                }
                            }
                            else
                            {
                                _logger.LogWarning("Checkout: referral code {Code} did not resolve — order created without referral", request.ReferralCode);
                            }
                        }
                        catch (Exception ex)
                        {
                            _logger.LogError(ex, "Checkout: failed to resolve referral code {Code} — order created without referral", request.ReferralCode);
                        }
                    }
                }

                foreach (var group in tenantGroups)
                {
                    Guid tenantId = group.Key;

                    // Lookup ShopInstanceId for routing key
                    string? routingKey = tenantToShopInstance.TryGetValue(tenantId, out Guid shopInstanceId)
                        ? shopInstanceId.ToString()
                        : null;

                    // Set tenant context for VanAnDbContext multi-tenancy filters
                    _tenantProvider.SetTenant(tenantId);

                    // PR-C: server-authoritative session resolution. Client KHÔNG được tự claim
                    // sessionId (fraud vector: claim session người khác/expired) — Gateway tự
                    // resolve active session của customer tại tenant này từ canonical store
                    // (ShopERP SQLite qua internal API). Fail-open null → order vẫn tạo,
                    // không link/fee. request.PrioritySessionId giữ trong DTO cho backward
                    // compat nhưng không còn được tin.
                    Guid? prioritySessionId = null;
                    if (request.CustomerId is Guid priorityCid && priorityCid != Guid.Empty
                        && _prioritySessionResolver is not null)
                    {
                        prioritySessionId = await _prioritySessionResolver.ResolveActiveSessionIdAsync(
                            tenantId, priorityCid, HttpContext.RequestAborted);
                    }

                    var command = new CreateOrderCommand
                    {
                        CustomerDeviceId = customerDeviceId,
                        Items = group.Select(i => new CoreHub.Commands.OrderItemRequest
                        {
                            ProductId = i.ProductId,
                            TenantId = i.TenantId,
                            ProductName = i.ProductName,
                            VatRate = i.VatRate,
                            Quantity = i.Quantity,
                            UnitPrice = i.UnitPrice,
                            IsFree = i.IsFree,
                            // CAFE TAKE-AWAY W1-4: note per-item (QuickSheet chips)
                            Notes = i.Notes
                        }).ToList(),
                        CustomerName = request.CustomerName,
                        CustomerPhone = request.CustomerPhone,
                        CustomerAddress = request.CustomerAddress,
                        CustomerId = request.CustomerId,
                        CustomerNotes = request.CustomerNotes,
                        // VS1: mã chỗ ngồi → Order.SlotCode (nullable pass-through)
                        SlotCode = request.SlotCode,
                        TrackingCode = request.TrackingCode,
                        SourceDomain = request.SourceDomain,
                        OrderType = request.OrderType,
                        DeliveryAddress = request.DeliveryAddress,
                        DeliveryLat = request.DeliveryLat,
                        DeliveryLng = request.DeliveryLng,
                        ShippingFee = request.ShippingFee,
                        SalesmanId = referralSalesmanId,
                        ReferralProductId = referralProductId,
                        ReferralCode = referralCode,
                        // PR2D: priority opt-in + session → Gateway resolve fee server-side.
                        PrioritySessionId = prioritySessionId,
                        CustomerPriorityOptIn = request.CustomerPriorityOptIn,
                        SourceType = "checkout" // Issue #195
                    };

                    try
                    {
                        Order createdOrder = await _orderService.CreateOrderFromCommandAsync(command, tenantId, routingKey);

                        response.Orders.Add(new CreatedOrderDto
                        {
                            OrderId = createdOrder.Id,
                            TenantId = createdOrder.TenantId.Value,
                            TenantName = tenantNames.GetValueOrDefault(tenantId, string.Empty),
                            Amount = createdOrder.TotalAmount,
                            SubTotal = createdOrder.SubTotal,
                            TotalVatAmount = createdOrder.TotalVatAmount,
                            PriorityServiceFee = createdOrder.PriorityServiceFee
                        });
                        response.SuccessCount++;

                        _logger.LogInformation(
                            "Checkout: order {OrderId} created for tenant {TenantId}, routingKey={RoutingKey}",
                            createdOrder.Id, tenantId, routingKey ?? "(none)");
                    }
                    catch (Exception ex)
                    {
                        response.FailureCount++;
                        response.Errors.Add(new CheckoutErrorDto
                        {
                            TenantId = tenantId,
                            TenantName = tenantNames.GetValueOrDefault(tenantId, string.Empty),
                            Error = ex.Message
                        });
                        _logger.LogError(ex,
                            "Checkout: failed to create order for tenant {TenantId}", tenantId);
                    }
                }

                return Ok(response);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error creating checkout order — Items: {ItemCount}, CustomerName: {CustomerName}, CustomerPhone: {CustomerPhone}",
                    request?.Items?.Count ?? 0, request?.CustomerName, request?.CustomerPhone);
                return StatusCode(500, new { error = $"Lỗi tạo đơn hàng: {ex.Message}", detail = ex.InnerException?.Message });
            }
        }

        /// <summary>
        /// W6/Bucket D: Public order tracking endpoint for KhachLink customer-facing page.
        /// No auth required — customer knows their own order id (just placed it).
        /// Returns limited DTO (no tenant PII).
        /// </summary>
        [HttpGet("{id:guid}")]
        public async Task<ActionResult<PublicOrderTrackingDto>> GetPublicOrder(Guid id)
        {
            try
            {
                Order? order = await _orderService.GetOrderByIdForPublicTrackingAsync(id, HttpContext.RequestAborted);
                if (order == null)
                {
                    return NotFound(new { error = "Order not found" });
                }

                // Resolve tenant name from PG Tenants table (single query)
                string tenantName = string.Empty;
                if (_dbContext != null && order.TenantId.Value != Guid.Empty)
                {
                    var tenant = await _dbContext.Tenants
                        .AsNoTracking()
                        .IgnoreQueryFilters()
                        .Where(t => t.Id == order.TenantId)
                        .Select(t => t.Name)
                        .FirstOrDefaultAsync(HttpContext.RequestAborted);
                    tenantName = tenant ?? string.Empty;
                }

                var dto = new PublicOrderTrackingDto
                {
                    OrderId = order.Id,
                    Status = order.Status?.Value ?? "pending",
                    PaymentStatus = order.PaymentStatus ?? "pending",
                    CreatedAt = order.CreatedAt,
                    TotalPrice = order.TotalPrice,
                    SubTotal = order.SubTotal,
                    TotalVatAmount = order.TotalVatAmount,
                    PriorityServiceFee = order.PriorityServiceFee,
                    ItemCount = order.Items.Count,
                    TenantId = order.TenantId.Value,
                    TenantName = tenantName,
                    Items = order.Items.Select(i => new PublicOrderItemDto
                    {
                        Quantity = i.Quantity,
                        UnitPrice = i.UnitPrice,
                        TotalPrice = i.TotalPrice,
                        VatRate = i.VatRate,
                        VatAmount = i.VatAmount
                    }).ToList()
                };

                // Loyalty Points Integrity (Batch 4, T4.2, D4): the banner shows the REAL points
                // awarded for this order — read from the PG ledger (LoyaltyIssuanceRecord), never
                // recomputed (the old estimate drifted when config changed after the order completed).
                // Null until the order is awarded (pending status / skipped award → no banner).
                dto.PointsAwarded = await ResolveAwardedPointsAsync(order);
                dto.LoyaltyEnabled = await ResolveLoyaltyEnabledAsync(order);

                // CAFE TAKE-AWAY W3-1 (D1): mã lấy đồ cho Pickup Ticket (TAKEAWAY orders)
                dto.OrderType = order.OrderType;
                if (_pickupCodeService != null)
                {
                    try
                    {
                        dto.PickupCode = await _pickupCodeService.GetCodeByOrderIdAsync(order.Id, HttpContext.RequestAborted);
                        // FR-S3: ETA phút bếp chọn → Pickup Ticket
                        dto.EtaMinutes = await _pickupCodeService.GetEtaByOrderIdAsync(order.Id, HttpContext.RequestAborted);
                    }
                    catch (Exception ex)
                    {
                        _logger.LogWarning(ex, "PickupTicket: GetCodeByOrderIdAsync failed for order {OrderId} — code ẩn", order.Id);
                    }
                }

                return Ok(dto);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error fetching public order {OrderId}", id);
                return StatusCode(500, new { error = "Internal server error" });
            }
        }

        /// <summary>
        /// Loyalty Points Integrity (Batch 4, T4.2, D4): points ACTUALLY awarded for this order —
        /// read from the PG ledger (LoyaltyIssuanceRecord, written by the single award path).
        /// Returns null when the order is not yet awarded (pending status) or the award was
        /// skipped (budget exhausted / loyalty disabled) — the banner is hidden in both cases.
        /// </summary>
        private async Task<int?> ResolveAwardedPointsAsync(Order order)
        {
            string status = order.Status?.Value ?? "pending";
            if (status != "completed" && status != "delivered")
            {
                return null; // Not yet awarded
            }

            if (_loyaltyLedgerService is null)
            {
                return null;
            }

            try
            {
                return await _loyaltyLedgerService.GetAwardedPointsAsync(order.Id, order.TenantId.Value, HttpContext.RequestAborted);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Banner: GetAwardedPointsAsync failed for order {OrderId} — no points shown", order.Id);
                return null;
            }
        }

        /// <summary>
        /// #99-3: Tenant loyalty toggle for the banner — fail-open (default true) when the
        /// settings service is unavailable or the tenant has no explicit config.
        /// </summary>
        private async Task<bool> ResolveLoyaltyEnabledAsync(Order order)
        {
            if (_shopFeatureSettingsService is null || order.TenantId.Value == Guid.Empty)
            {
                return true;
            }

            try
            {
                var tenantSettings = await _shopFeatureSettingsService.GetSettingsAsync(order.TenantId);
                return tenantSettings.Loyalty_Program_Enabled;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Banner: failed to load tenant loyalty settings for tenant {TenantId} — defaulting to enabled", order.TenantId);
                return true;
            }
        }

        /// <summary>
        /// PR2D (VanAn Priority): preview phụ thu ưu tiên trước khi checkout — client hiển thị
        /// dòng "Phí dịch vụ ưu tiên" với số tiền server-computed (client KHÔNG tự tính).
        /// Public endpoint — không auth (giống checkout); opt-in resolution giống order path:
        /// command signal hoặc Customer.PriorityEnabled.
        /// </summary>
        [HttpPost("fee-preview")]
        public async Task<ActionResult<object>> PreviewPriorityFee([FromBody] PriorityFeePreviewRequest request)
        {
            if (request == null || request.TenantId == Guid.Empty)
                return BadRequest(new { error = "tenantId required" });
            if (_priorityConfigService == null)
                return Ok(new { applies = false, fee = 0m, mode = (string?)null, version = (int?)null });

            try
            {
                // Public endpoint: no JWT tenant claim → EF global filter would hide all rows.
                // Set ambient tenant like the checkout path does (line ~407).
                _tenantProvider.SetTenant(request.TenantId);

                bool optedIn = request.CustomerPriorityOptIn;
                if (!optedIn && request.CustomerId.HasValue && _dbContext != null)
                {
                    var cid = request.CustomerId.Value;
                    optedIn = await _dbContext.Customers
                        .Where(c => c.Id == cid)
                        .Select(c => c.PriorityEnabled == true)
                        .FirstOrDefaultAsync();
                }

                bool flagOn = _shopFeatureSettingsService != null
                    && await _shopFeatureSettingsService.IsEnabledAsync(
                        request.TenantId, nameof(VanAn.Shared.Services.ShopFeatureSettingsDto.Priority_Enabled));

                var resolution = await _priorityConfigService.ResolveAndComputeAsync(
                    new TenantId(request.TenantId), DateTime.UtcNow,
                    request.SubTotal, request.DiscountAmount, flagOn && optedIn);

                return Ok(new
                {
                    applies = resolution.Applies,
                    fee = resolution.FeeAmount,
                    mode = resolution.Config?.ServiceFeeMode.ToString(),
                    version = resolution.ConfigVersion
                });
            }
            catch (Exception ex)
            {
                // Fail-safe: preview lỗi → trả no-fee (checkout path sẽ resolve lại server-side).
                _logger.LogWarning(ex, "fee-preview failed for tenant {TenantId} — returning applies=false", request.TenantId);
                return Ok(new { applies = false, fee = 0m, mode = (string?)null, version = (int?)null });
            }
        }
    }

    public class GuestOrderRequest
    {
        public string TrackingCode { get; set; } = string.Empty;
        public Guid ProductId { get; set; }
        public int Quantity { get; set; }
        public decimal UnitPrice { get; set; }
        public string CustomerDeviceId { get; set; } = string.Empty;
    }

    public class CheckoutOrderRequest
    {
        public string? CustomerDeviceId { get; set; }
        public string? OrderType { get; set; }
        public string? CustomerNotes { get; set; }

        /// <summary>VS1 (venue-slots): mã chỗ ngồi free-form ("B1","P2","5") khi OrderType=DINEIN.
        /// Nullable pass-through → Order.SlotCode (normalize trong domain).</summary>
        public string? SlotCode { get; set; }
        public List<CheckoutOrderItem> Items { get; set; } = new();

        // Bucket A feature (approved 2026-07-07): Guest checkout customer info.
        public string? CustomerName { get; set; }
        public string? CustomerPhone { get; set; }
        public string? CustomerAddress { get; set; }

        // Logged-in customer ID (from KhachLink localStorage "customer_id").
        // When set, the created order is linked to this Customer so it appears in order history.
        public Guid? CustomerId { get; set; }

        // Campaign conversion tracking: tracking code from social campaign (set by KhachLink /c/{trackingCode}).
        // When set, OrderWorkflowService increments ConvertedOrders on the matching SocialCampaign.
        public string? TrackingCode { get; set; }

        /// <summary>R2.2: KhachLink source domain (window.location.hostname) — used to look up
        /// KhachLinkInstance.OwnerTenantId for Reseller accounting. Null for POS/legacy callers.</summary>
        public string? SourceDomain { get; set; }

        /// <summary>CC-S1: Delivery address for DELIVERY orders. Stored in Order.DeliveryAddress.</summary>
        public string? DeliveryAddress { get; set; }

        /// <summary>CC-S1: Delivery latitude for DELIVERY orders.</summary>
        public double? DeliveryLat { get; set; }

        /// <summary>CC-S1: Delivery longitude for DELIVERY orders.</summary>
        public double? DeliveryLng { get; set; }

        /// <summary>CC-S1: Shipping fee for DELIVERY orders.</summary>
        public decimal ShippingFee { get; set; }

        /// <summary>CC-S4: Composite salesman referral code "{salesmanCode}|{productShortCode}" scanned
        /// from a salesman QR (stored in KhachLink localStorage "vanan_referral_code"). When set, the
        /// Gateway resolves it and links the order to the salesman → SalesReferral commission on completion.</summary>
        public string? ReferralCode { get; set; }

        /// <summary>PU4 (FR-PU4.3): phiên live khách đến từ (`?live={id}` → CartState.LiveSessionId).
        /// Khi có → server enforce live-only deal: item liveOnly chỉ mua được khi session Live,
        /// livePrice override UnitPrice server-side.</summary>
        public Guid? LiveSessionId { get; set; }

        /// <summary>PR2D (VanAn Priority): session ưu tiên đang mở của khách (từ QR check-in).
        /// Snapshot lên Order.PrioritySessionId — client KHÔNG gửi số tiền fee.</summary>
        public Guid? PrioritySessionId { get; set; }

        /// <summary>PR2D: khách opt-in phụ thu ưu tiên tại checkout (checkbox).
        /// Server vẫn cross-check Customer.PriorityEnabled — không tin client hoàn toàn.</summary>
        public bool CustomerPriorityOptIn { get; set; }
    }

    /// <summary>PR2D: fee-preview request — client hỏi số tiền phí trước khi hiển thị dòng phụ thu.</summary>
    public class PriorityFeePreviewRequest
    {
        public Guid TenantId { get; set; }
        public Guid? PrioritySessionId { get; set; }
        public bool CustomerPriorityOptIn { get; set; }
        public decimal SubTotal { get; set; }
        public decimal DiscountAmount { get; set; }
        public Guid? CustomerId { get; set; }
    }

    public class CheckoutOrderItem
    {
        public Guid ProductId { get; set; }
        public int Quantity { get; set; }
        public decimal UnitPrice { get; set; }
        public string? Notes { get; set; }

        // Phase 3 (Multi-VPS Checkout): Client snapshot — Gateway creates order WITHOUT querying Products table.
        public Guid TenantId { get; set; }
        public string ProductName { get; set; } = "";
        public decimal VatRate { get; set; } = 0.10m;

        /// <summary>Free/Charity flag — when true, UnitPrice=0 is allowed (bypasses Tier 0 price guard).
        /// Set by KhachLink from FeaturedProduct.ProductType (Free/Charity). Cross-checked at Tier 1
        /// against PG FeaturedProducts.ProductType to prevent spoofing.</summary>
        public bool IsFree { get; set; }
    }
}
