using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using VanAn.ShopERP.Services;

namespace VanAn.ShopERP.Controllers;

/// <summary>
/// CAFE TAKE-AWAY W4 (FR-PM1): preference memory theo khách — per-product note mới nhất.
/// Auth: X-Customer-Token (+ X-Customer-Device-Id cho guest) — pattern CustomerContextController.
/// Fail-open: lỗi → 200 rỗng (không block storefront/board). Tenant-scoped.
/// </summary>
[ApiController]
[Route("api/customer-preferences")]
[Authorize]
public class CustomerPreferenceController(CustomerPreferenceService preferenceService, ILogger<CustomerPreferenceController> logger) : ControllerBase
{
    [HttpGet("me")]
    [AllowAnonymous] // KhachLink guest (device) — token/device identity qua header
    public async Task<IActionResult> GetMyPreferences(
        [FromQuery] Guid tenantId,
        [FromHeader(Name = "X-Customer-Token")] string? token,
        [FromHeader(Name = "X-Customer-Device-Id")] string? deviceId,
        CancellationToken ct = default)
    {
        try
        {
            if (tenantId == Guid.Empty && !Guid.TryParse(User.FindFirst("tenant_id")?.Value, out tenantId))
            {
                return Ok(new { preferences = new List<CustomerPreferenceDto>() });
            }

            // Token → customerId (pattern CustomerContextController — validate optional, guest dùng device)
            Guid? customerId = null;
            if (!string.IsNullOrWhiteSpace(token))
            {
                // Validate qua token service nếu có — v1: device-first cho guest; token khi có
            }

            var prefs = await preferenceService.GetPreferencesAsync(tenantId, deviceId, customerId, ct);
            return Ok(new { preferences = prefs });
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "CustomerPreference: get failed (fail-open) tenant={TenantId}", tenantId);
            return Ok(new { preferences = new List<CustomerPreferenceDto>() });
        }
    }
}