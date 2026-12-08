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
