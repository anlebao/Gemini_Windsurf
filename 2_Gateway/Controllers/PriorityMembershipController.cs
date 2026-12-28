using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using VanAn.CoreHub.Services.Priority;
using VanAn.Gateway.Services;
using VanAn.Shared.Domain;

namespace VanAn.Gateway.Controllers;

/// <summary>
/// PR3B customer-facing Priority membership endpoints. Authentication is the KhachLink
/// X-Customer-Token boundary — customerId can never come from body/path. This controller
/// performs validation/error mapping only; all policy lives in IPrioritySubscriptionService.
/// </summary>
[ApiController]
[Route("api/v1/priority/membership")]
public class PriorityMembershipController(
    IPrioritySubscriptionService subscriptionService,
    IHttpClientFactory httpClientFactory,
    IConfiguration config,
    IPriorityMechanismGate mechanismGate,
    IPriorityCreditWalletService creditWallet) : ControllerBase
{
    /// <summary>Kill switch card §deployment: flag OFF → membership display ẩn (404).</summary>
    private bool FeatureEnabled
        => !string.Equals(config["PrioritySubscription:Enabled"], "false", StringComparison.OrdinalIgnoreCase);

    /// <summary>PR6A (SRS v2.1 D-TGL1): compose static config kill-switch AND runtime mechanism gate —
    /// cả 2 phải cho phép. Mechanism Subscription global default OFF (D-TGL3) nên behavior mặc định
    /// không đổi; SystemAdmin bật runtime được qua /admin/priority-mechanisms mà không cần deploy.</summary>
    private async Task<bool> SubscriptionAllowedAsync(CancellationToken ct)
        => FeatureEnabled && await mechanismGate.IsActiveAsync(PriorityMechanism.Subscription, ct: ct);

    /// <summary>Membership hiện tại của khách (level + hạn + trạng thái gia hạn).</summary>
    [HttpGet("me")]
    [AllowAnonymous]
    public async Task<IActionResult> Me()
    {
        if (!await SubscriptionAllowedAsync(HttpContext.RequestAborted))
            return NotFound(new { error = "membership_disabled" });
        var (customerId, error) = await GetCustomerIdFromTokenAsync();
        if (error is not null) return error;
        return Ok(await subscriptionService.GetMyMembershipAsync(
            customerId!.Value, ct: HttpContext.RequestAborted));
    }

    /// <summary>
    /// Subscribe gói Premium — tạo payment link (Tingee/VietQR) cho kỳ đầu.
    /// C4: thin adapter — period resolve sang catalog plan; caller mới nên dùng
    /// POST subscribe-plan với planCode tường minh (single price source = catalog).
    /// </summary>
    [HttpPost("subscribe")]
    [AllowAnonymous]
    [EnableRateLimiting("priority-write")]
    public async Task<IActionResult> Subscribe([FromBody] SubscribeRequest req)
    {
        var (customerId, error) = await GetCustomerIdFromTokenAsync();
        if (error is not null) return error;
        if (!await SubscriptionAllowedAsync(HttpContext.RequestAborted))
            return StatusCode(503, new { error = "membership_disabled" });
        if (!Enum.IsDefined(req.Period) || req.Period == SubscriptionPeriod.Ticket)
            return BadRequest(new { error = "period phải là Monthly (1) hoặc Annual (2); vé mua qua subscribe-plan." });

        var result = await subscriptionService.SubscribeAsync(
            customerId!.Value, req.Period, req.ReturnUrl, ct: HttpContext.RequestAborted);
        return result.Success
            ? Ok(result)
            : result.Error switch
            {
                "already_subscribed" => Conflict(new { error = result.Error }),
                "membership_disabled" or "price_not_configured" => StatusCode(503, new { error = result.Error }),
                _ => BadRequest(new { error = result.Error })
            };
    }

    /// <summary>PR6C (SRS v2.2): catalog plans đang bán — vé VIP + membership cho plan picker.</summary>
    [HttpGet("plans")]
    [AllowAnonymous]
    public async Task<IActionResult> Plans()
    {
        if (!FeatureEnabled)
            return NotFound(new { error = "membership_disabled" });
        return Ok(await subscriptionService.GetActivePlansAsync(HttpContext.RequestAborted));
    }

    /// <summary>PR6C: mua theo plan catalog — payment confirm grant credit vào ví (burn-down).</summary>
    [HttpPost("subscribe-plan")]
    [AllowAnonymous]
    [EnableRateLimiting("priority-write")]
    public async Task<IActionResult> SubscribePlan([FromBody] SubscribePlanRequest req)
    {
        var (customerId, error) = await GetCustomerIdFromTokenAsync();
        if (error is not null) return error;
        if (!FeatureEnabled)
            return StatusCode(503, new { error = "membership_disabled" });
        if (string.IsNullOrWhiteSpace(req.PlanCode) || req.PlanCode.Length > 50)
            return BadRequest(new { error = "planCode required." });

        var result = await subscriptionService.SubscribePlanAsync(
            customerId!.Value, req.PlanCode.Trim().ToLowerInvariant(), req.ReturnUrl, ct: HttpContext.RequestAborted);
        return result.Success
            ? Ok(result)
            : result.Error switch
            {
                "already_subscribed" => Conflict(new { error = result.Error }),
                "silo_not_enabled" => StatusCode(403, new { error = result.Error }),
                "mechanism_disabled" or "membership_disabled" or "price_not_configured" or "plan_inactive"
                    => StatusCode(503, new { error = result.Error }),
                _ => BadRequest(new { error = result.Error })
            };
    }

    /// <summary>PR6C: ví credit VIP của khách — balance + lots (FEFO order).</summary>
    [HttpGet("wallet")]
    [AllowAnonymous]
    public async Task<IActionResult> Wallet()
    {
        // Không gate theo feature flag — credit là giá trị khách đã trả, luôn phải xem được.
        var (customerId, error) = await GetCustomerIdFromTokenAsync();
        if (error is not null) return error;
        return Ok(await creditWallet.GetMyWalletAsync(customerId!.Value, HttpContext.RequestAborted));
    }

    /// <summary>Cancel = end-of-period — hiệu lực giữ đến CurrentPeriodEnd, không hoàn tiền phần chưa dùng.</summary>
    [HttpPost("cancel")]
    [AllowAnonymous]
    [EnableRateLimiting("priority-write")]
    public async Task<IActionResult> Cancel([FromBody] CancelMembershipRequest? req)
    {
        var (customerId, error) = await GetCustomerIdFromTokenAsync();
        if (error is not null) return error;
        var ok = await subscriptionService.CancelAsync(
            customerId!.Value, req?.Reason, ct: HttpContext.RequestAborted);
        return ok ? Ok(new { cancelled = true }) : NotFound(new { error = "no_active_subscription" });
    }

    private async Task<(Guid? CustomerId, IActionResult? Error)> GetCustomerIdFromTokenAsync()
    {
        if (!Request.Headers.TryGetValue("X-Customer-Token", out var token) || string.IsNullOrWhiteSpace(token))
            return (null, Unauthorized(new { error = "X-Customer-Token header is required." }));

        var (status, customerId) = await CustomerTokenValidationHelper.ValidateAsync(
            httpClientFactory, token.ToString(), HttpContext.RequestAborted);

        if (status == CustomerTokenValidationStatus.InvalidToken)
            return (null, Unauthorized(new { error = "Token không hợp lệ hoặc đã hết hạn." }));
        if (status != CustomerTokenValidationStatus.Valid || customerId is null)
            return (null, StatusCode(StatusCodes.Status503ServiceUnavailable, new { error = "Dịch vụ đang bảo trì, vui lòng thử lại sau." }));
        return (customerId, null);
    }
}

public sealed record SubscribeRequest(SubscriptionPeriod Period, string? ReturnUrl);
public sealed record SubscribePlanRequest(string PlanCode, string? ReturnUrl);
public sealed record CancelMembershipRequest(string? Reason);
