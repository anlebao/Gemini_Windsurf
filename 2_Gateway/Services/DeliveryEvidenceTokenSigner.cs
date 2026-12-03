using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace VanAn.Gateway.Services;

/// <summary>Payload QR evidence token (D1-D5): orderId + evidenceId + expiry (unix).</summary>
public sealed record DeliveryEvidenceTokenPayload(Guid OrderId, Guid EvidenceId, long Exp);

/// <summary>
/// D1-D5: QR evidence token — HMAC-SHA256 ngắn hạn, không cần entity.
/// Wire format: base64url(json payload).base64url(hmac). Revoke = đổi secret
/// (Delivery:EvidenceTokenSecret, fallback Jwt:Secret).
/// </summary>
public static class DeliveryEvidenceTokenSigner
{
    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web);

    public static string CreateToken(
        Guid orderId, Guid evidenceId, string secret, int ttlMinutes = 15, DateTime? nowUtc = null)
    {
        var now = new DateTimeOffset(nowUtc ?? DateTime.UtcNow).ToUnixTimeSeconds();
        var payload = new { o = orderId, e = evidenceId, exp = now + ttlMinutes * 60L };
        var ctx = Base64UrlEncode(JsonSerializer.SerializeToUtf8Bytes(payload, JsonOpts));
        return $"{ctx}.{Base64UrlEncode(HmacSha256(secret, ctx))}";
    }

    /// <summary>Validate chữ ký + expiry → payload; sai/hết hạn → null.</summary>
    public static DeliveryEvidenceTokenPayload? Validate(
        string token, string secret, DateTime? nowUtc = null)
    {
        if (string.IsNullOrEmpty(token) || string.IsNullOrEmpty(secret)) return null;
        var dot = token.IndexOf('.', StringComparison.Ordinal);
        if (dot <= 0 || dot == token.Length - 1) return null;

        var ctx = token[..dot];
        var sig = token[(dot + 1)..];
        var expected = Base64UrlEncode(HmacSha256(secret, ctx));
        if (!CryptographicOperations.FixedTimeEquals(
                Encoding.ASCII.GetBytes(sig), Encoding.ASCII.GetBytes(expected)))
            return null;

        try
        {
            var doc = JsonDocument.Parse(Base64UrlDecode(ctx));
            var root = doc.RootElement;
            var payload = new DeliveryEvidenceTokenPayload(
                root.GetProperty("o").GetGuid(),
                root.GetProperty("e").GetGuid(),
                root.GetProperty("exp").GetInt64());

            var now = new DateTimeOffset(nowUtc ?? DateTime.UtcNow).ToUnixTimeSeconds();
            return payload.Exp >= now ? payload : null;
        }
        catch (Exception ex) when (ex is JsonException or FormatException or KeyNotFoundException or InvalidOperationException)
        {
            return null;
        }
    }

    private static byte[] HmacSha256(string secret, string ctx)
    {
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(secret));
        return hmac.ComputeHash(Encoding.ASCII.GetBytes(ctx));
    }

    private static string Base64UrlEncode(byte[] bytes)
        => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static byte[] Base64UrlDecode(string s)
        => Convert.FromBase64String(s.Replace('-', '+').Replace('_', '/')
            + new string('=', (4 - s.Length % 4) % 4));
}
