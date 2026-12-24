using System.Net.Http.Json;
using System.Text.Json;

namespace VanAn.KhachLink.Services.Http;

/// <summary>
/// PR6F (SRS v2.1 ONB-4): gift VIP client — create/get-info/redeem qua Gateway.
/// Fail-open theo convention KhachLink: lỗi mạng → null/fail result, UI ẩn hoặc báo nhẹ.
/// </summary>
public class PriorityGiftHttpService(
    IHttpClientFactory httpClientFactory,
    ILogger<PriorityGiftHttpService> logger)
{
    private readonly HttpClient _httpClient = httpClientFactory.CreateClient("gateway");
    private readonly ILogger<PriorityGiftHttpService> _logger = logger;

    private static readonly JsonSerializerOptions JsonOpts = new() { PropertyNameCaseInsensitive = true };

    public sealed record GiftCreateResult(bool Success, string? Error, string? Code, string? CheckoutUrl);
    public sealed record GiftInfoModel(bool Found, string? Status, string? PlanName, int? DurationDays,
        bool Claimable, DateTime? ClaimExpiresAt);
    public sealed record GiftRedeemResult(bool Success, string? Error, string? PlanName);

    /// <summary>POST /api/v1/priority/gifts — người mua tạo gift, nhận code + checkout URL.</summary>
    public async Task<GiftCreateResult> CreateGiftAsync(string planCode, string customerToken, CancellationToken ct = default)
    {
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, "api/v1/priority/gifts");
            req.Headers.Add("X-Customer-Token", customerToken);
            req.Content = JsonContent.Create(new { planCode });
            var resp = await _httpClient.SendAsync(req, ct);
            var body = await resp.Content.ReadFromJsonAsync<CreateResponse>(JsonOpts, ct);
            if (!resp.IsSuccessStatusCode)
            {
                var err = await TryReadErrorAsync(resp, ct);
                return new GiftCreateResult(false, err ?? "create_failed", null, null);
            }
            return new GiftCreateResult(true, null, body?.Code, body?.CheckoutUrl);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Gift create failed — fail-open");
            return new GiftCreateResult(false, "network_error", null, null);
        }
    }

    /// <summary>GET info public — không cần token.</summary>
    public async Task<GiftInfoModel> GetGiftInfoAsync(string code, CancellationToken ct = default)
    {
        try
        {
            var resp = await _httpClient.GetAsync($"api/v1/priority/gifts/{Uri.EscapeDataString(code)}", ct);
            if (!resp.IsSuccessStatusCode) return new GiftInfoModel(false, null, null, null, false, null);
            var body = await resp.Content.ReadFromJsonAsync<InfoResponse>(JsonOpts, ct);
            if (body == null) return new GiftInfoModel(false, null, null, null, false, null);
            return new GiftInfoModel(true, body.Status, body.PlanName, body.DurationDays,
                body.Claimable, body.ClaimExpiresAt);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Gift info failed — fail-open");
            return new GiftInfoModel(false, null, null, null, false, null);
        }
    }

    /// <summary>POST redeem — người nhận kích hoạt gói cho chính mình.</summary>
    public async Task<GiftRedeemResult> RedeemAsync(string code, string customerToken, CancellationToken ct = default)
    {
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Post,
                $"api/v1/priority/gifts/{Uri.EscapeDataString(code)}/redeem");
            req.Headers.Add("X-Customer-Token", customerToken);
            var resp = await _httpClient.SendAsync(req, ct);
            if (!resp.IsSuccessStatusCode)
            {
                var err = await TryReadErrorAsync(resp, ct);
                return new GiftRedeemResult(false, err ?? "redeem_failed", null);
            }
            var body = await resp.Content.ReadFromJsonAsync<RedeemResponse>(JsonOpts, ct);
            return new GiftRedeemResult(true, null, body?.PlanName);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Gift redeem failed — fail-open");
            return new GiftRedeemResult(false, "network_error", null);
        }
    }

    private static async Task<string?> TryReadErrorAsync(HttpResponseMessage resp, CancellationToken ct)
    {
        try
        {
            var body = await resp.Content.ReadFromJsonAsync<ErrorResponse>(JsonOpts, ct);
            return body?.Error;
        }
        catch { return null; }
    }

    private sealed record CreateResponse(string? Code, string? CheckoutUrl);
    private sealed record InfoResponse(string? Status, string? PlanName, int? DurationDays,
        bool Claimable, DateTime? ClaimExpiresAt);
    private sealed record RedeemResponse(Guid? SubscriptionId, string? PlanName);
    private sealed record ErrorResponse(string? Error);
}
