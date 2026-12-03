using System.Security.Cryptography;
using System.Text;

namespace VanAn.CoreHub.Services.Guard;

/// <summary>
/// F2: crypto helpers cho pairing key / QR token / short code.
/// Server chỉ lưu hash — plaintext trả 1 lần.
/// </summary>
public static class GuardCrypto
{
    /// <summary>Sinh key 256-bit dạng base64url (không padding).</summary>
    public static string NewKey() => Base64Url(RandomNumberGenerator.GetBytes(32));

    /// <summary>SHA256 hex lowercase — dùng cho KeyHash/TokenHash (max 64 chars).</summary>
    public static string Hash(string value) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value))).ToLowerInvariant();

    /// <summary>So sánh constant-time để tránh timing attack.</summary>
    public static bool FixedTimeEquals(string left, string right)
    {
        var a = Encoding.UTF8.GetBytes(left);
        var b = Encoding.UTF8.GetBytes(right);
        return a.Length == b.Length && CryptographicOperations.FixedTimeEquals(a, b);
    }

    private static string Base64Url(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
