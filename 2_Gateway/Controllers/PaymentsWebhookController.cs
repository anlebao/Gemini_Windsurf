using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using VanAn.CoreHub.Services.Payments;

namespace VanAn.Gateway.Controllers;

/// <summary>
/// A3 Phase B+C: payment-gateway webhooks cho order payments (Reseller) —
/// provider-agnostic: POST /api/payments/{provider}/webhook với {provider} =
/// "tingee" hiện tại, chỗ sẵn cho "payos"/provider khác khi fallback.
/// [AllowAnonymous] — provider gọi server-to-server; auth = chữ ký riêng của
/// từng provider (verify trong IPaymentProvider.TryVerifyAndParseWebhook).
/// Retry của provider → mọi kết quả ngoài invalid-signature trả 200 để chặt
/// retry (service đã idempotent theo (Provider, ProviderOrderRef)).
/// </summary>
[ApiController]
[Route("api/payments")]
public sealed class PaymentsWebhookController(
    PaymentGatewayService gateway, ILogger<PaymentsWebhookController> logger) : ControllerBase
{
    /// <summary>POST /api/payments/{provider}/webhook — payment event từ provider.</summary>
    [AllowAnonymous]
    [HttpPost("{provider}/webhook")]
    public async Task<IActionResult> Webhook(string provider, CancellationToken ct)
    {
        using var reader = new StreamReader(Request.Body);
        var rawBody = await reader.ReadToEndAsync(ct);

        // Tingee challenge handshake khi đăng ký webhook trên dashboard:
        // webhook-type=url-validation, body {plainToken} → trả {plainToken, encryptedToken}.
        if (Request.Headers["webhook-type"].ToString() == "url-validation")
        {
            return gateway.TryHandleUrlValidation(provider, rawBody, out var validationResp)
                ? Ok(validationResp)
                : BadRequest(new { error = "url_validation_failed" });
        }

        var headers = Request.Headers.ToDictionary(
            h => h.Key, h => h.Value.ToString(), StringComparer.OrdinalIgnoreCase);

        WebhookResult result;
        try
        {
            result = await gateway.HandleWebhookAsync(provider, rawBody, headers, ct);
        }
        catch (InvalidOperationException ex)
        {
            // Provider chưa đăng ký DI — lỗi cấu hình, không retry.
            logger.LogWarning(ex, "Webhook rejected: unregistered provider '{Provider}'", provider);
            return BadRequest(new { error = "unknown_provider" });
        }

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
