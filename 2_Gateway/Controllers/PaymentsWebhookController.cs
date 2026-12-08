using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using VanAn.CoreHub.Services.Payments;

namespace VanAn.Gateway.Controllers;

/// <summary>
/// A3 Phase B: Tingee webhook cho order payments (Reseller).
/// [AllowAnonymous] — Tingee gọi server-to-server; auth = HMAC-SHA512 x-signature
/// (verify trong PaymentGatewayService qua TingeeGatewayOptions.VerifySecret).
/// Tingee retry tối đa 5 lần → mọi kết quả ngoài invalid-signature trả 200 để
/// chặt đứt retry (service đã idempotent theo (Provider, ProviderOrderRef)).
/// </summary>
[ApiController]
[Route("api/payments")]
public sealed class PaymentsWebhookController(
    PaymentGatewayService gateway, ILogger<PaymentsWebhookController> logger) : ControllerBase
{
    /// <summary>POST /api/payments/tingee/webhook — Tingee Payment Gateway event.</summary>
    [AllowAnonymous]
    [HttpPost("tingee/webhook")]
    public async Task<IActionResult> TingeeWebhook(CancellationToken ct)
    {
        using var reader = new StreamReader(Request.Body);
        var rawBody = await reader.ReadToEndAsync(ct);

        var webhookType = Request.Headers["webhook-type"].ToString();
        if (webhookType == "url-validation")
        {
            // Tingee challenge: trả plainToken + encryptedToken (HMAC-SHA256).
            // Xử lý ở tầng provider khi kích hoạt webhook thật — từ chối nhẹ để không lộ cấu hình.
            return BadRequest(new { error = "url_validation_not_supported_here" });
        }

        var timestamp = Request.Headers["x-request-timestamp"].ToString();
        var signature = Request.Headers["x-signature"].ToString();

        var result = await gateway.HandleTingeeWebhookAsync(rawBody, timestamp, signature, ct);
        return result switch
        {
            WebhookResult.InvalidSignature => Unauthorized(new { error = "invalid_signature" }),
            WebhookResult.Success => Ok(new { received = true }),
            WebhookResult.AlreadyProcessed => Ok(new { received = true, idempotent = true }),
            WebhookResult.Ignored => Ok(new { received = true, ignored = true }),
            WebhookResult.UnknownOrder => Ok(new { received = true, error = "unknown_order" }),
            WebhookResult.AmountMismatch => Ok(new { received = true, error = "amount_mismatch" }),
            _ => Ok(new { received = true })
        };
    }
}
