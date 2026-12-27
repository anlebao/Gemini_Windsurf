namespace VanAn.KhachLink.Models;

/// <summary>
/// Public legal disclosure payload from Gateway GET /api/tenants/{id}/legal-disclosure.
/// MoitPublicUrl and MoitBadgeHtml are populated only when DossierStatus == Confirmed.
/// </summary>
public sealed class StoreLegalDisclosureDto
{
    public string LegalName { get; set; } = string.Empty;
    public string SellerType { get; set; } = string.Empty;
    public string RepresentativeName { get; set; } = string.Empty;
    public string? RepresentativeTitle { get; set; }
    public string? TaxCode { get; set; }
    public string? Address { get; set; }
    public string? ContactPhone { get; set; }
    public string? ContactEmail { get; set; }
    public string? WorkingHours { get; set; }
    public string LaunchDate { get; set; } = string.Empty;
    public string? MoitPublicUrl { get; set; }
    public string? MoitBadgeHtml { get; set; }
}

/// <summary>
/// Public legal page HTML response from Gateway GET /api/tenants/{id}/legal-pages/{key}.
/// </summary>
public sealed class StoreLegalPageResponse
{
    public string? RenderedHtml { get; set; }
}
