using System.Net;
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

    // Gateway serializes enums as strings (JsonStringEnumConverter globally in 2_Gateway/Program.cs)
    // — client MUST mirror that or every enum-bearing payload throws JsonException and the
    // fail-open catch hides the component silently (F18: picker/wallet/membership never rendered).
    private static readonly JsonSerializerOptions _jsonOpts = new()
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() }
    };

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
        if (resp.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            return new PrioritySubscribeResultModel(false, "unauthorized", null, null, null, null, null);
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

    /// <summary>PR6C: GET /plans — catalog đang bán (public, không cần token). Fail-open: empty → picker ẩn.</summary>
    public async Task<IReadOnlyList<PriorityPlanModel>> GetPlansAsync(CancellationToken ct = default)
    {
        try
        {
            var resp = await _httpClient.GetAsync("/api/v1/priority/membership/plans", ct);
            if (!resp.IsSuccessStatusCode) return Array.Empty<PriorityPlanModel>();
            return await resp.Content.ReadFromJsonAsync<List<PriorityPlanModel>>(_jsonOpts, ct)
                   ?? new List<PriorityPlanModel>();
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Priority plans fetch failed — picker hidden.");
            return Array.Empty<PriorityPlanModel>();
        }
    }

    /// <summary>PR6C: POST /subscribe-plan — mua theo plan catalog (vé/membership). Credit grant khi payment confirm.</summary>
    public async Task<PrioritySubscribeResultModel?> SubscribePlanAsync(
        string planCode, string customerToken, string? returnUrl = null, CancellationToken ct = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/priority/membership/subscribe-plan");
        request.Headers.Add("X-Customer-Token", customerToken);
        request.Content = JsonContent.Create(new { planCode, returnUrl });
        var resp = await _httpClient.SendAsync(request, ct);
        if (resp.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            return new PrioritySubscribeResultModel(false, "unauthorized", null, null, null, null, null);
        var body = await resp.Content.ReadFromJsonAsync<PrioritySubscribeResultModel>(_jsonOpts, ct);
        if (body is null)
            return new PrioritySubscribeResultModel(false, $"http_{(int)resp.StatusCode}", null, null, null, null, null);
        return body with { Success = resp.IsSuccessStatusCode && body.Success };
    }

    /// <summary>PR6C: GET /wallet — ví credit VIP. Fail-open: null → card ẩn.
    /// Endpoint không gate theo feature flag (credit là tiền khách đã trả).</summary>
    public async Task<PriorityWalletViewModel?> GetWalletAsync(string customerToken, CancellationToken ct = default)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/priority/membership/wallet");
            request.Headers.Add("X-Customer-Token", customerToken);
            var resp = await _httpClient.SendAsync(request, ct);
            if (!resp.IsSuccessStatusCode) return null;
            return await resp.Content.ReadFromJsonAsync<PriorityWalletViewModel>(_jsonOpts, ct);
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Priority wallet fetch failed — card hidden.");
            return null;
        }
    }
}

/// <summary>PR6C — mirror PriorityPlanView (Gateway). Enum mirrors 1_Shared/Domain.cs —
/// server emits string names (JsonStringEnumConverter), NOT numeric values.</summary>
public sealed record PriorityPlanModel(
    string Code,
    string NameVi,
    int DurationDays,
    decimal PriceVnd,
    bool AutoRenew,
    bool GrantsAnnualDiscount,
    CreditExpiryPolicyMirror ExpiryPolicy,
    PlanIssuingTenantModel? IssuingTenant = null)
{
    /// <summary>Vé VIP ngắn hạn: credit hết hạn theo duration — không gia hạn.</summary>
    public bool IsTicket => !AutoRenew && ExpiryPolicy == CreditExpiryPolicyMirror.ExpiresWithDuration;

    /// <summary>PR7E: silo plan — credit chỉ dùng tại quán phát hành.</summary>
    public bool IsSilo => IssuingTenant is not null;
}

/// <summary>PR7E — mirror PlanIssuingTenant (Gateway): tenant phát hành silo plan.</summary>
public sealed record PlanIssuingTenantModel(Guid Id, string Name);

/// <summary>PR6C — mirror CreditWalletView (Gateway): balance + lots FEFO order.
/// PR7E: + ScopedBalance breakdown theo scope (platform vs per-tenant).</summary>
public sealed record PriorityWalletViewModel(
    bool HasAccount,
    decimal BalanceVnd,
    IReadOnlyList<PriorityCreditLotModel> Lots,
    WalletScopedBalanceModel? ScopedBalance = null);

/// <summary>PR7E — mirror CreditScopedBalance: platform total + per-tenant silo balances.</summary>
public sealed record WalletScopedBalanceModel(
    decimal Platform,
    IReadOnlyList<TenantCreditBalanceModel> ByTenant);

public sealed record TenantCreditBalanceModel(
    Guid TenantId,
    string TenantName,
    decimal BalanceVnd);

public sealed record PriorityCreditLotModel(
    Guid LotId,
    string PlanCode,
    decimal RemainingVnd,
    DateTime PurchasedAt,
    DateTime? ExpiresAt);

/// <summary>Mirror của PriorityMembershipView (Gateway) — JSON snake/camel insensitive.</summary>
public sealed record PriorityMembershipViewModel(
    Guid? MembershipId,
    Guid CustomerId,
    PriorityMembershipLevelMirror Level,
    PriorityMembershipStatusMirror Status,
    DateTime? StartedAt,
    Guid? SubscriptionId,
    SubscriptionPeriodMirror? Period,
    PrioritySubscriptionStatusMirror? SubscriptionStatus,
    decimal? PriceVnd,
    DateTime? CurrentPeriodStart,
    DateTime? CurrentPeriodEnd,
    bool AutoRenew,
    DateTime? GraceUntil,
    DateTime? CancelledAt,
    string? PendingCheckoutUrl,
    PlanIssuingTenantModel? ScopedTenant = null)
{
    public bool IsPremium => Level == PriorityMembershipLevelMirror.Premium;
    public bool HasActiveSubscription => SubscriptionStatus is PrioritySubscriptionStatusMirror.Active or PrioritySubscriptionStatusMirror.Grace;
    public bool HasPendingPayment => !string.IsNullOrEmpty(PendingCheckoutUrl);
}

/// <summary>Enum mirrors — names MUST match 1_Shared/Domain.cs exactly (string deserialization).</summary>
public enum CreditExpiryPolicyMirror { ExpiresWithDuration = 1, NeverExpires = 2 }
public enum PriorityMembershipLevelMirror { Free = 0, Premium = 1 }
public enum PriorityMembershipStatusMirror { None = 0, Active = 1, Grace = 2, Expired = 3, Cancelled = 4 }
public enum SubscriptionPeriodMirror { Monthly = 1, Annual = 2, Ticket = 3 }
public enum PrioritySubscriptionStatusMirror { PendingPayment = 0, Active = 1, Grace = 2, Expired = 3, Cancelled = 4 }

public sealed record PrioritySubscribeResultModel(
    bool Success,
    string? Error,
    Guid? MembershipId,
    Guid? SubscriptionId,
    Guid? GatewayPaymentId,
    decimal? PriceVnd,
    string? CheckoutUrl);
