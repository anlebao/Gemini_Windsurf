using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using VanAn.Gateway.Services;

namespace VanAn.Gateway.Controllers;

/// <summary>
/// Interaction Ecosystem I4.5 (2026-11-29) — anonymous cross-tenant search surface.
///
/// GET /api/public/search/offerings?q=&limit= — service/booking catalog search
/// (AppointmentOffering sống ở Gateway PG như FeaturedProducts → cross-tenant query được;
/// product catalog đầy đủ ở ShopERP SQLite không query được từ đây).
///
/// Chỉ trả offering của tenant có BookingTenantConfig.IsEnabled (điều hướng booking được)
/// + tenant public-visible. Read-only, không PII — T-I8.
/// </summary>
[ApiController]
[Route("api/public/search")]
[EnableRateLimiting("realtime-public")]
public class PublicSearchController(ITenantSearchService tenantSearch) : ControllerBase
{
    [HttpGet("offerings")]
    [Microsoft.AspNetCore.Authorization.AllowAnonymous]
    public async Task<IActionResult> SearchOfferings(
        [FromQuery] string? q, [FromQuery] int limit = 10, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(q) || q.Length > 200)
            return BadRequest(new { message = "Từ khoá không hợp lệ." });

        var hits = await tenantSearch.SearchOfferingsAsync(q, Math.Clamp(limit, 1, 20), ct);
        return Ok(new { results = hits, count = hits.Count });
    }
}
