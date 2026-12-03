using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace VanAn.GuardApp.Services.Offline;

/// <summary>F4: POST batch sync lên Gateway bằng device token.</summary>
public sealed class HttpOfflineSyncTransport(HttpClient http, DeviceSession device) : IOfflineSyncTransport
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
    };

    public async Task<GuardSyncResult> SyncAsync(
        IReadOnlyList<GuardSyncItem> items, CancellationToken ct = default)
    {
        if (!device.IsUnlocked)
            throw new InvalidOperationException("Thiết bị chưa mở khoá.");

        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/guard/sessions/sync")
        {
            Content = JsonContent.Create(new { items }, options: Json)
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", device.Token);

        var response = await http.SendAsync(request, ct);
        if (!response.IsSuccessStatusCode)
        {
            var body = await response.Content.ReadAsStringAsync(ct);
            throw new HttpRequestException($"Sync failed ({(int)response.StatusCode}): {body}");
        }

        var result = await response.Content.ReadFromJsonAsync<GuardSyncResult>(Json, ct);
        return result ?? throw new InvalidOperationException("Sync response không hợp lệ.");
    }
}
