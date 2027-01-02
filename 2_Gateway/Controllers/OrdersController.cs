using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using VanAn.CoreHub.Infrastructure;
using VanAn.CoreHub.Services;
using VanAn.CoreHub.Hubs;
using VanAn.Shared.Domain;
using VanAn.Shared.Services;
using VanAn.CoreHub.Commands;
using VanAn.Shared.Domain.Common;

namespace VanAn.Gateway.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    [Authorize(Policy = "RequireTenantAccess")]
    public class OrdersController(
        IOrderService orderService,
        IVietQrService vietQrService,
        IHubContext<OrderHub> orderHub,
        IOrderWorkflowService orderWorkflowService,
        IMeteringClient metering,
        IMeteringTenantAttributeResolver attributeResolver,
        IVanAnDbContext? dbContext,
        ILogger<OrdersController> logger) : ControllerBase
    {
        private readonly IOrderService _orderService = orderService;
        private readonly IVanAnDbContext? _dbContext = dbContext;
        private readonly IVietQrService _vietQrService = vietQrService;
        private readonly IHubContext<OrderHub> _orderHub = orderHub;
        // Section 5 fix (2026-07-23): Unified status transitions via OrderWorkflowService.
        private readonly IOrderWorkflowService _orderWorkflowService = orderWorkflowService;
        private readonly IMeteringClient _metering = metering;
        private readonly IMeteringTenantAttributeResolver _attributeResolver = attributeResolver;
        private readonly ILogger<OrdersController> _logger = logger;

        [HttpPost]
        public async Task<ActionResult<VietQrResponse>> CreateOrder([FromBody] CreateOrderCommand command)
        {
            try
            {
                // Phase 1: Get tenant from JWT claim - fail fast if missing
                Guid tenantId = GetTenantId();
                if (tenantId == Guid.Empty)
                {
                    _logger.LogWarning("CreateOrder rejected: missing TenantId claim");
                    return Unauthorized(new { error = "Tenant ID required in JWT claim" });
                }

                // Delegate order creation to service layer - Clean Architecture
                command.SourceType ??= "checkout"; // Issue #195

                // QC BUG-B3-1 fix: resolve ShopInstanceId routing key (same contract as
                // PublicOrdersController / MarkPaidAsync) — otherwise the OrderCreated outbox
                // event publishes un-routed and ShopERP never receives the order.
                string? routingKey = null;
                if (_dbContext != null)
                {
                    Guid? shopInstanceId = await _dbContext.Tenants
                        .IgnoreQueryFilters()
                        .Where(t => t.Id == new TenantId(tenantId) && t.ShopInstanceId.HasValue)
                        .Select(t => t.ShopInstanceId!.Value)
                        .FirstOrDefaultAsync();
                    if (shopInstanceId.HasValue && shopInstanceId.Value != Guid.Empty)
                    {
                        routingKey = shopInstanceId.Value.ToString();
                    }
                    else
                    {
                        Guid fallbackShopInstanceId = await _dbContext.ShopInstances
                            .IgnoreQueryFilters()
                            .Where(s => s.IsActive)
                            .OrderBy(s => s.Id)
                            .Select(s => s.Id)
                            .FirstOrDefaultAsync();
                        if (fallbackShopInstanceId != Guid.Empty)
                        {
                            routingKey = fallbackShopInstanceId.ToString();
                            _logger.LogWarning(
                                "CreateOrder: tenant {TenantId} has no ShopInstanceId — routing to fallback {FallbackShopInstanceId}",
                                tenantId, fallbackShopInstanceId);
                        }
                    }
                }

                Order createdOrder = await _orderService.CreateOrderFromCommandAsync(command, tenantId, routingKey);

                // Notify ShopERP via SignalR
                await _orderHub.Clients.All.SendAsync("NewOrderReceived", new
                {
                    OrderId = createdOrder.Id,
                    createdOrder.CustomerId,
                    Status = createdOrder.Status.Value,
                    TotalAmount = createdOrder.TotalPrice,
                    createdOrder.CreatedAt,
                    Items = createdOrder.Items.Select(i => new
                    {
                        i.ProductId,
                        i.Quantity,
                        i.UnitPrice,
                        i.TotalPrice
                    }).ToList()
                });

                // Generate VietQR
                Shared.Domain.VietQrResponse payload = await _vietQrService.GenerateQrCodeAsync(new VietQrRequest
                {
                    BankConfig = new BankConfig
                    {
                        BankId = "970418",
                        AccountNo = "1234567890",
                        AccountName = "VAN AN GROUP"
                    },
                    Amount = createdOrder.TotalPrice,
                    OrderDescription = $"Don hang {createdOrder.Id}"
                });

                VietQrResponse response = new()
                {
                    OrderId = createdOrder.Id.ToString(),
                    QrImageUrl = payload.QrImageUrl,
                    PaymentUrl = payload.PaymentUrl,
                    Amount = createdOrder.TotalPrice,
                    GeneratedAt = DateTime.UtcNow
                };

                return CreatedAtAction(nameof(GetOrder), new { id = createdOrder.Id }, response);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error creating order");
                return StatusCode(500, "Internal server error");
            }
        }

        [HttpGet("{id}")]
        public async Task<ActionResult<Order>> GetOrder(Guid id)
        {
            try
            {
                Guid tenantId = GetTenantId();
                Order? order = await _orderService.GetOrderByIdAsync(id, tenantId);

                return order == null ? (ActionResult<Order>)NotFound() : (ActionResult<Order>)Ok(order);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error getting order {OrderId}", id);
                return StatusCode(500, "Internal server error");
            }
        }

        [HttpGet]
        public async Task<ActionResult<IEnumerable<Order>>> GetOrders([FromQuery] string? status = null)
        {
            try
            {
                Guid tenantId = GetTenantId();
                if (tenantId == Guid.Empty)
                {
                    _logger.LogWarning("GetOrders rejected: missing or invalid TenantId claim");
                    return Unauthorized(new { error = "Tenant ID required in JWT claim" });
                }

                if (string.IsNullOrEmpty(status))
                {
                    DateTime today = DateTime.UtcNow.Date;
                    IEnumerable<Order> orders = await _orderService.GetOrdersByDateRangeAsync(tenantId, today, today.AddDays(1));
                    return Ok(orders);
                }
                else
                {
                    OrderStatusId statusId = new(status);
                    List<Order> orders = await _orderService.GetOrdersByStatusAsync(statusId, tenantId);
                    return Ok(orders);
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error getting orders");
                return StatusCode(500, "Internal server error");
            }
        }

        [HttpPut("{id}/note")]
        public async Task<ActionResult> UpdateOrderNote(Guid id, [FromBody] OrderNoteRequest request)
        {
            try
            {
                ArgumentNullException.ThrowIfNull(request);

                Guid tenantId = GetTenantId();
                if (tenantId == Guid.Empty)
                {
                    _logger.LogWarning("UpdateOrderNote rejected: missing TenantId claim");
                    return Unauthorized(new { error = "Tenant ID required in JWT claim" });
                }

                // Issue #197 (item 2): ghi chú giọng nói = feature.voice-note (server-side deny).
                await MeteringDenyGuard.CheckOrThrowAsync(
                    _metering, _attributeResolver, tenantId, "feature.voice-note", HttpContext.RequestAborted);

                bool updated = await _orderService.UpdateOrderVoiceNoteAsync(id, request.Note, tenantId);
                if (!updated)
                {
                    return NotFound(new { error = "Order not found" });
                }

                return NoContent();
            }
            catch (MeteringDeniedException ex)
            {
                return StatusCode(StatusCodes.Status402PaymentRequired, new
                {
                    message = ex.Message,
                    serviceCode = ex.ServiceCode,
                    topupUrl = "/wallet/phi-nen-tang"
                });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error updating order note {OrderId}", id);
                return StatusCode(500, new { error = "Internal server error" });
            }
        }

        /// <summary>
        /// W6/Bucket C (H6 fix): Update order status — Gateway-hosted endpoint for E2E tests
        /// and SignalR clients. ShopERP has a similar endpoint but tests hit Gateway directly.
        /// Per Option B (monolithic mode, approved 2026-07-05), Gateway hosts in-process CoreHub services.
        /// Broadcasts OrderStatusChanged via SignalR to all connected ShopERP clients.
        /// </summary>
        [HttpPut("{id}/status")]
        public async Task<ActionResult> UpdateOrderStatus(Guid id, [FromBody] UpdateStatusRequest request)
        {
            try
            {
                ArgumentNullException.ThrowIfNull(request);

                Guid tenantId = GetTenantId();
                if (tenantId == Guid.Empty)
                {
                    _logger.LogWarning("UpdateOrderStatus rejected: missing TenantId claim");
                    return Unauthorized(new { error = "Tenant ID required in JWT claim" });
                }

                // Section 5 fix (2026-07-23): Delegate to OrderWorkflowService.TransitionStatusAsync
                // for unified state-machine validation + Outbox event sync. Previously called
                // deprecated OrderService.UpdateOrderStatusAsync which had stale 4-state machine.
                Order? result = await _orderWorkflowService.TransitionStatusAsync(
                    id,
                    new OrderStatusId(request.Status),
                    request.Reason);
                if (result == null)
                {
                    return NotFound(new { error = "Order not found or invalid status transition" });
                }

                // Broadcast status change via SignalR — ShopERP dashboard auto-updates
                await _orderHub.Clients.All.SendAsync("OrderStatusChanged", new
                {
                    OrderId = id,
                    Status = request.Status,
                    TenantId = tenantId,
                    UpdatedAt = DateTime.UtcNow,
                });

                _logger.LogInformation("Order {OrderId} status updated to {Status}", id, request.Status);
                return NoContent();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error updating order status {OrderId}", id);
                return StatusCode(500, new { error = "Internal server error" });
            }
        }

        private Guid GetTenantId()
        {
            // Wave 1 Phase 2: Standardized claim name "tenant_id" (snake_case, OIDC standard)
            // Support dual-read during migration: "tenant_id" first, then legacy "TenantId"
            string? tenantClaim = User.FindFirst("tenant_id")?.Value
                ?? User.FindFirst("TenantId")?.Value;
            return Guid.TryParse(tenantClaim, out Guid tenantId) ? tenantId : Guid.Empty;
        }
    }

    public class CreateOrderRequest
    {
        public string CustomerDeviceId { get; set; } = string.Empty;
        public string OrderType { get; set; } = "DINEIN";
        public string CustomerNotes { get; set; } = string.Empty;
        public List<OrderItemRequest> Items { get; set; } = [];
    }

    public class OrderItemRequest
    {
        public Guid ProductId { get; set; }
        public int Quantity { get; set; }
        public decimal UnitPrice { get; set; }
        public decimal VatRate { get; set; }
        public string Notes { get; set; } = string.Empty;
    }

    public class OrderNoteRequest
    {
        public string Note { get; set; } = string.Empty;
    }

    /// <summary>
    /// W6/Bucket C (H6): Request body for PUT /api/orders/{id}/status.
    /// Mirrors ShopERP's UpdateStatusRequest — same contract for E2E tests.
    /// </summary>
    public class UpdateStatusRequest
    {
        public string Status { get; set; } = string.Empty;
        public string? Reason { get; set; }
    }
}
