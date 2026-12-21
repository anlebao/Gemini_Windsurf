using System.Net.Http.Json;
using System.Text.Json;

namespace VanAn.KhachLink.Services.Http;

/// <summary>
/// PR3B — KhachLink client for the Gateway Priority membership endpoints
/// (api/v1/priority/membership/me|subscribe|cancel). All calls require X-Customer-Token.
/// Read path fails open (null → caller hides the membership card); write paths return
/// typed results so the UI can surface inline errors.
/// </summary>
public class PriorityMembershipHttpService(
    IHttpClientFactory httpClientFactory,
    ILogger<PriorityMembershipHttpService> logger)
{
    private readonly HttpClient _httpClient = httpClientFactory.CreateClient("gateway");
    private readonly ILogger<PriorityMembershipHttpService> _logger = logger;

    private static readonly JsonSerializerOptions _jsonOpts = new() { PropertyNameCaseInsensitive = true };

    /// <summary>GET /me — null on any failure (fail-open: card stays hidden).</summary>
    public async Task<PriorityMembershipViewModel?> GetMyMembershipAsync(string customerToken, CancellationToken ct = default)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/priority/membership/me");
            request.Headers.Add("X-Customer-Token", customerToken);
            var resp = await _httpClient.SendAsync(request, ct);
            if (!resp.IsSuccessStatusCode)
            {
                _logger.LogDebug("Priority membership returned {StatusCode}", (int)resp.StatusCode);
                return null;
            }
            return await resp.Content.ReadFromJsonAsync<PriorityMembershipViewModel>(_jsonOpts, ct);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Priority membership fetch failed — card hidden.");
            return null;
        }
    }

    /// <summary>POST /subscribe — trả subscribe result (checkoutUrl để redirect Tingee/VietQR).</summary>
    public async Task<PrioritySubscribeResultModel?> SubscribeAsync(
        int period, string customerToken, CancellationToken ct = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/priority/membership/subscribe");
        request.Headers.Add("X-Customer-Token", customerToken);
        request.Content = JsonContent.Create(new { period });
        var resp = await _httpClient.SendAsync(request, ct);
        var body = await resp.Content.ReadFromJsonAsync<PrioritySubscribeResultModel>(_jsonOpts, ct);
        if (body is null)
            return new PrioritySubscribeResultModel(false, $"http_{(int)resp.StatusCode}", null, null, null, null, null);
        return body with { Success = resp.IsSuccessStatusCode && body.Success };
    }

    /// <summary>POST /cancel — end-of-period semantics; false nếu không có active subscription.</summary>
    public async Task<bool> CancelAsync(string? reason, string customerToken, CancellationToken ct = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/priority/membership/cancel");
        request.Headers.Add("X-Customer-Token", customerToken);
        request.Content = JsonContent.Create(new { reason });
        var resp = await _httpClient.SendAsync(request, ct);
        return resp.IsSuccessStatusCode;
    }
}

/// <summary>Mirror của PriorityMembershipView (Gateway) — JSON snake/camel insensitive.</summary>
public sealed record PriorityMembershipViewModel(
    Guid? MembershipId,
    Guid CustomerId,
    int Level,
    int Status,
    DateTime? StartedAt,
    Guid? SubscriptionId,
    int? Period,
    int? SubscriptionStatus,
    decimal? PriceVnd,
    DateTime? CurrentPeriodStart,
    DateTime? CurrentPeriodEnd,
    bool AutoRenew,
    DateTime? GraceUntil,
    DateTime? CancelledAt,
    string? PendingCheckoutUrl)
{
    public bool IsPremium => Level == 1; // PriorityMembershipLevel.Premium
    public bool HasActiveSubscription => SubscriptionStatus is 1 or 2; // Active | Grace
    public bool HasPendingPayment => !string.IsNullOrEmpty(PendingCheckoutUrl);
}

public sealed record PrioritySubscribeResultModel(
    bool Success,
    string? Error,
    Guid? MembershipId,
    Guid? SubscriptionId,
    Guid? GatewayPaymentId,
    decimal? PriceVnd,
    string? CheckoutUrl);
