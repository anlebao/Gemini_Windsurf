using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.JSInterop;

namespace VanAn.GuardApp.Services.Capture;

/// <summary>Persistence của cipher blob — prod: localStorage qua guard-camera-net.js; test: in-memory.</summary>
public interface ICameraCredentialStore
{
    Task<string?> GetAsync(string key, CancellationToken ct = default);
    Task SetAsync(string key, string blobJson, CancellationToken ct = default);
    Task RemoveAsync(string key, CancellationToken ct = default);
}

public interface ICredentialVault
{
    Task SaveAsync(string cameraId, string user, string password, string pin, CancellationToken ct = default);
    Task<CameraCredentials?> LoadAsync(string cameraId, string pin, CancellationToken ct = default);
    Task DeleteAsync(string cameraId, CancellationToken ct = default);
}

/// <summary>
/// T2: credential camera mã hoá local-only — PBKDF2(PIN) + AES-GCM, thực hiện bằng .NET crypto
/// (test được thật, không phụ thuộc WebCrypto). Chỉ cipher blob được persist; credential
/// KHÔNG bao giờ gửi Gateway (không có HttpClient trong dependency — by construction).
/// </summary>
public sealed class CredentialVault(ICameraCredentialStore store) : ICredentialVault
{
    private const int SaltBytes = 16;
    private const int IvBytes = 12;
    private const int Iterations = 100_000;

    public async Task SaveAsync(
        string cameraId, string user, string password, string pin, CancellationToken ct = default)
    {
        var salt = RandomNumberGenerator.GetBytes(SaltBytes);
        var iv = RandomNumberGenerator.GetBytes(IvBytes);
        var key = DeriveKey(pin, salt);

        var plain = JsonSerializer.SerializeToUtf8Bytes(new CameraCredentials(user, password));
        var cipher = new byte[plain.Length];
        var tag = new byte[AesGcm.TagByteSizes.MaxSize];
        using (var aes = new AesGcm(key, AesGcm.TagByteSizes.MaxSize))
            aes.Encrypt(iv, plain, cipher, tag);

        var blob = JsonSerializer.Serialize(new VaultBlob(
            Convert.ToBase64String(salt),
            Convert.ToBase64String(iv),
            Convert.ToBase64String(tag),
            Convert.ToBase64String(cipher)));

        await store.SetAsync(Key(cameraId), blob, ct);
    }

    public async Task<CameraCredentials?> LoadAsync(
        string cameraId, string pin, CancellationToken ct = default)
    {
        var raw = await store.GetAsync(Key(cameraId), ct);
        if (raw is null) return null;

        try
        {
            var blob = JsonSerializer.Deserialize<VaultBlob>(raw);
            if (blob is null) return null;

            var key = DeriveKey(pin, Convert.FromBase64String(blob.Salt));
            var cipher = Convert.FromBase64String(blob.Data);
            var plain = new byte[cipher.Length];
            using (var aes = new AesGcm(key, AesGcm.TagByteSizes.MaxSize))
                aes.Decrypt(Convert.FromBase64String(blob.Iv), cipher,
                    Convert.FromBase64String(blob.Tag), plain);

            return JsonSerializer.Deserialize<CameraCredentials>(plain);
        }
        catch (Exception ex) when (ex is CryptographicException or JsonException or FormatException)
        {
            return null;
        }
    }

    public Task DeleteAsync(string cameraId, CancellationToken ct = default) =>
        store.RemoveAsync(Key(cameraId), ct);

    private static string Key(string cameraId) => $"cam-{cameraId}";

    private static byte[] DeriveKey(string pin, byte[] salt) =>
        Rfc2898DeriveBytes.Pbkdf2(pin, salt, Iterations, HashAlgorithmName.SHA256, 32);

    private sealed record VaultBlob(string Salt, string Iv, string Tag, string Data);
}

/// <summary>Prod store — ciphertext blob trong localStorage qua guard-camera-net.js.</summary>
public sealed class JsCameraCredentialStore(IJSRuntime js) : ICameraCredentialStore
{
    public async Task<string?> GetAsync(string key, CancellationToken ct = default) =>
        await js.InvokeAsync<string?>("vananGuardCam.vaultGet", ct, key);

    public async Task SetAsync(string key, string blobJson, CancellationToken ct = default) =>
        await js.InvokeVoidAsync("vananGuardCam.vaultSet", ct, key, blobJson);

    public async Task RemoveAsync(string key, CancellationToken ct = default) =>
        await js.InvokeVoidAsync("vananGuardCam.vaultRemove", ct, key);
}
