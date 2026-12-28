namespace VanAn.KhachLink.Services;

/// <summary>
/// PR-A2 (VIP ops flow): returnUrl sau login — khách quét QR/NFC check-in nhưng chưa login
/// phải quay lại đúng trang đó sau khi xác thực, không bị ném về /profile (gãy flow).
/// Sanitize chống open-redirect: chỉ chấp nhận local path bắt đầu "/" và không "//".
/// </summary>
public static class PostLoginRedirect
{
    /// <summary>Trả về returnUrl hợp lệ, hoặc fallback nếu rỗng/không hợp lệ/external.</summary>
    public static string Sanitize(string? returnUrl, string fallback = "/profile")
    {
        if (string.IsNullOrWhiteSpace(returnUrl)) return fallback;
        var url = returnUrl.Trim();
        // Chỉ local path tuyệt đối; "//" = protocol-relative external → reject.
        if (!url.StartsWith('/') || url.StartsWith("//", StringComparison.Ordinal)) return fallback;
        // Control chars / whitespace bên trong → reject (chống header smuggling qua navigate).
        if (url.Any(char.IsControl)) return fallback;
        return url;
    }
}
