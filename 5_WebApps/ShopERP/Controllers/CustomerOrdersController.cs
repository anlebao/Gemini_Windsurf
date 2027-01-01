using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using VanAn.ShopERP.Infrastructure;
using VanAn.ShopERP.Services;
using VanAn.Shared.Domain;

namespace VanAn.ShopERP.Controllers
{
    /// <summary>
    /// W17-T3: Customer Order History — returns orders for an authenticated customer.
    /// </summary>
    [ApiController]
    [Route("api/customerorders")]
    [AllowAnonymous]
    public class CustomerOrdersController(
        ShopERPDbContext dbContext,
        ICustomerTokenService customerTokenService,
        ILogger<CustomerOrdersController> logger) : ControllerBase
    {
        private readonly ShopERPDbContext _dbContext = dbContext;
        private readonly ICustomerTokenService _customerTokenService = customerTokenService;
        private readonly ILogger<CustomerOrdersController> _logger = logger;

        /// <summary>
        /// GET /api/customerorders?status=&page=&pageSize=
        /// Returns paginated order history for the authenticated customer.
        /// </summary>
        [HttpGet]
        public async Task<IActionResult> GetMyOrders(
            [FromHeader(Name = "X-Customer-Token")] string? token,
            [FromHeader(Name = "X-Customer-Device-Id")] string? deviceid,
            [FromQuery] string? status,
            [FromQuery] int page = 1,
            [FromQuery] int pageSize = 10)
        {
            var customerId = _customerTokenService.ValidateToken(token ?? "");
            if (!customerId.HasValue)
                return Unauthorized(new { error = "Token không hợp lệ hoặc đã hết hạn." });

            // QC BUG-1: load the customer to pin the order query to ITS tenant — the
            // client-supplied X-Customer-Device-Id header must not be able to enumerate
            // another tenant's orders on a shared (demo) ShopERPDbContext.
            var customer = await _dbContext.Customers
                .FirstOrDefaultAsync(c => c.Id == customerId.Value && !c.IsDeleted);
            if (customer == null)
                return NotFound(new { error = "Không tìm thấy khách hàng." });

            // Issue 10 fix: Orders placed via guest checkout have CustomerId=NULL but CustomerDeviceId set.
            // Query by BOTH CustomerId (logged-in) OR CustomerDeviceId (guest checkout).
            // This ensures order history shows all orders for the customer's device.
            string? deviceId = string.IsNullOrEmpty(deviceid) ? null : deviceid;

            IQueryable<Order> query = _dbContext.Orders
                .Where(o => !o.IsDeleted && o.TenantId == customer.TenantId && (
                    o.CustomerId == customerId.Value ||
                    (deviceId != null && o.CustomerDeviceId == deviceId)))
                .OrderByDescending(o => o.CreatedAt);

            if (!string.IsNullOrEmpty(status))
                query = query.Where(o => o.Status == new OrderStatusId(status));

            var total = await query.CountAsync();
            var orders = await query
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .Select(o => new CustomerOrderDto
                {
                    OrderId   = o.Id,
                    Status    = o.Status.Value,
                    TotalPrice = o.TotalPrice,
                    TotalVatAmount = o.TotalVatAmount,
                    CreatedAt = o.CreatedAt,
                    ItemCount = o.Items.Count,
                    // CAFE TAKE-AWAY W3-3 (FR-B7): items + type cho "Đặt lại như cũ"
                    OrderType = o.OrderType ?? "DINEIN",
                    Items = o.Items.Select(i => new CustomerOrderItemDto
                    {
                        ProductId = i.ProductId,
                        ProductName = i.ProductName,
                        Quantity = i.Quantity,
                        UnitPrice = i.UnitPrice,
                        VatRate = i.VatRate,
                        Notes = i.Notes
                    }).ToList()
                })
                .ToListAsync();

            return Ok(new { total, page, pageSize, orders });
        }
    }

    public class CustomerOrderDto
    {
        public Guid OrderId { get; set; }
        public string Status { get; set; } = string.Empty;
        public decimal TotalPrice { get; set; }
        public decimal TotalVatAmount { get; set; }
        public DateTime CreatedAt { get; set; }
        public int ItemCount { get; set; }
        // CAFE TAKE-AWAY W3-3 (FR-B7): loại đơn + items (reorder 1-chạm)
        public string OrderType { get; set; } = "DINEIN";
        public List<CustomerOrderItemDto> Items { get; set; } = new();
    }

    public class CustomerOrderItemDto
    {
        public Guid ProductId { get; set; }
        public string ProductName { get; set; } = string.Empty;
        public int Quantity { get; set; }
        public decimal UnitPrice { get; set; }
        public decimal VatRate { get; set; } = 0.10m;
        public string? Notes { get; set; }
    }
}
