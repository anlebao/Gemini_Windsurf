using System.Text.Json;
using Microsoft.JSInterop;

namespace VanAn.GuardApp.Services.Capture;

/// <summary>Metadata camera đã cấu hình — plaintext OK (KHÔNG chứa credential).</summary>
public sealed record CameraConfig(string Id, string Name, CameraEndpoint Endpoint);

public interface ICameraConfigStore
{
    Task<IReadOnlyList<CameraConfig>> ListAsync(CancellationToken ct = default);
    Task SaveAsync(IReadOnlyList<CameraConfig> cameras, CancellationToken ct = default);
}

/// <summary>localStorage qua guard-camera-net.js — metadata only.</summary>
public sealed class JsCameraConfigStore(IJSRuntime js) : ICameraConfigStore
{
    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web);

    public async Task<IReadOnlyList<CameraConfig>> ListAsync(CancellationToken ct = default)
    {
        var raw = await js.InvokeAsync<string?>("vananGuardCam.cfgLoad", ct);
        if (string.IsNullOrWhiteSpace(raw)) return [];

        try
        {
            return JsonSerializer.Deserialize<List<CameraConfig>>(raw, JsonOpts) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    public async Task SaveAsync(IReadOnlyList<CameraConfig> cameras, CancellationToken ct = default) =>
        await js.InvokeVoidAsync("vananGuardCam.cfgSave", ct,
            JsonSerializer.Serialize(cameras, JsonOpts));
}
