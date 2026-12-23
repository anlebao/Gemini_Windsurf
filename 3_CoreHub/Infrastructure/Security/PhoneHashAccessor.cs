using System.Security.Cryptography;
using System.Text;

namespace VanAn.CoreHub.Infrastructure.Security
{
    /// <summary>
    /// PHONE-HASH (2026-12-23): deterministic HMAC-SHA256 cho phone lookup.
    /// PhoneNumber encrypted at-rest bằng random-IV DataProtection — ciphertext khác nhau
    /// mỗi lần encrypt nên equality query SQL không bao giờ match (verified empirically).
    /// Hash này là lookup key deterministic trên canonical tail-9 digits (VN mobile
    /// subscriber number — bất biến giữa các format 0xxx/84xxx/+84xxx).
    ///
    /// Static accessor theo pattern DataProtectionProviderAccessor vì EF configuration +
    /// SaveChanges hook không nhận DI được trong mọi host (test factory instantiate trực tiếp).
    /// Production hosts PHẢI gọi Initialize(key) từ config `Security:PhoneHashKey` —
    /// fallback dev key chỉ để test/dev chạy được, KHÔNG an toàn cho production thật
    /// (ai có key rainbow-table được không gian ~10^9 số VN).
    /// </summary>
    public static class PhoneHashAccessor
    {
        private static readonly object Lock = new();
        private static byte[]? _key;

        // Dev fallback — deterministic để hash ổn định qua restart trong dev/test.
        // Production override qua Initialize. Đổi key = invalidate toàn bộ hash column
        // (cần backfill lại) nên key rotation phải là quy trình riêng.
        private static readonly byte[] DevFallbackKey =
            Encoding.UTF8.GetBytes("vanan-dev-phone-hash-key-NOT-FOR-PRODUCTION");

        public static void Initialize(string key)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(key);
            lock (Lock)
            {
                _key = Encoding.UTF8.GetBytes(key);
            }
        }

        public static bool IsInitialized
        {
            get { lock (Lock) return _key != null; }
        }

        /// <summary>Canonical tail-9 digits của phone VN — null khi không đủ 9 digits.</summary>
        public static string? CanonicalTail9(string? phone)
        {
            if (string.IsNullOrWhiteSpace(phone)) return null;
            var digits = new string(phone.Where(char.IsDigit).ToArray());
            return digits.Length >= 9 ? digits[^9..] : null;
        }

        /// <summary>HMAC-SHA256 hex (64 chars lowercase) của canonical tail-9 — null khi phone invalid.</summary>
        public static string? ComputeHash(string? phone)
        {
            var tail9 = CanonicalTail9(phone);
            if (tail9 == null) return null;
            byte[] key;
            lock (Lock)
            {
                key = _key ?? DevFallbackKey;
            }
            using var hmac = new HMACSHA256(key);
            var bytes = hmac.ComputeHash(Encoding.UTF8.GetBytes(tail9));
            return Convert.ToHexString(bytes).ToLowerInvariant();
        }
    }
}
