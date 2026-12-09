using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using VanAn.CoreHub.Services.Payments;

namespace VanAn.Gateway.Controllers;

/// <summary>
/// A3 Phase C (MVP): admin surface cho payment gateway — thay thao tác SQL tay.
/// - Config: onboard tenant lên provider (merchantId/shopId/VA sau khi Tingee
///   Master Merchant tạo sub-merchant; hoặc provider khác khi fallback).
/// - Link: tạo/trả payment link + QR cho đơn Reseller → ops gửi link cho khách,
///   webhook auto-confirm (khỏi bấm ConfirmExternalPayment thủ công).
/// Auth: SystemAdmin Bearer JWT (cross-tenant ops).
/// </summary>
[ApiController]
[Authorize(Policy = "SystemAdmin", AuthenticationSchemes = JwtBearerDefaults.AuthenticationScheme)]
[Route("api/admin/payments")]
public sealed class PaymentsAdminController(
    PaymentGatewayService gateway, ILogger<PaymentsAdminController> logger) : ControllerBase
{
    /// <summary>GET /api/admin/payments/config/{tenantId} — list config provider của tenant.</summary>
    [HttpGet("config/{tenantId:guid}")]
    public async Task<IActionResult> GetConfigs(Guid tenantId, CancellationToken ct)
    {
        var list = await gateway.GetProviderConfigsAsync(tenantId, ct);
        return Ok(list.Select(c => new
        {
            c.Provider, c.MerchantId, c.ShopId,
            c.VaAccountNumber, c.VaBankBin, c.IsActive, c.UpdatedAt
        }));
    }

    /// <summary>
    /// PUT /api/admin/payments/config — onboard/update config provider cho tenant.
    /// </summary>
    [HttpPut("config")]
    public async Task<IActionResult> UpsertConfig([FromBody] UpsertConfigRequest req, CancellationToken ct)
    {
        if (req.TenantId == Guid.Empty)
            return BadRequest(new { error = "tenantId bắt buộc." });
        if (string.IsNullOrWhiteSpace(req.Provider))
            return BadRequest(new { error = "provider bắt buộc." });

        try
        {
            var cfg = await gateway.UpsertProviderConfigAsync(
                req.TenantId, req.Provider, req.MerchantId, req.ShopId,
                req.VaAccountNumber, req.VaBankBin, req.IsActive, ct);
            return Ok(new
            {
                cfg.Provider, cfg.MerchantId, cfg.ShopId,
                cfg.VaAccountNumber, cfg.VaBankBin, cfg.IsActive
            });
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { error = ex.Message });
        }
    }

    /// <summary>
    /// POST /api/admin/payments/link — tạo/lấy payment link cho đơn Reseller.
    /// Idempotent: đơn đã có link Pending cùng amount → trả lại link cũ.
    /// </summary>
    [HttpPost("link")]
    public async Task<IActionResult> CreateLink([FromBody] CreateLinkRequest req, CancellationToken ct)
    {
        if (req.OrderId == Guid.Empty)
            return BadRequest(new { error = "orderId bắt buộc." });
        if (req.TenantId == Guid.Empty)
            return BadRequest(new { error = "tenantId bắt buộc." });

        try
        {
            var gp = await gateway.CreateLinkAsync(
                req.TenantId, req.OrderId, req.ReturnUrl, req.Provider, ct);
            return Ok(ToDto(gp));
        }
        catch (InvalidOperationException ex)
        {
            logger.LogWarning(ex, "Create payment link failed: order={Order} tenant={Tenant}",
                req.OrderId, req.TenantId);
            return BadRequest(new { error = ex.Message });
        }
    }

    /// <summary>GET /api/admin/payments/link/{orderId} — payment mới nhất của đơn (QR/status).</summary>
    [HttpGet("link/{orderId:guid}")]
    public async Task<IActionResult> GetLink(Guid orderId, CancellationToken ct)
    {
        var gp = await gateway.GetPaymentForOrderAsync(orderId, ct);
        return gp == null ? NotFound(new { error = "no_payment_link" }) : Ok(ToDto(gp));
    }

    private static object ToDto(VanAn.Shared.Domain.Aggregates.PaymentAggregate.GatewayPayment gp) => new
    {
        gp.OrderId,
        gp.Provider,
        gp.ProviderOrderRef,
        gp.Amount,
        gp.CheckoutUrl,
        gp.QrCodeContent,
        Status = gp.Status.ToString(),
        gp.PaidAt,
        gp.ProviderReference
    };

    public sealed record UpsertConfigRequest(
        Guid TenantId, string Provider, string? MerchantId, string? ShopId,
        string? VaAccountNumber, string? VaBankBin, bool IsActive = true);

    public sealed record CreateLinkRequest(
        Guid TenantId, Guid OrderId, string? ReturnUrl = null, string? Provider = null);
}
