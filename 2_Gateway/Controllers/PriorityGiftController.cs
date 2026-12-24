using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using VanAn.CoreHub.Services.Priority;
using VanAn.Gateway.Services;

namespace VanAn.Gateway.Controllers;

/// <summary>
/// PR6F (SRS v2.1 ONB-4): gift VIP endpoints. Customer auth qua X-Customer-Token boundary
/// (customerId không bao giờ từ body/path). GET info là public — chỉ trả dữ liệu không-PII
/// (plan name/duration/status), KHÔNG lộ purchaser/redeemer.
/// </summary>
[ApiController]
[Route("api/v1/priority/gifts")]
public class PriorityGiftController(
    IPriorityGiftService giftService,
    IHttpClientFactory httpClientFactory) : ControllerBase
{
    /// <summary>Mua gift — tạo claim code + payment link. Người mua trả tiền xong gửi code cho người nhận.</summary>
    [HttpPost]
    [AllowAnonymous]
    [EnableRateLimiting("priority-write")]
    public async Task<IActionResult> CreateGift([FromBody] CreateGiftRequest req)
    {
        var (customerId, error) = await GetCustomerIdFromTokenAsync();
        if (error is not null) return error;
        if (string.IsNullOrWhiteSpace(req.PlanCode))
            return BadRequest(new { error = "plan_required" });

        var result = await giftService.CreateGiftAsync(
            customerId!.Value, req.PlanCode, req.ReturnUrl, ct: HttpContext.RequestAborted);
        return result.Success
            ? Ok(new { result.Code, result.CheckoutUrl })
            : result.Error switch
            {
                "mechanism_disabled" or "plan_inactive" or "price_not_configured"
                    => StatusCode(503, new { error = result.Error }),
                "plan_not_found" => NotFound(new { error = result.Error }),
                _ => BadRequest(new { error = result.Error })
            };
    }

    /// <summary>Thông tin public của gift code — claim page hiển thị gói trước khi redeem.
    /// KHÔNG cần auth, KHÔNG trả PII.</summary>
    [HttpGet("{code}")]
    [AllowAnonymous]
    public async Task<IActionResult> GetInfo(string code)
    {
        var info = await giftService.GetGiftInfoAsync(code, HttpContext.RequestAborted);
        if (!info.Found) return NotFound(new { error = "code_not_found" });
        return Ok(new
        {
            status = info.Status,
            planName = info.PlanNameVi,
            durationDays = info.DurationDays,
            claimable = info.Claimable,
            claimExpiresAt = info.ClaimExpiresAtUtc,
        });
    }

    /// <summary>Redeem gift code — kích hoạt subscription + credit cho người redeem (đang login).</summary>
    [HttpPost("{code}/redeem")]
    [AllowAnonymous]
    [EnableRateLimiting("priority-write")]
    public async Task<IActionResult> Redeem(string code)
    {
        var (customerId, error) = await GetCustomerIdFromTokenAsync();
        if (error is not null) return error;

        var result = await giftService.RedeemAsync(code, customerId!.Value, ct: HttpContext.RequestAborted);
        return result.Success
            ? Ok(new { result.SubscriptionId, planName = result.PlanNameVi })
            : result.Error switch
            {
                "code_not_found" => NotFound(new { error = result.Error }),
                "code_already_redeemed" or "already_subscribed" => Conflict(new { error = result.Error }),
                "code_expired" or "payment_pending" => Conflict(new { error = result.Error }),
                _ => BadRequest(new { error = result.Error })
            };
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

public sealed record CreateGiftRequest(string PlanCode, string? ReturnUrl);
