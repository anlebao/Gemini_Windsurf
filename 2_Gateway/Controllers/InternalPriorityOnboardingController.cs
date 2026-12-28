using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using VanAn.CoreHub.Infrastructure;
using VanAn.CoreHub.Services.Priority;
using VanAn.Gateway.Filters;
using VanAn.Shared.Domain;

namespace VanAn.Gateway.Controllers;

/// <summary>
/// PR6D (SRS v2.1 ONB-3): staff-assisted onboarding surface — internal service-to-service only.
/// ShopERP (staff session authority) validate owner/staff role trước rồi forward qua đây
/// kèm InternalApiKey — cùng pattern InternalPriorityConsentController (PR4B).
///
/// 2 luồng:
/// 1. onboarding-links: staff chọn plan → payment link/QR gắn customer (resolve bằng phone)
///    → khách quét QR thanh toán tại quầy → webhook activate (reuse PR6C purchase flow).
/// 2. grants: owner tặng VIP (credit + membership trial 30d) — quota 20/tenant/tháng,
///    reason ≥10 ký tự, audit đầy đủ GrantedByUserId/GrantedTenantId/GrantReason.
/// </summary>
[ApiController]
[Route("api/internal/priority")]
[AllowAnonymous]
[InternalApiKey]
public class InternalPriorityOnboardingController(
    IVanAnDbContext db,
    IPrioritySubscriptionService subscriptionService,
    IPriorityGrantService grantService,
    IPriorityMechanismGate mechanismGate,
    VanAn.Gateway.Services.Priority.IPriorityStaffCheckinService staffCheckins,
    VanAn.Gateway.Services.Priority.IPrioritySessionGatewayService sessionGateway,
    IConfiguration configuration) : ControllerBase
{
    public sealed record OnboardingLinkRequest(
        Guid TenantId, Guid StaffUserId, string CustomerPhone, string PlanCode, string? ReturnUrl);

    public sealed record GrantRequest(
        Guid TenantId, Guid StaffUserId, string CustomerPhone, string Reason);

    /// <summary>POST /api/internal/priority/onboarding-links — tạo payment link cho khách tại quầy.</summary>
    [HttpPost("onboarding-links")]
    public async Task<IActionResult> CreateOnboardingLink([FromBody] OnboardingLinkRequest req, CancellationToken ct)
    {
        Response.Headers.CacheControl = "no-store";
        if (req.TenantId == Guid.Empty || req.StaffUserId == Guid.Empty)
            return BadRequest(new { error = "tenant_staff_required" });
        if (string.IsNullOrWhiteSpace(req.PlanCode))
            return BadRequest(new { error = "plan_required" });
        // C3: flag ONB-3 OFF → chặn ngay tại Gateway, không chỉ UI/ShopERP proxy.
        if (!await mechanismGate.IsActiveAsync(PriorityMechanism.StaffAssistedOnboarding, req.TenantId, ct))
            return StatusCode(503, new { error = "mechanism_disabled" });

        // PR-B (magic QR): luôn mint bootstrap token qua ShopERP — khách quét là auto-login,
        // không cần OTP, kể cả khách đã có tài khoản. Subscribe xảy ra lúc consume
        // (uniform path — không race PG-sync, không cần lưu checkoutUrl).
        var bootstrapResp = await sessionGateway.ForwardCreateBootstrapAsync(
            req.TenantId, req.StaffUserId, req.CustomerPhone, null, req.PlanCode, ct);
        if (!bootstrapResp.IsSuccessStatusCode)
        {
            var body = await bootstrapResp.Content.ReadAsStringAsync(ct);
            return StatusCode((int)bootstrapResp.StatusCode == 200 ? 502 : (int)bootstrapResp.StatusCode,
                new { error = "bootstrap_failed", detail = body.Length <= 300 ? body : body[..300] });
        }

        var payload = await bootstrapResp.Content.ReadFromJsonAsync<BootstrapWireResponse>(cancellationToken: ct);
        if (payload is null || string.IsNullOrWhiteSpace(payload.BootstrapToken))
            return StatusCode(502, new { error = "bootstrap_bad_response" });

        var baseUrl = configuration["PriorityOnboarding:MagicBaseUrl"]?.TrimEnd('/');
        if (string.IsNullOrWhiteSpace(baseUrl))
            return StatusCode(503, new { error = "magic_base_url_not_configured" });

        // tenantId nhúng trong path để consume routing multi-VPS đúng ShopERP instance.
        var magicUrl = $"{baseUrl}/priority/magic/{req.TenantId}/{payload.BootstrapToken}";

        return Ok(new
        {
            customerId = payload.CustomerId,
            isNewCustomer = payload.IsNewCustomer,
            magicUrl,
            expiresInSeconds = payload.ExpiresInSeconds,
        });
    }

    /// <summary>Wire shape từ ShopERP internal bootstrap (camelCase JSON).</summary>
    private sealed class BootstrapWireResponse
    {
        public string? BootstrapToken { get; set; }
        public Guid CustomerId { get; set; }
        public bool IsNewCustomer { get; set; }
        public int ExpiresInSeconds { get; set; }
    }

    /// <summary>POST /api/internal/priority/grants — owner tặng VIP (credit + trial 30d).</summary>
    [HttpPost("grants")]
    public async Task<IActionResult> CreateGrant([FromBody] GrantRequest req, CancellationToken ct)
    {
        Response.Headers.CacheControl = "no-store";
        if (req.TenantId == Guid.Empty || req.StaffUserId == Guid.Empty)
            return BadRequest(new { error = "tenant_staff_required" });
        if (string.IsNullOrWhiteSpace(req.Reason) || req.Reason.Trim().Length < 10)
            return BadRequest(new { error = "reason_min_length" });
        if (!await mechanismGate.IsActiveAsync(PriorityMechanism.StaffAssistedOnboarding, req.TenantId, ct))
            return StatusCode(503, new { error = "mechanism_disabled" });

        var customerId = await ResolveCustomerByPhoneAsync(req.CustomerPhone, ct);
        if (customerId is null)
            return NotFound(new { error = "customer_not_found", hint = "Khách chưa có tài khoản KhachLink với SĐT này." });

        var result = await grantService.GrantAsync(
            req.TenantId, req.StaffUserId, customerId.Value, req.Reason, ct: ct);
        if (!result.Success)
            return result.Error switch
            {
                "quota_exceeded" => Conflict(new { error = result.Error, result.QuotaUsed, result.QuotaLimit }),
                "already_active" or "already_granted_this_month" => Conflict(new { error = result.Error }),
                _ => BadRequest(new { error = result.Error })
            };

        return Ok(new
        {
            subscriptionId = result.SubscriptionId,
            customerId = customerId.Value,
            creditGrantedVnd = result.CreditGrantedVnd,
            membershipEndsAt = result.MembershipEndsAt,
            quotaUsed = result.QuotaUsed,
            quotaLimit = result.QuotaLimit,
        });
    }

    /// <summary>GET /api/internal/priority/grants/quota?tenantId= — quota usage tháng hiện tại.</summary>
    [HttpGet("grants/quota")]
    public async Task<IActionResult> Quota([FromQuery] Guid tenantId, CancellationToken ct)
    {
        Response.Headers.CacheControl = "no-store";
        if (tenantId == Guid.Empty) return BadRequest(new { error = "tenant_required" });
        var (used, quota) = await grantService.GetQuotaUsageAsync(tenantId, ct: ct);
        return Ok(new { used, quota, remaining = Math.Max(0, quota - used) });
    }

    /// <summary>
    /// GET /api/internal/priority/grants?tenantId=&take= — audit list.
    /// tenantId rỗng = cross-tenant (SystemAdmin surface — ShopERP proxy chỉ expose cho admin).
    /// </summary>
    [HttpGet("grants")]
    public async Task<IActionResult> ListGrants([FromQuery] Guid? tenantId, [FromQuery] int take = 50, CancellationToken ct = default)
    {
        Response.Headers.CacheControl = "no-store";
        Guid? filter = tenantId is null || tenantId == Guid.Empty ? null : tenantId;
        var rows = await grantService.ListGrantsAsync(filter, take, ct);
        return Ok(rows);
    }

    public sealed record StaffCheckinRequest(Guid TenantId, Guid StaffUserId, string CustomerPhone);

    /// <summary>
    /// M3: GET /api/internal/priority/subscriptions/{id}/status — counter poll sau khi tạo link
    /// để biết khách đã thanh toán chưa. Trả status + membership period end khi active.
    /// </summary>
    [HttpGet("subscriptions/{subscriptionId:guid}/status")]
    public async Task<IActionResult> SubscriptionStatus(Guid subscriptionId, CancellationToken ct)
    {
        Response.Headers.CacheControl = "no-store";
        var sub = await db.PrioritySubscriptions.IgnoreQueryFilters()
            .Where(x => x.Id == subscriptionId)
            .Select(x => new { x.Status, x.CurrentPeriodEnd, x.PlanCode })
            .FirstOrDefaultAsync(ct);
        if (sub is null) return NotFound(new { error = "subscription_not_found" });
        return Ok(new
        {
            status = sub.Status.ToString(),
            isPaid = sub.Status is PrioritySubscriptionStatus.Active or PrioritySubscriptionStatus.Grace,
            currentPeriodEnd = sub.CurrentPeriodEnd,
            planCode = sub.PlanCode,
        });
    }

    /// <summary>POST /api/internal/priority/staff-initiated-checkin — CI-D: staff check-in hộ khách.</summary>
    [HttpPost("staff-initiated-checkin")]
    public async Task<IActionResult> StaffInitiatedCheckin([FromBody] StaffCheckinRequest req, CancellationToken ct)
    {
        Response.Headers.CacheControl = "no-store";
        if (req.TenantId == Guid.Empty || req.StaffUserId == Guid.Empty)
            return BadRequest(new { error = "tenant_staff_required" });
        if (string.IsNullOrWhiteSpace(req.CustomerPhone))
            return BadRequest(new { error = "phone_required" });

        var result = await staffCheckins.CheckInAsync(req.TenantId, req.StaffUserId, req.CustomerPhone, ct: ct);
        if (!result.Success)
            return result.Error switch
            {
                "customer_not_found" => NotFound(new { error = result.Error }),
                "rate_limited" => StatusCode(429, new { error = result.Error }),
                "not_vip" or "consent_denied" or "not_opted_in" => StatusCode(403, new { error = result.Error }),
                "mechanism_disabled" or "priority_disabled" or "unavailable" => StatusCode(503, new { error = result.Error }),
                _ => BadRequest(new { error = result.Error })
            };

        // PII: không trả customerId — staff chỉ cần biết thành công + session đang mở.
        return Ok(new { result.SessionId, alreadyCheckedIn = result.AlreadyCheckedIn });
    }

    /// <summary>
    /// Resolve customer theo phone — VN mobile: chuẩn hoá digits, so khớp 9 số cuối
    /// (bất biến giữa format 0xxx / +84xxx / 84xxx). Platform customers sống trên PG.
    /// </summary>
    private async Task<Guid?> ResolveCustomerByPhoneAsync(string? phone, CancellationToken ct)
    {
        // PHONE-HASH: deterministic HMAC tail-9 — thay full-scan decrypt in-memory
        // (equality ciphertext không bao giờ match, latent bug fix 2026-12-23).
        var hash = VanAn.CoreHub.Infrastructure.Security.PhoneHashAccessor.ComputeHash(phone);
        if (hash == null) return null;

        return await db.Customers.IgnoreQueryFilters().AsNoTracking()
            .Where(c => !c.IsDeleted && c.PhoneNumberHash == hash)
            .OrderByDescending(c => c.CreatedAt)
            .Select(c => (Guid?)c.Id)
            .FirstOrDefaultAsync(ct);
    }
}
