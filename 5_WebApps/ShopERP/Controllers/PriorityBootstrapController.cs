using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using VanAn.ShopERP.Modules.Priority;
using VanAn.ShopERP.Services;

namespace VanAn.ShopERP.Controllers;

/// <summary>
/// PR-B (magic QR onboarding): public consume endpoint — khách quét QR tại quầy.
/// Validate + single-use consume bootstrap token → mint customer_token 30 ngày
/// (cùng format CustomerTokenService như OTP login) → client tự store localStorage
/// và gọi subscribe-plan. Rate-limit nên cấu hình ở Gateway edge (forwarding path).
/// Token invalid/expired/consumed → error enum chung, không leak chi tiết.
/// </summary>
[ApiController]
[Route("api/priority/bootstrap")]
[AllowAnonymous]
public class PriorityBootstrapController(
    IPriorityBootstrapService bootstrapService,
    ICustomerTokenService customerTokenService,
    ILogger<PriorityBootstrapController> logger) : ControllerBase
{
    public sealed record ConsumeRequest(string Token);

    /// <summary>POST /api/priority/bootstrap/consume — đổi bootstrap token lấy customer session.</summary>
    [HttpPost("consume")]
    public async Task<IActionResult> Consume([FromBody] ConsumeRequest request, CancellationToken ct)
    {
        Response.Headers.CacheControl = "no-store";
        var outcome = await bootstrapService.ConsumeAsync(request?.Token, ct);

        if (outcome.Result != BootstrapConsumeResult.Valid)
        {
            var error = outcome.Result switch
            {
                BootstrapConsumeResult.AlreadyConsumed => "token_consumed",
                BootstrapConsumeResult.Expired => "token_expired",
                _ => "token_invalid"
            };
            logger.LogWarning("Bootstrap consume failed: {Result}", outcome.Result);
            return BadRequest(new { error });
        }

        var customerToken = customerTokenService.CreateToken(outcome.CustomerId);
        logger.LogInformation("Bootstrap consume OK: customer {CustomerId} tenant {TenantId} plan {PlanCode}",
            outcome.CustomerId, outcome.TenantId, outcome.PlanCode);

        return Ok(new
        {
            customerToken,
            customerId = outcome.CustomerId,
            tenantId = outcome.TenantId,
            planCode = outcome.PlanCode
        });
    }
}
