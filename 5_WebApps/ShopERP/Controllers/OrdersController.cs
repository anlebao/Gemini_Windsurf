using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Authorization;
using VanAn.CoreHub.Commands;
using VanAn.CoreHub.Services;
using VanAn.Shared.Domain;
using VanAn.Shared.Services;
using VanAn.ShopERP.Services;
using UUIDNext;

namespace VanAn.ShopERP.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    [Authorize]
    public class OrdersController(
        IOrderService orderService,
        IOrderManagementService orderManagementService,
        IOrderWorkflowService orderWorkflowService,
        ILogger<OrdersController> logger) : ControllerBase
    {
        private readonly IOrderService _orderService = orderService;
        private readonly IOrderManagementService _orderManagementService = orderManagementService;
        // Section 5 fix (2026-07-23): Unified status transitions via OrderWorkflowService.
        private readonly IOrderWorkflowService _orderWorkflowService = orderWorkflowService;
        private readonly ILogger<OrdersController> _logger = logger;

        [HttpGet]
        public async Task<ActionResult<IEnumerable<Order>>> GetOrders([FromQuery] string? status = null)
        {
            try
            {
                Guid tenantId = GetTenantId();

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

        [HttpPut("{id}/status")]
        public async Task<ActionResult> UpdateOrderStatus(Guid id, [FromBody] UpdateStatusRequest request)
        {
            try
            {
                // Section 5 fix (2026-07-23): Delegate to OrderWorkflowService.TransitionStatusAsync
                // for unified state-machine validation + Outbox event sync. Previously called
                // deprecated OrderService.UpdateOrderStatusAsync which had stale 4-state machine.
                Order? result = await _orderWorkflowService.TransitionStatusAsync(
                    id,
                    new OrderStatusId(request.Status),
                    request.Reason);

                if (result == null)
                {
                    // Could be: order not found OR invalid transition — both return null.
                    // Distinguish via existence check for better error message.
                    Guid tenantId = GetTenantId();
                    Order? currentOrder = await _orderService.GetOrderByIdAsync(id, tenantId);
                    if (currentOrder == null)
                    {
                        return NotFound();
                    }
                    return BadRequest($"Invalid status transition from {currentOrder.Status} to {request.Status}");
                }

                // Log status change for audit
                _logger.LogInformation("Order {OrderId} status updated to {Status} by {User}",
                    id, request.Status, User.Identity?.Name);

                return NoContent();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error updating order status {OrderId}", id);
                return StatusCode(500, "Internal server error");
            }
        }

        [HttpGet("metrics")]
        public async Task<ActionResult<OrderDashboardData>> GetMetrics()
        {
            try
            {
                Guid tenantId = GetTenantId();
                OrderDashboardData metrics = await _orderService.GetDashboardDataAsync(tenantId);
                return Ok(metrics);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error getting order metrics");
                return StatusCode(500, "Internal server error");
            }
        }

        [HttpGet("summary/{id}")]
        public async Task<ActionResult<CoreHub.Services.OrderSummary>> GetOrderSummary(Guid id)
        {
            try
            {
                Guid tenantId = GetTenantId();
                CoreHub.Services.OrderSummary summary = await _orderService.GetOrderSummaryAsync(id, tenantId);
                return Ok(summary);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error getting order summary {OrderId}", id);
                return StatusCode(500, "Internal server error");
            }
        }

        [HttpPut("{id}/assign")]
        public async Task<ActionResult> AssignOrderToStaff(Guid id, [FromBody] AssignStaffRequest request)
        {
            try
            {
                bool success = await _orderManagementService.AssignOrderToStaffAsync(id, request.StaffId);

                if (!success)
                {
                    return NotFound();
                }

                _logger.LogInformation("Order {OrderId} assigned to staff {StaffId}", id, request.StaffId);
                return NoContent();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error assigning order {OrderId} to staff {StaffId}", id, request.StaffId);
                return StatusCode(500, "Internal server error");
            }
        }

        [HttpPost]
        public async Task<ActionResult> CreateOrder([FromBody] PlaceOrderRequest request)
        {
            try
            {
                Guid tenantId = GetTenantId();
                TenantId tenantIdObj = new(tenantId);
                Guid orderId = Uuid.NewDatabaseFriendly(Database.PostgreSql);
                // CustomerId is null — device-identified anonymous order (no FK to Customers required)
                Order domainOrder = Order.Create(orderId, tenantIdObj, (Guid?)null, []);
                Order order = await _orderService.CreateOrderAsync(domainOrder, tenantId);
                return Ok(new { id = order.Id, status = order.Status.Value, tenantId = order.TenantId.Value });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error creating order");
                return StatusCode(500, "Internal server error");
            }
        }

        [HttpGet("{id}/status")]
        public async Task<ActionResult> GetOrderStatus(Guid id)
        {
            try
            {
                Guid tenantId = GetTenantId();
                Order? order = await _orderService.GetOrderByIdAsync(id, tenantId);
                return order == null ? NotFound() : Ok(new { orderId = order.Id, status = order.Status.Value });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error getting order status {OrderId}", id);
                return StatusCode(500, "Internal server error");
            }
        }

        /// <summary>CAFE TAKE-AWAY P1: QR PNG cho link đặt nhanh (/store/{slug}/order).
        /// Staff-only — in standee "Quét để đặt mang đi" tại quầy. Chỉ encode URL do
        /// staff nhập (đã auth) — giới hạn https + độ dài để tránh lạm dụng.</summary>
        [HttpGet("order-qr")]
        public ActionResult GetOrderQrCode([FromQuery] string url, [FromServices] IQrCodeService qrCodeService)
        {
            // allowlist scheme: https (order/store links) + larix (Larix Grove deep-link cho
            // QR cài đặt livestream — RV fix: larix:// bị reject → QR vỡ trên LiveControl).
            if (string.IsNullOrWhiteSpace(url) || url.Length > 2000 ||
                !Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
                (uri.Scheme != "https" && uri.Scheme != "larix"))
            {
                return BadRequest("url must be an absolute https/larix URL (max 2000 chars)");
            }
            byte[] png = qrCodeService.GenerateQRCode(url);
            return File(png, "image/png", "order-qr.png");
        }

        private Guid GetTenantId()
        {
            string? tenantClaim = User.FindFirst("TenantId")?.Value;
            return Guid.TryParse(tenantClaim, out Guid tenantId) ? tenantId : Guid.Empty;
        }
    }

    public class PlaceOrderRequest
    {
        public string? CustomerDeviceId { get; set; }
        public List<OrderItemRequest>? Items { get; set; }
    }

    public class UpdateStatusRequest
    {
        public string Status { get; set; } = string.Empty;
        public string? Reason { get; set; }
    }

    public class AssignStaffRequest
    {
        public Guid StaffId { get; set; }
    }
}
