using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using VanAn.ShopERP.Modules.CustomerContext;

namespace VanAn.ShopERP.Controllers;

/// <summary>
/// CC-W2 backfill (2026-12-02): nhập MỘT LẦN lịch sử giữ xe (Gateway PG → ShopERP SQLite).
/// Không phải API thường trực; chỉ Owner/SystemAdmin, tối đa 5000 dòng/lần, idempotent
/// nhờ dedupe 4h của <see cref="IVisitRecorder"/>.
/// </summary>
[ApiController]
[Route("api/customer-context")]
[Authorize(Roles = "Owner,SystemAdmin")]
public class CustomerContextBackfillController(
    IVisitRecorder recorder,
    ILogger<CustomerContextBackfillController> logger) : ControllerBase
{
    public sealed record BackfillVisitDto(
        string? Plate, DateTime IssuedAtUtc, Guid? CustomerId, Guid? VehicleSessionId);

    public sealed record BackfillRequestDto(Guid TenantId, List<BackfillVisitDto> Visits);

    [HttpPost("backfill")]
    public async Task<IActionResult> Backfill([FromBody] BackfillRequestDto request, CancellationToken ct)
    {
        var tenantId = request.TenantId;
        if (tenantId == Guid.Empty && Guid.TryParse(User.FindFirst("tenant_id")?.Value, out var claimTenant))
            tenantId = claimTenant;

        if (tenantId == Guid.Empty)
            return BadRequest(new { error = "tenantId is required" });
        if (request.Visits is null || request.Visits.Count == 0)
            return BadRequest(new { error = "visits is required" });
        if (request.Visits.Count > 5000)
            return BadRequest(new { error = "max 5000 visits per batch" });

        var seeds = request.Visits.Select(v => new VehicleVisitSeed(
            v.Plate, v.IssuedAtUtc.ToUniversalTime(), v.CustomerId, v.VehicleSessionId));

        var created = await recorder.BackfillAsync(tenantId, seeds, ct);

        logger.LogInformation(
            "CC-W2 backfill tenant={TenantId} received={Received} created={Created}",
            tenantId, request.Visits.Count, created);

        return Ok(new { received = request.Visits.Count, created });
    }
}
