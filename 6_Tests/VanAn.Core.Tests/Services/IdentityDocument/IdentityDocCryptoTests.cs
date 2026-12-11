using System.Security.Cryptography;
using FluentAssertions;
using VanAn.CoreHub.Services.IdentityDocument;
using Xunit;

namespace VanAn.Core.Tests.Services.IdentityDocument;

/// <summary>
/// DV-1 Phase 3 (NĐ13/2023 — PII nhạy cảm): AES-256-GCM encryption-at-rest cho
/// vault docs. Format blob: nonce(12B) + tag(16B) + ciphertext.
/// </summary>
public class IdentityDocCryptoTests
{
    [Fact(DisplayName = "Encrypt_Decrypt_RoundTrip")]
    public void RoundTrip()
    {
        var key = IdentityDocCrypto.GenerateKey();
        var plain = "CCCD 012345678 — PII"u8.ToArray();

        var blob = IdentityDocCrypto.Encrypt(plain, key);
        var back = IdentityDocCrypto.Decrypt(blob, key);

        back.Should().Equal(plain);
        blob.Should().NotEqual(plain); // ciphertext khác plaintext
        blob.Length.Should().Be(plain.Length + IdentityDocCrypto.NonceSize + IdentityDocCrypto.TagSize);
    }

    [Fact(DisplayName = "Encrypt_RandomNonce_DifferentCiphertext")]
    public void RandomNonce()
    {
        var key = IdentityDocCrypto.GenerateKey();
        var plain = "same-bytes"u8.ToArray();

        var a = IdentityDocCrypto.Encrypt(plain, key);
        var b = IdentityDocCrypto.Encrypt(plain, key);

        a.Should().NotEqual(b); // nonce random → ciphertext khác nhau mỗi lần
    }

    [Fact(DisplayName = "Decrypt_WrongKey_Throws")]
    public void WrongKey()
    {
        var blob = IdentityDocCrypto.Encrypt("x"u8.ToArray(), IdentityDocCrypto.GenerateKey());

        var act = () => IdentityDocCrypto.Decrypt(blob, IdentityDocCrypto.GenerateKey());
        act.Should().Throw<CryptographicException>();
    }

    [Fact(DisplayName = "Decrypt_TruncatedBlob_Throws")]
    public void Truncated()
    {
        var blob = IdentityDocCrypto.Encrypt("x"u8.ToArray(), IdentityDocCrypto.GenerateKey());

        var act = () => IdentityDocCrypto.Decrypt(blob[..10], IdentityDocCrypto.GenerateKey());
        act.Should().Throw<CryptographicException>();
    }

    [Theory(DisplayName = "ParseKey_ValidatesBase64_32Bytes")]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("not-base64!!!", false)]
    public void ParseKey_Invalid(string? input, bool expected)
    {
        (IdentityDocCrypto.ParseKey(input) is not null).Should().Be(expected);
    }

    [Fact(DisplayName = "ParseKey_32ByteBase64_ReturnsKey")]
    public void ParseKey_Valid()
    {
        var key = IdentityDocCrypto.GenerateKey();
        IdentityDocCrypto.ParseKey(Convert.ToBase64String(key)).Should().Equal(key);
    }

    [Fact(DisplayName = "ParseKey_WrongLength_ReturnsNull")]
    public void ParseKey_WrongLength()
    {
        IdentityDocCrypto.ParseKey(Convert.ToBase64String(new byte[16])).Should().BeNull();
    }
}
