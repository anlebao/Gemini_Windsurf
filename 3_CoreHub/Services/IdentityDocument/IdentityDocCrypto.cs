using System.Security.Cryptography;

namespace VanAn.CoreHub.Services.IdentityDocument;

/// <summary>
/// DV-1 Phase 3 (NĐ 13/2023 — dữ liệu cá nhân nhạy cảm): AES-256-GCM
/// encryption-at-rest cho vault docs (CCCD/GPKD — PII).
///
/// Format blob lưu trên R2: nonce(12B) || tag(16B) || ciphertext.
/// Key: env/config IdentityDocs__EncryptionKey — base64 của 32 bytes
/// (generate: IdentityDocCrypto.GenerateKey() → ToBase64String).
/// Doc mã hóa nhận diện qua suffix R2Key ".enc" — đọc phải đi qua download
/// endpoint (server decrypt), presigned URL chỉ trả ciphertext.
/// </summary>
public static class IdentityDocCrypto
{
    public const int KeySizeBytes = 32;
    public const int NonceSize = 12;
    public const int TagSize = 16;
    public const string EncryptedKeySuffix = ".enc";

    /// <summary>Khóa mới 256-bit — lưu base64 vào IdentityDocs:EncryptionKey.</summary>
    public static byte[] GenerateKey() => RandomNumberGenerator.GetBytes(KeySizeBytes);

    /// <summary>Parse khóa từ config (base64 32B) — null nếu không hợp lệ.</summary>
    public static byte[]? ParseKey(string? base64)
    {
        if (string.IsNullOrWhiteSpace(base64)) return null;
        try
        {
            var key = Convert.FromBase64String(base64.Trim());
            return key.Length == KeySizeBytes ? key : null;
        }
        catch (FormatException) { return null; }
    }

    /// <summary>Mã hóa — mỗi lần nonce random (không reuse).</summary>
    public static byte[] Encrypt(byte[] plaintext, byte[] key)
    {
        ArgumentNullException.ThrowIfNull(plaintext);
        ArgumentNullException.ThrowIfNull(key);

        var nonce = RandomNumberGenerator.GetBytes(NonceSize);
        var tag = new byte[TagSize];
        var cipher = new byte[plaintext.Length];

        using var aes = new AesGcm(key, TagSize);
        aes.Encrypt(nonce, plaintext, cipher, tag);

        var blob = new byte[NonceSize + TagSize + cipher.Length];
        nonce.CopyTo(blob, 0);
        tag.CopyTo(blob, NonceSize);
        cipher.CopyTo(blob, NonceSize + TagSize);
        return blob;
    }

    /// <summary>Giải mã — CryptographicException nếu sai khóa/blob hỏng.</summary>
    public static byte[] Decrypt(byte[] blob, byte[] key)
    {
        ArgumentNullException.ThrowIfNull(blob);
        ArgumentNullException.ThrowIfNull(key);
        if (blob.Length < NonceSize + TagSize)
            throw new CryptographicException("Encrypted blob too short.");

        var nonce = blob.AsSpan(0, NonceSize);
        var tag = blob.AsSpan(NonceSize, TagSize);
        var cipher = blob.AsSpan(NonceSize + TagSize);
        var plain = new byte[cipher.Length];

        using var aes = new AesGcm(key, TagSize);
        aes.Decrypt(nonce, cipher, tag, plain);
        return plain;
    }
}
