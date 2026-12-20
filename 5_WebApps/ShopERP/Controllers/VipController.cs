using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using VanAn.CoreHub.Services.Priority;
using VanAn.Shared.Domain;
using VanAn.ShopERP.Infrastructure;
using VanAn.ShopERP.Services;

namespace VanAn.ShopERP.Controllers;

/// <summary>
/// PR2E (VanAn Priority VIP): customer display + owner config endpoints.
/// - GET  /api/tenants/{id}/vip/me            — customer token; rank per CURRENT tenant (AC-07,
///   không aggregate xuyên tenant); flag OFF hoặc tenant chưa cấu hình → rank None.
/// - PUT  /api/tenants/{id}/vip/thresholds    — owner; forward qua LoyaltyConfigApiClient →
///   Gateway PG (LoyaltyTenantConfig canonical ở PG — ShopERP Ignore entity đó).
/// - PUT  /api/tenants/{id}/vip/benefits/{customerId} — owner; benefit override JSON ≤4KB → 400 invalid.
/// </summary>
[ApiController]
[Route("api/tenants/{tenantId:guid}/vip")]
public class VipController(
    ITenantVIPProfileService vipService,
    ShopERPDbContext db,
    ICustomerTokenService customerTokenService,
    LoyaltyConfigApiClient loyaltyConfigClient,
    ILogger<VipController> logger) : ControllerBase
{
    /// <summary>Customer-facing rank display — X-Customer-Token header.</summary>
    [HttpGet("me")]
    [AllowAnonymous]
    public async Task<IActionResult> GetMyVip(
        Guid tenantId, [FromHeader(Name = "X-Customer-Token")] string? token, CancellationToken ct)
    {
        var customerId = customerTokenService.ValidateToken(token ?? "");
        if (!customerId.HasValue)
            return Unauthorized(new { error = "Token không hợp lệ hoặc đã hết hạn." });

        var customer = await db.Customers
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(c => c.Id == customerId.Value, ct);
        if (customer is null)
            return NotFound(new { error = "Không tìm thấy khách hàng." });

        // T15/AC-02: token phải thuộc tenant này — cross-tenant không lộ gì (403, không trả data A).
        if (customer.TenantId != new TenantId(tenantId))
            return Forbid();

        var dto = await vipService.GetVIPDisplayAsync(new TenantId(tenantId), customerId.Value, ct);
        return Ok(new
        {
            tenantId,
            customerId = customerId.Value,
            configured = dto.Configured,
            rank = dto.Rank == VIPRank.None ? null : dto.Rank.ToString(),
            points = dto.Points,
            nextThresholdPoints = dto.NextThresholdPoints,
            benefits = dto.BenefitsJson,
            rankComputedAt = dto.RankComputedAt,
            rankConfigVersion = dto.RankConfigVersion
        });
    }

    public sealed record VipThresholdsBody(int? Silver, int? Gold, int? Platinum);

    /// <summary>Owner: set rank thresholds — null cả 3 = tắt rank. Gateway validate strict ascending → 400.</summary>
    [HttpPut("thresholds")]
    [Authorize]
    public async Task<IActionResult> SetThresholds(
        Guid tenantId, [FromBody] VipThresholdsBody body, CancellationToken ct)
    {
        if (!IsTenantAuthorized(tenantId)) return Forbid();
        try
        {
            var dto = await loyaltyConfigClient.UpdateRankThresholdsAsync(
                tenantId, body?.Silver, body?.Gold, body?.Platinum, ct);
            logger.LogInformation("VIP thresholds updated tenant={TenantId} → silver={S} gold={G} platinum={P}",
                tenantId, body?.Silver, body?.Gold, body?.Platinum);
            return Ok(new
            {
                dto.TenantId, dto.RankSilverThreshold, dto.RankGoldThreshold,
                dto.RankPlatinumThreshold, dto.RankConfigVersion
            });
        }
        catch (HttpRequestException ex)
        {
            return BadRequest(new { error = $"Gateway từ chối: {ex.Message}" });
        }
    }

    public sealed record VipBenefitsBody(string? OverridesJson);

    /// <summary>Owner: benefit override cho 1 khách — JSON object ≤4KB; null/empty = xoá override. Invalid → 400.</summary>
    [HttpPut("benefits/{customerId:guid}")]
    [Authorize]
    public async Task<IActionResult> SetBenefits(
        Guid tenantId, Guid customerId, [FromBody] VipBenefitsBody body, CancellationToken ct)
    {
        if (!IsTenantAuthorized(tenantId)) return Forbid();
        try
        {
            var profile = await vipService.SetBenefitOverridesAsync(
                new TenantId(tenantId), customerId, body?.OverridesJson, ct);
            return Ok(new
            {
                profile.CustomerId,
                rank = profile.CurrentRank.ToString(),
                benefits = profile.BenefitOverridesJson
            });
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { error = ex.Message });
        }
    }

    /// <summary>Owner: force recompute 1 khách (manual refresh — card §4.1 trigger list).</summary>
    [HttpPost("recompute/{customerId:guid}")]
    [Authorize]
    public async Task<IActionResult> Recompute(Guid tenantId, Guid customerId, CancellationToken ct)
    {
        if (!IsTenantAuthorized(tenantId)) return Forbid();
        var rank = await vipService.RecomputeRankAsync(new TenantId(tenantId), customerId, null, ct);
        return Ok(new { customerId, rank = rank.ToString() });
    }

    /// <summary>TenantId claim (staff auth) phải khớp route — sysadmin không có claim → allow.</summary>
    private bool IsTenantAuthorized(Guid tenantId)
    {
        var raw = User.FindFirst("TenantId")?.Value;
        return !Guid.TryParse(raw, out var tid) || tid == tenantId;
    }
}
