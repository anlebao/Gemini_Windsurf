using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using VanAn.CoreHub.Services.Cooperative;
using VanAn.Gateway.Services;

namespace VanAn.Gateway.Controllers
{
    /// <summary>
    /// CEE CE-2.3 (2026-12-21): Member-facing statement (UC-POR-02) trên KhachLink.
    /// Auth: X-Customer-Token (forward ShopERP /me — pattern MembersController.MyMemberships).
    /// IDOR-safe: service trả null/empty khi member không thuộc customer → 404 (không lộ tồn tại).
    /// </summary>
    [ApiController]
    [Route("api/member")]
    public class MemberStatementController(
        IMemberStatementService statementService,
        IHttpClientFactory httpClientFactory,
        ILogger<MemberStatementController> logger) : ControllerBase
    {
        /// <summary>Statement của member: tư cách + vốn góp + điểm đóng góp + quyền lợi minh họa.</summary>
        [HttpGet("{memberId:guid}/statement")]
        [AllowAnonymous]
        public async Task<IActionResult> GetStatement(Guid memberId,
            [FromQuery] DateTime? from = null, [FromQuery] DateTime? to = null)
        {
            var customerId = await ResolveCustomerIdAsync();
            if (customerId is null) return Unauthorized(new { error = "X-Customer-Token không hợp lệ." });

            var f = from ?? new DateTime(DateTime.UtcNow.Year, 1, 1);
            var t = to ?? DateTime.UtcNow;
            var dto = await statementService.GetStatementAsync(
                memberId, customerId.Value, f, t, HttpContext.RequestAborted);
            return dto is null ? NotFound(new { error = "Member not found." }) : Ok(dto);
        }

        /// <summary>
        /// Member-as-User (2026-12-30): member đăng nhập ShopERP xem statement của chính mình.
        /// Resolve theo JWT sub → MemberUserId + tenant_id → member (IDOR-safe, unique index UX_Members_MemberUserId).
        /// </summary>
        [HttpGet("me/statement")]
        [Authorize(Policy = "HtxMember")]
        public async Task<IActionResult> GetMyStatement(
            [FromQuery] DateTime? from = null, [FromQuery] DateTime? to = null)
        {
            var (userId, tenantId) = ResolveMemberIdentity();
            if (userId is null || tenantId is null)
                return Unauthorized(new { error = "Missing sub or tenant_id claim." });

            var f = from ?? new DateTime(DateTime.UtcNow.Year, 1, 1);
            var t = to ?? DateTime.UtcNow;
            var dto = await statementService.GetStatementForUserAsync(
                userId.Value, tenantId.Value, f, t, HttpContext.RequestAborted);
            return dto is null
                ? NotFound(new { error = "Tài khoản chưa được gắn với thành viên nào trong HTX này." })
                : Ok(dto);
        }

        /// <summary>Giao dịch của chính member (member JWT) — resolve theo sub + tenant_id như trên.</summary>
        [HttpGet("me/transactions")]
        [Authorize(Policy = "HtxMember")]
        public async Task<IActionResult> GetMyTransactions(
            [FromQuery] DateTime? from = null, [FromQuery] DateTime? to = null)
        {
            var (userId, tenantId) = ResolveMemberIdentity();
            if (userId is null || tenantId is null)
                return Unauthorized(new { error = "Missing sub or tenant_id claim." });

            var f = from ?? new DateTime(DateTime.UtcNow.Year, 1, 1);
            var t = to ?? DateTime.UtcNow;
            var list = await statementService.GetTransactionsForUserAsync(
                userId.Value, tenantId.Value, f, t, HttpContext.RequestAborted);
            return Ok(list);
        }

        /// <summary>Giao dịch của member với HTX trong kỳ (đơn nội bộ + hoa hồng).</summary>
        [HttpGet("{memberId:guid}/transactions")]
        [AllowAnonymous]
        public async Task<IActionResult> GetTransactions(Guid memberId,
            [FromQuery] DateTime? from = null, [FromQuery] DateTime? to = null)
        {
            var customerId = await ResolveCustomerIdAsync();
            if (customerId is null) return Unauthorized(new { error = "X-Customer-Token không hợp lệ." });

            var f = from ?? new DateTime(DateTime.UtcNow.Year, 1, 1);
            var t = to ?? DateTime.UtcNow;
            var list = await statementService.GetTransactionsAsync(
                memberId, customerId.Value, f, t, HttpContext.RequestAborted);
            return Ok(list);
        }

        /// <summary>JWT member identity: sub → userId, tenant_id → HTX tenant.</summary>
        private (Guid? UserId, Guid? TenantId) ResolveMemberIdentity()
        {
            var sub = User.FindFirst("sub")?.Value
                ?? User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
            var tid = User.FindFirst("tenant_id")?.Value ?? User.FindFirst("tenantid")?.Value;
            var userId = Guid.TryParse(sub, out var u) ? u : (Guid?)null;
            var tenantId = Guid.TryParse(tid, out var t) ? t : (Guid?)null;
            return (userId, tenantId);
        }

        private async Task<Guid?> ResolveCustomerIdAsync()
        {
            if (!Request.Headers.TryGetValue("X-Customer-Token", out var token) || string.IsNullOrEmpty(token))
                return null;
            var (status, customerId) = await CustomerTokenValidationHelper.ValidateAsync(
                httpClientFactory, token.ToString(), HttpContext.RequestAborted);
            if (status != CustomerTokenValidationStatus.Valid || customerId is null)
            {
                logger.LogWarning("X-Customer-Token validation failed: {Status}", status);
                return null;
            }
            return customerId;
        }
    }
}
