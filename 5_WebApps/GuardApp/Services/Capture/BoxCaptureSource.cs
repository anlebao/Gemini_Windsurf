using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace VanAn.GuardApp.Services.Capture;

/// <summary>
/// T3 client-side: capture qua Gateway — POST /api/parking/cameras/{id}/capture.
/// Camera ở LAN do edge agent / Gateway-direct provider chụp; thiết bị chỉ nhận PhotoKey (R2).
/// Credential camera ở server-side vault — KHÔNG qua thiết bị, khác T2 (credential trong URL camera).
/// Box/agent/Gateway lỗi → CaptureResult fail — caller map evidenceMissing, issue vẫn thành công.
/// </summary>
public sealed class BoxCaptureSource(
    HttpClient http,
    DeviceSession device,
    Guid cameraId) : ICaptureSource
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
    };

    public async Task<CaptureResult> CaptureAsync(CancellationToken ct = default)
    {
        if (!device.IsUnlocked)
            return new(false, null, CameraProbeCode.AuthFailed, "Thiết bị chưa mở khoá.");

        HttpResponseMessage response;
        try
        {
            using var request = new HttpRequestMessage(
                HttpMethod.Post, $"/api/parking/cameras/{cameraId}/capture");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", device.Token);
            response = await http.SendAsync(request, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) // network down / timeout — không throw: issue phải tiếp tục
        {
            return new(false, null, CameraProbeCode.Unreachable, ex.Message);
        }

        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            return new(false, null, CameraProbeCode.AuthFailed, $"HTTP {(int)response.StatusCode}");
        if (response.StatusCode is HttpStatusCode.ServiceUnavailable)
            return new(false, null, CameraProbeCode.UnsupportedPlatform, "Parking camera feature đang tắt.");
        if (response.StatusCode is HttpStatusCode.NotFound)
            return new(false, null, CameraProbeCode.InvalidResponse, "CAM_NOT_FOUND");
        if (!response.IsSuccessStatusCode)
            return new(false, null, CameraProbeCode.Unreachable, $"HTTP {(int)response.StatusCode}");

        BoxCaptureResponse? body;
        try
        {
            body = await response.Content.ReadFromJsonAsync<BoxCaptureResponse>(Json, ct);
        }
        catch (Exception ex)
        {
            return new(false, null, CameraProbeCode.InvalidResponse, ex.Message);
        }
        if (body is null)
            return new(false, null, CameraProbeCode.InvalidResponse, "Empty response");

        if (!body.Success)
            return new(false, null, MapServerError(body.ErrorCode), body.ErrorCode);

        if (string.IsNullOrEmpty(body.PhotoKey))
            return new(false, null, CameraProbeCode.InvalidResponse, "Missing photoKey");

        return new(true, null, null, null, body.PhotoKey);
    }

    /// <summary>Map CAM_* server code → CameraProbeCode gần nhất; code gốc giữ ở Detail.</summary>
    private static CameraProbeCode MapServerError(string? code) => code switch
    {
        "CAM_TIMEOUT" or "CAM_AGENT_TIMEOUT" => CameraProbeCode.Timeout,
        "CAM_AUTH_FAILED" => CameraProbeCode.AuthFailed,
        "CAM_UNREACHABLE" or "CAM_AGENT_OFFLINE" => CameraProbeCode.Unreachable,
        "CAM_UNSUPPORTED" => CameraProbeCode.UnsupportedPlatform,
        _ => CameraProbeCode.InvalidResponse
    };

    private sealed record BoxCaptureResponse(
        bool Success, string? PhotoKey, string? ErrorCode, int LatencyMs);
}
