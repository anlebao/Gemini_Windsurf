using System.Text.Json;

namespace VanAn.GuardApp.Services.Offline;

/// <summary>F4: QR payload local — {t, tn, sc} giống format Gateway.</summary>
public static class QrPayloadBuilder
{
    public static string Build(string token, Guid tenantId, string shortCode) =>
        JsonSerializer.Serialize(new { t = token, tn = tenantId, sc = shortCode });

    public static bool TryParse(string payload, out QrPayload parsed)
    {
        parsed = default;
        if (string.IsNullOrWhiteSpace(payload)) return false;

        try
        {
            using var doc = JsonDocument.Parse(payload);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return false;

            if (!root.TryGetProperty("t", out var t) ||
                !root.TryGetProperty("tn", out var tn) ||
                !root.TryGetProperty("sc", out var sc))
                return false;

            if (!Guid.TryParse(tn.GetString(), out var tenantId)) return false;

            parsed = new QrPayload(t.GetString() ?? string.Empty, tenantId, sc.GetString() ?? string.Empty);
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    public sealed record QrPayload(string T, Guid Tn, string Sc);
}
