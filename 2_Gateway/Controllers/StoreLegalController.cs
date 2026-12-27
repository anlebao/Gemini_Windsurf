using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using VanAn.CoreHub.Services.Compliance;

namespace VanAn.Gateway.Controllers;

/// <summary>
/// Thông tin pháp lý công khai cho storefront KhachLink. Không trả CCCD, số ĐKDN, số tài khoản.
/// </summary>
[ApiController]
[Route("api/tenants/{id:guid}")]
[Authorize] // Mặc định khóa; từng endpoint công khai mở bằng [AllowAnonymous]
public class StoreLegalController(ITenantLegalComplianceService legalService) : ControllerBase
{
    [HttpGet("legal-disclosure")]
    [AllowAnonymous]
    public async Task<ActionResult<LegalDisclosureDto>> GetDisclosure(Guid id, CancellationToken ct)
    {
        LegalDisclosureDto? disclosure = await legalService.GetDisclosureAsync(id, ct);
        return disclosure is null ? NotFound() : Ok(disclosure);
    }

    [HttpGet("legal-pages/{key}")]
    [AllowAnonymous]
    public async Task<IActionResult> GetPage(Guid id, string key, CancellationToken ct)
    {
        string? renderedHtml = await legalService.GetPublishedPageHtmlAsync(id, key, ct);
        return renderedHtml is null ? NotFound() : Ok(new { renderedHtml });
    }
}
