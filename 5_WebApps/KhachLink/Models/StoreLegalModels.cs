namespace VanAn.KhachLink.Models;

/// <summary>
/// Bộ 12 trang chính sách canonical — khớp TenantLegalPage.AllowedKeys (Domain) và
/// tools/bct/generate-pages.mjs. Nguồn nhãn + thứ tự duy nhất cho footer và tiêu đề trang.
/// </summary>
public static class LegalPageCatalog
{
    public static readonly IReadOnlyList<(string Key, string Label)> Pages =
    [
        ("privacy", "Chính sách bảo mật"),
        ("complaint", "Giải quyết khiếu nại"),
        ("price", "Chính sách giá"),
        ("payment", "Chính sách thanh toán"),
        ("conditions", "Điều kiện hạn chế cung cấp"),
        ("delivery", "Chính sách giao hàng"),
        ("returnService", "Đổi trả & hoàn tiền"),
        ("warranty", "Chính sách bảo hành"),
        ("support", "Hỗ trợ khách hàng"),
        ("terms", "Điều khoản sử dụng"),
        ("rights", "Quyền & nghĩa vụ các bên"),
        ("about", "Giới thiệu")
    ];

    public static string LabelFor(string? key) =>
        Pages.FirstOrDefault(p => string.Equals(p.Key, key?.Trim(), StringComparison.OrdinalIgnoreCase)).Label
        ?? "Thông tin pháp lý";
}

/// <summary>
/// Public legal disclosure payload from Gateway GET /api/tenants/{id}/legal-disclosure.
/// MoitPublicUrl and MoitBadgeHtml are populated only when DossierStatus == Confirmed.
/// PageKeys = các trang chính sách đã published (footer chỉ link tới trang tồn tại).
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
    public IReadOnlyList<string>? PageKeys { get; set; }
}

/// <summary>
/// Public legal page HTML response from Gateway GET /api/tenants/{id}/legal-pages/{key}.
/// </summary>
public sealed class StoreLegalPageResponse
{
    public string? RenderedHtml { get; set; }
}
