using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;

namespace VanAn.CoreHub.Services.Providers.Camera.Onvif;

/// <summary>
/// A2: SOAP 1.2 envelope builder + parser cho ONVIF Profile S snapshot flow.
/// Không NuGet mới — chỉ XDocument + SHA1.
/// </summary>
public static class OnvifSoapClient
{
    public static readonly XNamespace Soap = "http://www.w3.org/2003/05/soap-envelope";
    public static readonly XNamespace Tds = "http://www.onvif.org/ver10/device/wsdl";
    public static readonly XNamespace Trt = "http://www.onvif.org/ver10/media/wsdl";
    public static readonly XNamespace Tt = "http://www.onvif.org/ver10/schema";
    public static readonly XNamespace Wsse =
        "http://docs.oasis-open.org/wss/2004/01/oasis-200401-wss-wssecurity-secext-1.0.xsd";
    public static readonly XNamespace Wsu =
        "http://docs.oasis-open.org/wss/2004/01/oasis-200401-wss-wssecurity-utility-1.0.xsd";

    // ── Envelope builders ─────────────────────────────────────

    public static string BuildGetCapabilities(string? wsseSecurity = null) =>
        Envelope(
            new XElement(Tds + "GetCapabilities",
                new XElement(Tds + "Category", "Media")),
            wsseSecurity);

    public static string BuildGetProfiles(string? wsseSecurity = null) =>
        Envelope(new XElement(Trt + "GetProfiles"), wsseSecurity);

    public static string BuildGetSnapshotUri(string profileToken, string? wsseSecurity = null) =>
        Envelope(
            new XElement(Trt + "GetSnapshotUri",
                new XElement(Trt + "ProfileToken", profileToken)),
            wsseSecurity);

    private static string Envelope(XElement body, string? wsseSecurity)
    {
        var envelope = new XElement(Soap + "Envelope",
            new XAttribute(XNamespace.Xmlns + "s", Soap.NamespaceName),
            new XAttribute(XNamespace.Xmlns + "tds", Tds.NamespaceName),
            new XAttribute(XNamespace.Xmlns + "trt", Trt.NamespaceName),
            wsseSecurity is null
                ? null
                : new XElement(Soap + "Header", XElement.Parse(wsseSecurity)),
            new XElement(Soap + "Body", body));

        return envelope.ToString(SaveOptions.DisableFormatting);
    }

    /// <summary>
    /// WS-Security UsernameToken — PasswordDigest =
    /// Base64(SHA1(nonceBytes + createdUtf8 + passwordUtf8)).
    /// </summary>
    public static string BuildWsseSecurity(string username, string password)
    {
        var nonce = RandomNumberGenerator.GetBytes(16);
        var created = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ");
        var digest = Convert.ToBase64String(
            SHA1.HashData(nonce
                .Concat(Encoding.UTF8.GetBytes(created))
                .Concat(Encoding.UTF8.GetBytes(password))
                .ToArray()));

        return new XElement(Wsse + "Security",
            new XAttribute(XNamespace.Xmlns + "wsse", Wsse.NamespaceName),
            new XAttribute(XNamespace.Xmlns + "wsu", Wsu.NamespaceName),
            new XElement(Wsse + "UsernameToken",
                new XElement(Wsse + "Username", username),
                new XElement(Wsse + "Password",
                    new XAttribute("Type",
                        "http://docs.oasis-open.org/wss/2004/01/oasis-200401-wss-username-token-profile-1.0#PasswordDigest"),
                    digest),
                new XElement(Wsse + "Nonce",
                    new XAttribute("EncodingType",
                        "http://docs.oasis-open.org/wss/2004/01/oasis-200401-wss-soap-message-security-1.0#Base64Binary"),
                    Convert.ToBase64String(nonce)),
                new XElement(Wsu + "Created", created)))
            .ToString(SaveOptions.DisableFormatting);
    }

    // ── Parsers ───────────────────────────────────────────────

    /// <summary>Media XAddr từ GetCapabilities response; null nếu không có.</summary>
    public static Uri? ParseMediaXAddr(string responseXml)
    {
        var xaddr = Descendants(responseXml, Tt + "XAddr").FirstOrDefault()?.Value
            ?? Descendants(responseXml, "XAddr").FirstOrDefault()?.Value;
        return Uri.TryCreate(xaddr, UriKind.Absolute, out var uri) ? uri : null;
    }

    /// <summary>Profile token đầu tiên từ GetProfiles response.</summary>
    public static string? ParseFirstProfileToken(string responseXml)
    {
        var profile = Descendants(responseXml, Trt + "Profiles").FirstOrDefault()
            ?? Descendants(responseXml, "Profiles").FirstOrDefault();
        return profile?.Attribute("token")?.Value;
    }

    /// <summary>Snapshot URI từ GetSnapshotUri response.</summary>
    public static Uri? ParseSnapshotUri(string responseXml)
    {
        var uri = Descendants(responseXml, Tt + "Uri").FirstOrDefault()?.Value
            ?? Descendants(responseXml, "Uri").FirstOrDefault()?.Value;
        return Uri.TryCreate(uri, UriKind.Absolute, out var u) ? u : null;
    }

    // ── Fault detection ───────────────────────────────────────

    public static bool IsNotAuthorizedFault(string responseXml)
        => FaultText(responseXml) is { } t
            && t.Contains("NotAuthorized", StringComparison.OrdinalIgnoreCase);

    public static bool IsInvalidArgValFault(string responseXml)
        => FaultText(responseXml) is { } t
            && t.Contains("InvalidArgVal", StringComparison.OrdinalIgnoreCase);

    public static bool IsFault(string responseXml)
        => FaultText(responseXml) is not null;

    private static string? FaultText(string responseXml)
    {
        try
        {
            var doc = XDocument.Parse(responseXml);
            var fault = doc.Descendants()
                .FirstOrDefault(e => e.Name.LocalName is "Fault" or "faultstring" or "Reason");
            return fault?.ToString(SaveOptions.DisableFormatting);
        }
        catch
        {
            return null;
        }
    }

    private static IEnumerable<XElement> Descendants(string xml, XName name)
    {
        XDocument doc;
        try { doc = XDocument.Parse(xml); }
        catch { return Enumerable.Empty<XElement>(); }
        return doc.Descendants(name);
    }

    private static IEnumerable<XElement> Descendants(string xml, string localName)
    {
        XDocument doc;
        try { doc = XDocument.Parse(xml); }
        catch { return Enumerable.Empty<XElement>(); }
        return doc.Descendants().Where(e => e.Name.LocalName == localName);
    }
}
