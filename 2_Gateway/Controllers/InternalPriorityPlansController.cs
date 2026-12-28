using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using VanAn.CoreHub.Infrastructure;
using VanAn.Gateway.Filters;
using VanAn.Shared.Domain;
using VanAn.Shared.Services;

namespace VanAn.Gateway.Controllers;

/// <summary>
/// PR7B (SRS v2.3 §6): tenant silo plan CRUD — internal service-to-service only.
/// ShopERP (staff session authority) validate owner role trước rồi forward qua đây
/// kèm InternalApiKey — cùng pattern InternalPriorityOnboardingController (PR6D).
///
/// Plans ghi PG trực tiếp (KHÔNG SQLite→sync): catalog là buy-path entity — gateway cần
/// authoritative row ngay lúc customer bấm mua; replication lag vào money path không
/// chấp nhận được (F20 lesson).
/// Gate: tenant phải VipSiloEnabled (PrioritySalesModeResolver → Silo) mới tạo được plan.
/// </summary>
[ApiController]
[Route("api/internal/priority/tenants/{tenantId:guid}/plans")]
[AllowAnonymous]
[InternalApiKey]
public class InternalPriorityPlansController(
    IVanAnDbContext db,
    IPrioritySalesModeResolver salesModeResolver,
    ILogger<InternalPriorityPlansController> logger) : ControllerBase
{
    /// <summary>List silo plans của tenant (kể cả inactive — owner xem tất).</summary>
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<SiloPlanDto>>> GetPlans(Guid tenantId, CancellationToken ct)
    {
        if (tenantId == Guid.Empty) return BadRequest(new { error = "tenantId required" });
        var tid = new TenantId(tenantId);
        var plans = await db.PriorityPlanCatalogs
            .AsNoTracking()
            .IgnoreQueryFilters()
            .Where(p => p.TenantId == tid)
            .OrderBy(p => p.SortOrder).ThenBy(p => p.DurationDays)
            .ToListAsync(ct);
        return Ok(plans.Select(SiloPlanDto.FromEntity).ToList());
    }

    /// <summary>Tạo silo plan — gate silo mode + caps qua domain factory.</summary>
    [HttpPost]
    public async Task<IActionResult> CreatePlan(
        Guid tenantId, [FromBody] UpsertSiloPlanRequest request, CancellationToken ct)
    {
        if (tenantId == Guid.Empty) return BadRequest(new { error = "tenantId required" });
        if (request is null || string.IsNullOrWhiteSpace(request.Code))
            return BadRequest(new { error = "code is required." });

        var mode = await salesModeResolver.GetEffectiveModeAsync(tenantId, ct);
        if (mode != PrioritySalesMode.Silo)
            return StatusCode(StatusCodes.Status403Forbidden, new { error = "silo_not_enabled" });

        var code = request.Code.Trim().ToLowerInvariant();
        bool exists = await db.PriorityPlanCatalogs.IgnoreQueryFilters().AnyAsync(p => p.Code == code, ct);
        if (exists)
            return Conflict(new { error = $"Plan code '{code}' đã tồn tại." });

        PriorityPlanCatalog plan;
        try
        {
            plan = PriorityPlanCatalog.CreateSiloPlan(new TenantId(tenantId), code,
                request.NameVi ?? string.Empty, request.DurationDays, request.PriceVnd,
                autoRenew: request.AutoRenew,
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
        logger.LogInformation("Silo plan {Code} created for tenant {TenantId}", code, tenantId);
        return Ok(SiloPlanDto.FromEntity(plan));
    }

    /// <summary>Chỉnh giá/tên/duration silo plan — KHÔNG đổi Code, KHÔNG vượt cap.</summary>
    [HttpPut("{code}")]
    public async Task<IActionResult> UpdatePlan(
        Guid tenantId, string code, [FromBody] UpsertSiloPlanRequest request, CancellationToken ct)
    {
        if (tenantId == Guid.Empty) return BadRequest(new { error = "tenantId required" });
        var tid = new TenantId(tenantId);
        var plan = await db.PriorityPlanCatalogs.IgnoreQueryFilters()
            .FirstOrDefaultAsync(p => p.TenantId == tid && p.Code == code.Trim().ToLowerInvariant(), ct);
        if (plan is null)
            return NotFound(new { error = $"Silo plan '{code}' không tồn tại cho tenant này." });

        if (request.PriceVnd > PriorityPlanCatalog.SiloMaxPriceVnd)
            return BadRequest(new { error = $"Silo plan price ≤ {PriorityPlanCatalog.SiloMaxPriceVnd:N0}đ." });
        if (request.DurationDays > PriorityPlanCatalog.SiloMaxDurationDays)
            return BadRequest(new { error = $"Silo plan duration ≤ {PriorityPlanCatalog.SiloMaxDurationDays} days." });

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

        await db.SaveChangesAsync(ct);
        logger.LogInformation("Silo plan {Code} updated for tenant {TenantId} (price={Price})",
            code, tenantId, plan.PriceVnd);
        return Ok(SiloPlanDto.FromEntity(plan));
    }

    /// <summary>Deactivate — không xóa (precedent SRS v2.1: giữ row cho audit/sub đã bán).</summary>
    [HttpPost("{code}/deactivate")]
    public async Task<IActionResult> DeactivatePlan(Guid tenantId, string code, CancellationToken ct)
    {
        if (tenantId == Guid.Empty) return BadRequest(new { error = "tenantId required" });
        var tid = new TenantId(tenantId);
        var plan = await db.PriorityPlanCatalogs.IgnoreQueryFilters()
            .FirstOrDefaultAsync(p => p.TenantId == tid && p.Code == code.Trim().ToLowerInvariant(), ct);
        if (plan is null)
            return NotFound(new { error = $"Silo plan '{code}' không tồn tại cho tenant này." });

        plan.SetActive(false);
        await db.SaveChangesAsync(ct);
        logger.LogInformation("Silo plan {Code} deactivated for tenant {TenantId}", code, tenantId);
        return Ok(SiloPlanDto.FromEntity(plan));
    }

    /// <summary>PR7F (task card §1.3): aggregate report cho owner page — credit đã bán
    /// (lots AttributedTenantId=tenant) + đã burn tại quán (ledger Kind=Burn).</summary>
    [HttpGet("report")]
    public async Task<ActionResult<SiloReportDto>> GetReport(Guid tenantId, CancellationToken ct)
    {
        if (tenantId == Guid.Empty) return BadRequest(new { error = "tenantId required" });
        var tid = new TenantId(tenantId);

        var soldVnd = await db.PriorityCreditLots.IgnoreQueryFilters()
            .Where(l => l.AttributedTenantId == tenantId)
            .SumAsync(l => (decimal?)l.GrantedVnd, ct) ?? 0m;
        var burnedVnd = -(await db.PriorityCreditLedgerEntries.IgnoreQueryFilters()
            .Where(e => e.AttributedTenantId == tenantId && e.Kind == CreditLedgerKind.Burn)
            .SumAsync(e => (decimal?)e.AmountVnd, ct) ?? 0m);
        var activePlans = await db.PriorityPlanCatalogs.IgnoreQueryFilters()
            .CountAsync(p => p.TenantId == tid && p.IsActive, ct);

        return Ok(new SiloReportDto(soldVnd, burnedVnd, activePlans));
    }

    public sealed record SiloReportDto(decimal SoldVnd, decimal BurnedVnd, int ActivePlans);

    public sealed record UpsertSiloPlanRequest(
        string? Code,
        string? NameVi,
        int DurationDays,
        decimal PriceVnd,
        bool AutoRenew = false,
        CreditExpiryPolicy? ExpiryPolicy = null,
        bool? GrantsAnnualDiscount = null,
        int? SortOrder = null,
        PriorityMechanism? Mechanism = null);

    public sealed record SiloPlanDto(
        Guid Id, string Code, string NameVi, int DurationDays, decimal PriceVnd,
        bool AutoRenew, bool IsActive, CreditExpiryPolicy ExpiryPolicy,
        bool GrantsAnnualDiscount, int SortOrder, PriorityMechanism? Mechanism, Guid TenantId)
    {
        public static SiloPlanDto FromEntity(PriorityPlanCatalog p) =>
            new(p.Id, p.Code, p.NameVi, p.DurationDays, p.PriceVnd, p.AutoRenew, p.IsActive,
                p.ExpiryPolicy, p.GrantsAnnualDiscount, p.SortOrder, p.Mechanism, p.TenantId.Value);
    }
}
