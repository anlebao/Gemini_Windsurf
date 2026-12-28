using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using VanAn.Shared.Domain;
using VanAn.ShopERP.Services.Priority;

namespace VanAn.ShopERP.Controllers;

/// <summary>
/// PR7B (SRS v2.3 §6): owner API quản lý silo plans — gói VIP riêng của quán.
/// Plans sống trên PG (gateway authoritative — buy path); controller này validate
/// owner session rồi forward qua InternalApiKey boundary (precedent PriorityOnboardingController).
/// </summary>
[ApiController]
[Route("api/priority/plans")]
[Authorize(Roles = "Owner")]
public class PriorityPlansController(IPriorityPlansGatewayClient gateway) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List(CancellationToken ct)
    {
        var tenantId = GetTenantId();
        if (tenantId is null) return BadRequest(new { error = "tenant_context_required" });
        return Ok(await gateway.ListPlansAsync(tenantId.Value, ct));
    }

    [HttpPost]
    public async Task<IActionResult> Create([FromBody] SiloPlanUpsert req, CancellationToken ct)
    {
        var tenantId = GetTenantId();
        if (tenantId is null) return BadRequest(new { error = "tenant_context_required" });
        if (req is null || string.IsNullOrWhiteSpace(req.Code) || string.IsNullOrWhiteSpace(req.NameVi))
            return BadRequest(new { error = "code + nameVi required" });

        var result = await gateway.CreatePlanAsync(tenantId.Value, req, ct);
        return MapResult(result);
    }

    [HttpPut("{code}")]
    public async Task<IActionResult> Update(string code, [FromBody] SiloPlanUpsert req, CancellationToken ct)
    {
        var tenantId = GetTenantId();
        if (tenantId is null) return BadRequest(new { error = "tenant_context_required" });

        var result = await gateway.UpdatePlanAsync(tenantId.Value, code, req, ct);
        return MapResult(result);
    }

    [HttpPost("{code}/deactivate")]
    public async Task<IActionResult> Deactivate(string code, CancellationToken ct)
    {
        var tenantId = GetTenantId();
        if (tenantId is null) return BadRequest(new { error = "tenant_context_required" });

        var result = await gateway.DeactivatePlanAsync(tenantId.Value, code, ct);
        return MapResult(result);
    }

    private IActionResult MapResult(SiloPlanResult result) => result switch
    {
        { Success: true } => Ok(result.Plan),
        { Error: "silo_not_enabled" } => StatusCode(StatusCodes.Status403Forbidden, new { error = result.Error }),
        { Error: "unavailable" } => StatusCode(StatusCodes.Status503ServiceUnavailable, new { error = result.Error }),
        { Error: not null } e when e.Error!.StartsWith("http_404") => NotFound(new { error = result.Error }),
        _ => BadRequest(new { error = result.Error })
    };

    private Guid? GetTenantId()
    {
        var raw = User.FindFirst("TenantId")?.Value;
        return Guid.TryParse(raw, out var id) ? id : null;
    }
}
