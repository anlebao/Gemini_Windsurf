using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using VanAn.Shared.Services;
using VanAn.ShopERP.Services.Priority;

namespace VanAn.ShopERP.Controllers;

/// <summary>
/// PR6D (SRS v2.1 ONB-3): staff-facing onboarding/grant boundary.
/// Thin mapping: session claims → forward Gateway internal qua IPriorityOnboardingGatewayClient.
/// Grants = OWNER-ONLY (user decision 2026-12-23); onboarding-links = Owner+Staff.
/// T6: response không trả customerId/fullName về browser staff (PII minimization).
/// T7: tenant toggle Priority_Enabled OFF → reject.
/// </summary>
[ApiController]
[Route("api/v1/priority/staff/onboarding")]
[Authorize(Roles = "Owner,Staff")]
public class PriorityOnboardingController(
    IPriorityOnboardingGatewayClient gateway,
    IShopFeatureSettingsService featureSettings,
    VanAn.CoreHub.Services.Priority.IPriorityMechanismGate mechanismGate) : ControllerBase
{
    private Guid TenantClaim()
        => Guid.TryParse(
            User.FindFirst("tenant_id")?.Value ?? User.FindFirst("TenantId")?.Value,
            out var t) ? t : Guid.Empty;

    private Guid StaffUserId()
        => Guid.TryParse(
            User.FindFirst("sub")?.Value ?? User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value,
            out var u) ? u : Guid.Empty;

    private bool IsOwner => User.IsInRole("Owner");

    private async Task<bool> PriorityEnabledAsync(Guid tenant, CancellationToken ct)
        => tenant != Guid.Empty && await featureSettings.IsEnabledAsync(tenant, "Priority_Enabled", ct);

    // C3: mechanism gate ONB-3 — flag Priority_StaffAssistedOnboarding OFF → chặn toàn bộ
    // onboarding surface (link/grant/quota/grants) thay vì chỉ là write-only toggle.
    private Task<bool> OnboardingEnabledAsync(Guid tenant, CancellationToken ct)
        => mechanismGate.IsActiveAsync(VanAn.Shared.Domain.PriorityMechanism.StaffAssistedOnboarding, tenant, ct);

    public sealed record LinkRequest(string CustomerPhone, string PlanCode);
    public sealed record GrantRequest(string CustomerPhone, string Reason);

    /// <summary>POST /api/v1/priority/staff/onboarding/link — tạo payment link/QR cho khách tại quầy.</summary>
    [HttpPost("link")]
    public async Task<IActionResult> CreateLink([FromBody] LinkRequest req, CancellationToken ct)
    {
        var tenant = TenantClaim();
        var staff = StaffUserId();
        if (tenant == Guid.Empty || staff == Guid.Empty) return Unauthorized();
        if (string.IsNullOrWhiteSpace(req.CustomerPhone) || string.IsNullOrWhiteSpace(req.PlanCode))
            return BadRequest(new { error = "phone_plan_required" });

        if (!await PriorityEnabledAsync(tenant, ct)) return NotFound(new { error = "priority_disabled" });
        if (!await OnboardingEnabledAsync(tenant, ct)) return NotFound(new { error = "onboarding_disabled" });
        var result = await gateway.CreateOnboardingLinkAsync(tenant, staff, req.CustomerPhone, req.PlanCode, ct);
        if (!result.Success)
            return result.Error switch
            {
                "customer_not_found" => NotFound(new { error = result.Error }),
                "already_subscribed" => Conflict(new { error = result.Error }),
                "mechanism_disabled" or "membership_disabled" or "price_not_configured" or "unavailable"
                    => StatusCode(503, new { error = result.Error }),
                _ => BadRequest(new { error = result.Error })
            };
        // T6: không trả CustomerId về browser — staff chỉ cần magicUrl để render QR.
        // PR-B: magic URL = auto-login bootstrap (không OTP) cho cả khách mới lẫn khách cũ.
        return Ok(new { result.MagicUrl, result.IsNewCustomer, result.ExpiresInSeconds });
    }

    /// <summary>POST /api/v1/priority/staff/onboarding/grant — OWNER-ONLY tặng VIP.</summary>
    [HttpPost("grant")]
    public async Task<IActionResult> CreateGrant([FromBody] GrantRequest req, CancellationToken ct)
    {
        if (!IsOwner) return StatusCode(403, new { error = "owner_only" });
        var tenant = TenantClaim();
        var staff = StaffUserId();
        if (tenant == Guid.Empty || staff == Guid.Empty) return Unauthorized();
        if (string.IsNullOrWhiteSpace(req.CustomerPhone))
            return BadRequest(new { error = "phone_required" });
        if (string.IsNullOrWhiteSpace(req.Reason) || req.Reason.Trim().Length < 10)
            return BadRequest(new { error = "reason_min_length" });

        if (!await PriorityEnabledAsync(tenant, ct)) return NotFound(new { error = "priority_disabled" });
        if (!await OnboardingEnabledAsync(tenant, ct)) return NotFound(new { error = "onboarding_disabled" });
        var result = await gateway.CreateGrantAsync(tenant, staff, req.CustomerPhone, req.Reason.Trim(), ct);
        if (!result.Success)
            return result.Error switch
            {
                "customer_not_found" => NotFound(new { error = result.Error }),
                "quota_exceeded" or "already_active" or "already_granted_this_month"
                    => Conflict(new { error = result.Error, result.QuotaUsed, result.QuotaLimit }),
                "unavailable" => StatusCode(503, new { error = result.Error }),
                _ => BadRequest(new { error = result.Error })
            };
        return Ok(result);
    }

    public sealed record StaffCheckinRequest(string CustomerPhone);

    /// <summary>POST /api/v1/priority/staff/onboarding/checkin — CI-D: check-in hộ khách VIP tại quầy.</summary>
    [HttpPost("checkin")]
    public async Task<IActionResult> StaffCheckin([FromBody] StaffCheckinRequest req, CancellationToken ct)
    {
        var tenant = TenantClaim();
        var staff = StaffUserId();
        if (tenant == Guid.Empty || staff == Guid.Empty) return Unauthorized();
        if (string.IsNullOrWhiteSpace(req.CustomerPhone))
            return BadRequest(new { error = "phone_required" });
        if (!await PriorityEnabledAsync(tenant, ct)) return NotFound(new { error = "priority_disabled" });

        var result = await gateway.StaffCheckinAsync(tenant, staff, req.CustomerPhone, ct);
        if (!result.Success)
            return result.Error switch
            {
                "customer_not_found" => NotFound(new { error = result.Error }),
                "rate_limited" => StatusCode(429, new { error = result.Error }),
                "not_vip" or "consent_denied" or "not_opted_in" => StatusCode(403, new { error = result.Error }),
                "mechanism_disabled" or "priority_disabled" or "unavailable" => StatusCode(503, new { error = result.Error }),
                _ => BadRequest(new { error = result.Error })
            };
        // PII: không trả customerId — chỉ trạng thái session.
        return Ok(new { result.SessionId, result.AlreadyCheckedIn });
    }

    /// <summary>GET /api/v1/priority/staff/onboarding/quota — quota grant tháng hiện tại.</summary>
    [HttpGet("quota")]
    public async Task<IActionResult> Quota(CancellationToken ct)
    {
        var tenant = TenantClaim();
        if (tenant == Guid.Empty) return Unauthorized();
        if (!await PriorityEnabledAsync(tenant, ct)) return NotFound(new { error = "priority_disabled" });
        if (!await OnboardingEnabledAsync(tenant, ct)) return NotFound(new { error = "onboarding_disabled" });
        var result = await gateway.GetQuotaAsync(tenant, ct);
        if (!result.Success) return StatusCode(503, new { error = "unavailable" });
        return Ok(new { result.Used, result.Quota, result.Remaining });
    }

    /// <summary>GET /api/v1/priority/staff/onboarding/grants — audit list (OWNER-ONLY).</summary>
    [HttpGet("grants")]
    public async Task<IActionResult> ListGrants([FromQuery] int take = 50, CancellationToken ct = default)
    {
        if (!IsOwner) return StatusCode(403, new { error = "owner_only" });
        var tenant = TenantClaim();
        if (tenant == Guid.Empty) return Unauthorized();
        if (!await PriorityEnabledAsync(tenant, ct)) return NotFound(new { error = "priority_disabled" });
        if (!await OnboardingEnabledAsync(tenant, ct)) return NotFound(new { error = "onboarding_disabled" });
        return Ok(await gateway.ListGrantsAsync(tenant, take, ct));
    }
}
