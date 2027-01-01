using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using VanAn.Gateway.Filters;
using VanAn.Gateway.Services.Priority;
using VanAn.Shared.Domain.Aggregates.PriorityConsentAggregate;

namespace VanAn.Gateway.Controllers;

/// <summary>
/// PR1B (card §5.1): internal enforcement surface — cross-tenant shared customer profile
/// for future PR2B Staff Inbox. NOT public: [InternalApiKey] (X-Internal-Api-Key) only;
/// KhachLink browsers must never call this. Deny responses are generic (404 not_shared)
/// so callers cannot oracle customer existence or consent state.
/// Personal data → every response carries Cache-Control: no-store.
/// </summary>
[ApiController]
[Route("api/internal/priority")]
[AllowAnonymous]
[InternalApiKey]
public class PrioritySharedProfileController(
    IPriorityConsentEnforcementService enforcementService,
    ILogger<PrioritySharedProfileController> logger) : ControllerBase
{
    /// <summary>
    /// GET /api/internal/priority/shared-profile
    /// ?customerId={guid}&amp;accessorTenantId={guid}&amp;categories=BasicProfile,ContactInfo&amp;visitHistoryPurpose=Presence
    /// [&amp;actorUserId={guid}] — PV1: internal staff/owner id for the access-audit row (display only).
    /// </summary>
    [HttpGet("shared-profile")]
    public async Task<IActionResult> GetSharedProfile(
        [FromQuery] Guid? customerId,
        [FromQuery] Guid? accessorTenantId,
        [FromQuery] string[]? categories,
        [FromQuery] string? visitHistoryPurpose,
        [FromQuery] Guid? actorUserId,
        CancellationToken ct)
    {
        Response.Headers.CacheControl = "no-store";

        if (!customerId.HasValue || customerId.Value == Guid.Empty)
            return BadRequest(new { error = "customerId is required." });
        if (!accessorTenantId.HasValue || accessorTenantId.Value == Guid.Empty)
            return BadRequest(new { error = "accessorTenantId is required." });

        if (!TryParseCategories(categories, out var parsedCategories, out var categoryError))
            return BadRequest(new { error = categoryError });

        ConsentPurposeKind? vhp = null;
        if (parsedCategories.Contains(SharingDataCategory.VisitHistory))
        {
            // Explicit caller purpose — no implicit default (card §3.2/§5.1).
            if (string.IsNullOrWhiteSpace(visitHistoryPurpose)
                || !Enum.TryParse<ConsentPurposeKind>(visitHistoryPurpose, ignoreCase: true, out var parsed)
                || parsed is not (ConsentPurposeKind.Presence or ConsentPurposeKind.ProfileSharing))
            {
                return BadRequest(new { error = "visitHistoryPurpose is required when categories include VisitHistory and must be Presence or ProfileSharing." });
            }
            vhp = parsed;
        }

        try
        {
            var result = await enforcementService.BuildSharedProfileAsync(
                customerId.Value, accessorTenantId.Value, parsedCategories, vhp, ct, actorUserId);

            return result.Status switch
            {
                SharedProfileStatus.Unavailable
                    => StatusCode(StatusCodes.Status503ServiceUnavailable, new { error = "consent_check_unavailable" }),
                SharedProfileStatus.Shared
                    => Ok(result.Profile),
                _ => NotFound(new { error = "not_shared" })
            };
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { error = ex.Message });
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Fail-closed boundary: a leak here would be a security defect — never surface details.
            logger.LogError(ex, "Priority shared-profile failed: customer={CustomerId} accessor={AccessorTenantId}", customerId, accessorTenantId);
            return StatusCode(StatusCodes.Status503ServiceUnavailable, new { error = "consent_check_unavailable" });
        }
    }

    /// <summary>Accepts repeated ?categories=A&amp;categories=B and/or comma-separated values.</summary>
    private static bool TryParseCategories(string[]? raw, out IReadOnlyCollection<SharingDataCategory> categories, out string? error)
    {
        categories = Array.Empty<SharingDataCategory>();
        error = null;

        if (raw is null || raw.Length == 0 || raw.All(string.IsNullOrWhiteSpace))
        {
            categories = new[] { SharingDataCategory.BasicProfile }; // card §5.1 default
            return true;
        }

        var parsed = new List<SharingDataCategory>();
        foreach (var token in raw.SelectMany(r => (r ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)))
        {
            if (!Enum.TryParse<SharingDataCategory>(token, ignoreCase: true, out var category)
                || !Enum.IsDefined(category))
            {
                error = $"Invalid or unknown category: {token}.";
                return false;
            }
            parsed.Add(category);
        }

        if (parsed.Count == 0)
        {
            error = "categories must contain at least one valid value.";
            return false;
        }

        categories = parsed;
        return true;
    }
}
