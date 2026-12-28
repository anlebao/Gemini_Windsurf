using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using VanAn.CoreHub.Infrastructure;
using VanAn.CoreHub.Services.Priority;
using VanAn.Shared.Domain;

namespace VanAn.Gateway.Controllers;

/// <summary>
/// PR6A (SRS v2.1 §6.1): SystemAdmin surface cho priority mechanism toggles (global)
/// + PriorityPlanCatalog CRUD.
/// GET /api/admin/priority/mechanisms           — global state 7 mechanisms (+audit metadata)
/// PUT /api/admin/priority/mechanisms/{mechanism} — { isEnabled } global toggle, kill-switch toàn platform
/// GET /api/admin/priority/plans                — catalog (kể cả inactive — admin xem tất)
/// POST /api/admin/priority/plans               — tạo plan mới
/// PUT /api/admin/priority/plans/{code}         — chỉnh giá/tên/duration/autoRenew/active
/// </summary>
[ApiController]
[Route("api/admin/priority")]
[Authorize(Policy = "SystemAdmin", AuthenticationSchemes = JwtBearerDefaults.AuthenticationScheme)]
public class PriorityMechanismsAdminController(
    IPriorityMechanismGate gate,
    IVanAnDbContext db,
    ILogger<PriorityMechanismsAdminController> logger) : ControllerBase
{
    // ── mechanisms ───────────────────────────────────────────────────

    [HttpGet("mechanisms")]
    public async Task<ActionResult<IReadOnlyList<PriorityMechanismStateDto>>> GetMechanisms(CancellationToken ct)
    {
        var states = await gate.GetStatesAsync(tenantId: null, ct);
        return Ok(states);
    }

    [HttpPut("mechanisms/{mechanism}")]
    public async Task<IActionResult> SetGlobal(
        PriorityMechanism mechanism,
        [FromBody] SetMechanismRequest request,
        CancellationToken ct)
    {
        var userId = GetUserId();
        if (userId is null) return Unauthorized();

        await gate.SetGlobalAsync(mechanism, request.IsEnabled, userId.Value, ct);
        logger.LogInformation("Priority mechanism {Mechanism} global set to {Enabled} by {UserId}",
            mechanism, request.IsEnabled, userId);
        return NoContent();
    }

    // ── plan catalog ─────────────────────────────────────────────────

    [HttpGet("plans")]
    public async Task<ActionResult<IReadOnlyList<PriorityPlanDto>>> GetPlans(CancellationToken ct)
    {
        // platform-global query — catalog không tenant-scoped (just-in-code: KHÔNG IMustHaveTenant)
        var plans = await db.PriorityPlanCatalogs
            .AsNoTracking()
            .OrderBy(p => p.DurationDays)
            .ToListAsync(ct);

        // PR7F: resolve tên tenant cho silo plans — SystemAdmin oversight cột "Tenant".
        var siloTenantIds = plans.Where(p => p.TenantId != TenantId.Empty).Select(p => p.TenantId).ToList();
        var tenantNames = siloTenantIds.Count > 0
            ? await db.Tenants.AsNoTracking()
                .Where(t => siloTenantIds.Contains(t.Id))
                .ToDictionaryAsync(t => t.Id, t => t.Name, ct)
            : new Dictionary<TenantId, string>();

        return Ok(plans.Select(p => PriorityPlanDto.FromEntity(p,
            p.TenantId == TenantId.Empty ? null : tenantNames.GetValueOrDefault(p.TenantId))).ToList());
    }

    [HttpPost("plans")]
    public async Task<ActionResult<PriorityPlanDto>> CreatePlan(
        [FromBody] UpsertPlanRequest request, CancellationToken ct)
    {
        var userId = GetUserId();
        if (userId is null) return Unauthorized();

        if (string.IsNullOrWhiteSpace(request.Code))
            return BadRequest(new { error = "code is required." });

        string code = request.Code.Trim().ToLowerInvariant();
        // platform-global query (xem note GetPlans)
        bool exists = await db.PriorityPlanCatalogs.AnyAsync(p => p.Code == code, ct);
        if (exists)
            return Conflict(new { error = $"Plan code '{code}' đã tồn tại." });

        PriorityPlanCatalog plan;
        try
        {
            plan = new PriorityPlanCatalog(code, request.NameVi ?? string.Empty,
                request.DurationDays, request.PriceVnd, request.AutoRenew, userId,
                expiryPolicy: request.ExpiryPolicy ?? CreditExpiryPolicy.ExpiresWithDuration,
                grantsAnnualDiscount: request.GrantsAnnualDiscount ?? false,
                sortOrder: request.SortOrder ?? 0,
                mechanism: request.Mechanism);
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { error = ex.Message });
        }

        db.PriorityPlanCatalogs.Add(plan);
        await db.SaveChangesAsync(ct);
        logger.LogInformation("Priority plan {Code} created by {UserId}", code, userId);
        return Ok(PriorityPlanDto.FromEntity(plan));
    }

    [HttpPut("plans/{code}")]
    public async Task<ActionResult<PriorityPlanDto>> UpdatePlan(
        string code, [FromBody] UpsertPlanRequest request, CancellationToken ct)
    {
        var userId = GetUserId();
        if (userId is null) return Unauthorized();

        // platform-global query (xem note GetPlans)
        var plan = await db.PriorityPlanCatalogs
            .FirstOrDefaultAsync(p => p.Code == code.Trim().ToLowerInvariant(), ct);
        if (plan is null)
            return NotFound(new { error = $"Plan '{code}' không tồn tại." });

        try
        {
            plan.Update(request.NameVi ?? plan.NameVi, request.DurationDays, request.PriceVnd, request.AutoRenew,
                expiryPolicy: request.ExpiryPolicy, grantsAnnualDiscount: request.GrantsAnnualDiscount,
                sortOrder: request.SortOrder, mechanism: request.Mechanism);
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { error = ex.Message });
        }
        if (request.IsActive.HasValue)
            plan.SetActive(request.IsActive.Value);

        await db.SaveChangesAsync(ct);
        logger.LogInformation("Priority plan {Code} updated by {UserId} (active={Active}, price={Price})",
            code, userId, plan.IsActive, plan.PriceVnd);
        return Ok(PriorityPlanDto.FromEntity(plan));
    }

    // ── helpers ──────────────────────────────────────────────────────

    private Guid? GetUserId()
    {
        var claim = User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)
                    ?? User.FindFirst("sub");
        return claim is not null && Guid.TryParse(claim.Value, out var id) ? id : null;
    }

    public sealed record SetMechanismRequest(bool IsEnabled);

    public sealed record UpsertPlanRequest(
        string? Code,
        string? NameVi,
        int DurationDays,
        decimal PriceVnd,
        bool AutoRenew,
        bool? IsActive = null,
        CreditExpiryPolicy? ExpiryPolicy = null,
        bool? GrantsAnnualDiscount = null,
        int? SortOrder = null,
        PriorityMechanism? Mechanism = null);

    public sealed record PriorityPlanDto(
        Guid Id, string Code, string NameVi, int DurationDays, decimal PriceVnd,
        bool AutoRenew, bool IsActive, CreditExpiryPolicy ExpiryPolicy,
        bool GrantsAnnualDiscount, int SortOrder, PriorityMechanism? Mechanism,
        Guid? TenantId = null, string? TenantName = null)
    {
        public static PriorityPlanDto FromEntity(PriorityPlanCatalog p, string? tenantName = null) =>
            new(p.Id, p.Code, p.NameVi, p.DurationDays, p.PriceVnd, p.AutoRenew, p.IsActive,
                p.ExpiryPolicy, p.GrantsAnnualDiscount, p.SortOrder, p.Mechanism,
                p.TenantId == VanAn.Shared.Domain.TenantId.Empty ? null : p.TenantId.Value, tenantName);
    }
}
