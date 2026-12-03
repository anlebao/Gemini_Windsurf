using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace VanAn.GuardApp.Services.Offline;

/// <summary>F4: nạp token batch từ Gateway (device token) → IndexedDB.</summary>
public sealed class TokenReservationService(HttpClient http, DeviceSession device, ITokenBatchStore store)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
    };

    public async Task<int> ReserveAsync(int count = 500, CancellationToken ct = default)
    {
        if (!device.IsUnlocked)
            throw new InvalidOperationException("Thiết bị chưa mở khoá.");

        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/guard/tokens/reserve")
        {
            Content = JsonContent.Create(
                new { deviceId = device.DeviceId, count, forDate = DateTime.UtcNow.Date },
                options: Json)
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", device.Token);

        var response = await http.SendAsync(request, ct);
        if (!response.IsSuccessStatusCode)
        {
            var body = await response.Content.ReadAsStringAsync(ct);
            throw new HttpRequestException($"Reserve failed ({(int)response.StatusCode}): {body}");
        }

        var result = await response.Content.ReadFromJsonAsync<ReservationResponse>(Json, ct)
            ?? throw new InvalidOperationException("Reserve response không hợp lệ.");

        var tokens = result.Tokens.Select(t => new LocalToken
        {
            TokenId = t.TokenId,
            Token = t.Token,
            ShortCode = t.ShortCode,
            ForDate = result.ForDate
        }).ToList();

        await store.SaveBatchAsync(tokens, ct);
        return tokens.Count;
    }

    private sealed record ReservationResponse(Guid BatchId, DateTime ForDate, List<ReservedToken> Tokens);
    private sealed record ReservedToken(Guid TokenId, string Token, string ShortCode);
}
