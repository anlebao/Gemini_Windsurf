using VanAn.Shared.Domain.Aggregates.KhachLinkAggregate;

namespace VanAn.KhachLink.Services;

/// <summary>
/// PR2C §4.3: vanity routing — CHỈ root "/" của instance profile=Priority redirect
/// sang /priority. Deep links (/cart, /scan, /store/...) KHÔNG redirect — vanity chỉ
/// đổi landing, không phá user intent (T32).
/// </summary>
public static class VanityRouteHelper
{
    /// <summary>relative = ToBaseRelativePath (không leading '/'; query kèm theo).</summary>
    public static bool ShouldRedirectToHub(KhachLinkProfile? profile, string? relative)
    {
        if (profile != KhachLinkProfile.Priority)
            return false;
        var rel = (relative ?? string.Empty).TrimStart('/');
        // "" (root), "/" literal (caller truyền path) hoặc "?query" (root + params).
        return rel.Length == 0 || rel.StartsWith('?');
    }
}
