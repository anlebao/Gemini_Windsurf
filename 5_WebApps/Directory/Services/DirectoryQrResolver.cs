using System.Text.RegularExpressions;

namespace VanAn.Directory.Services;

/// <summary>
/// DIR-QR (task_dir_qr_scan.md §3.3): classify decoded QR text → điều hướng.
/// Pure C# — test được, không phụ thuộc JS.
/// URL hệ VanAn → mở tab mới; URL ngoài → ExternalUrl (UI confirm); text thường → SearchText.
/// Scheme không http/https → Invalid (chống window.open("javascript:...")).
/// </summary>
public sealed class DirectoryQrResolver
{
    private static readonly string[] VanAnHosts = { "timlathay.com", "khachvip.online" };
    private static readonly Regex RelPath = new(@"^/[a-zA-Z0-9\-_./?=&%#+]*$", RegexOptions.Compiled);

    private readonly string _defaultDomain;
    private readonly List<string> _extraHosts;

    /// <param name="defaultDomain">KhachLink:DefaultDomain — host cho relative path.</param>
    /// <param name="extraHosts">QrScan:ExtraHosts — tenant custom domains coi như internal.</param>
    public DirectoryQrResolver(string defaultDomain, IEnumerable<string>? extraHosts = null)
    {
        _defaultDomain = defaultDomain;
        _extraHosts = extraHosts?.Select(h => h.Trim().ToLowerInvariant()).Where(h => h.Length > 0).ToList()
                      ?? new List<string>();
    }

    public QrScanResult Resolve(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return new QrScanResult(QrTargetKind.Invalid, null, null);

        var text = raw.Trim();

        // Relative path "/store/x" → ghép default domain.
        // Check TRƯỚC Uri.TryCreate: trên Linux "/x" parse thành file:///x (absolute)
        // → scheme "file" → Invalid. Windows trả false nên bug chỉ lộ trên CI Linux.
        if (text.StartsWith('/') && RelPath.IsMatch(text))
        {
            var path = text.Split('?', '#')[0];
            var url = $"https://{_defaultDomain}{text}";
            return new QrScanResult(ClassifyPath(path), url, null);
        }

        // Absolute URI
        if (Uri.TryCreate(text, UriKind.Absolute, out var uri))
        {
            if (uri.Scheme is not ("http" or "https"))
                return new QrScanResult(QrTargetKind.Invalid, null, null);

            return IsVanAnHost(uri.Host)
                ? new QrScanResult(ClassifyPath(uri.AbsolutePath), text, null)
                : new QrScanResult(QrTargetKind.ExternalUrl, text, null);
        }

        // Text thường → keyword search
        return new QrScanResult(QrTargetKind.SearchText, null, text);
    }

    private bool IsVanAnHost(string host)
    {
        host = host.ToLowerInvariant();
        return VanAnHosts.Concat(_extraHosts)
            .Any(d => host == d || host.EndsWith("." + d, StringComparison.Ordinal));
    }

    private static QrTargetKind ClassifyPath(string path)
    {
        var p = path.ToLowerInvariant();
        if (p.StartsWith("/store/", StringComparison.Ordinal)) return QrTargetKind.Store;
        if (p.StartsWith("/combo-buy/", StringComparison.Ordinal)) return QrTargetKind.ComboBuy;
        if (p.StartsWith("/combo/", StringComparison.Ordinal)) return QrTargetKind.Combo;
        if (p.StartsWith("/a/", StringComparison.Ordinal)) return QrTargetKind.Assistant;
        if (p.StartsWith("/order-tracking/", StringComparison.Ordinal)) return QrTargetKind.OrderTracking;
        if (p.StartsWith("/membership/", StringComparison.Ordinal)) return QrTargetKind.Membership;
        return QrTargetKind.VanAnOther; // domain VanAn + path lạ — vẫn mở (internal)
    }
}

public enum QrTargetKind
{
    Invalid = 0,
    Store = 1,
    ComboBuy = 2,
    Combo = 3,
    Assistant = 4,
    OrderTracking = 5,
    Membership = 6,
    VanAnOther = 7,
    ExternalUrl = 8,
    SearchText = 9,
}

public sealed record QrScanResult(QrTargetKind Kind, string? Url, string? Keyword);
