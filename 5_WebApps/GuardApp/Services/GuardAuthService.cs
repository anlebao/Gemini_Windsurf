using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.JSInterop;

namespace VanAn.GuardApp.Services;

/// <summary>F3: pairing + device token storage (WebCrypto, PIN-derived key).</summary>
public interface IGuardAuthService
{
    Task<bool> HasTokenAsync();
    Task PairAsync(Guid deviceId, string pairingKey, string pin);
    Task<string?> GetTokenAsync(string pin);
    Task LogoutAsync();
}

public sealed class GuardAuthService(HttpClient http, IJSRuntime js) : IGuardAuthService
{
    public async Task<bool> HasTokenAsync() =>
        await js.InvokeAsync<bool>("vananGuardAuth.hasToken");

    public async Task PairAsync(Guid deviceId, string pairingKey, string pin)
    {
        var response = await http.PostAsJsonAsync(
            "/api/guard/devices/pair",
            new PairDeviceRequest(deviceId, pairingKey));

        if (!response.IsSuccessStatusCode)
        {
            var body = await response.Content.ReadAsStringAsync();
            throw new InvalidOperationException(ExtractError(body, response.StatusCode));
        }

        var result = await response.Content.ReadFromJsonAsync<PairDeviceResponse>();
        if (result is null || string.IsNullOrWhiteSpace(result.Token))
            throw new InvalidOperationException("Phản hồi pairing không hợp lệ.");

        await js.InvokeVoidAsync("vananGuardAuth.save", result.Token, pin);
    }

    public async Task<string?> GetTokenAsync(string pin) =>
        await js.InvokeAsync<string?>("vananGuardAuth.load", pin);

    public Task LogoutAsync() => js.InvokeVoidAsync("vananGuardAuth.clear").AsTask();

    private static string ExtractError(string body, System.Net.HttpStatusCode status)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("error", out var error))
                return error.GetString() ?? $"Pairing failed ({(int)status}).";
        }
        catch (JsonException)
        {
            // body không phải JSON — trả nguyên văn bên dưới
        }

        return string.IsNullOrWhiteSpace(body) ? $"Pairing failed ({(int)status})." : body;
    }
}

public record PairDeviceRequest(Guid DeviceId, string PairingKey);

public record PairDeviceResponse(string Token, DateTime ExpiresAt);
