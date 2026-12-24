using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace VanAn.ShopERP.Services.Priority;

/// <summary>
/// PR6D (SRS v2.1 ONB-3): ShopERP → Gateway onboarding/grant boundary.
/// Staff session validate ở ShopERP controller trước — client này chỉ forward
/// qua GatewayInternal (X-Internal-Api-Key). Fail-safe: transport error → Success=false.
/// </summary>
public interface IPriorityOnboardingGatewayClient
{
    Task<OnboardingLinkResult> CreateOnboardingLinkAsync(
        Guid tenantId, Guid staffUserId, string customerPhone, string planCode, CancellationToken ct = default);
    Task<GrantResult> CreateGrantAsync(
        Guid tenantId, Guid staffUserId, string customerPhone, string reason, CancellationToken ct = default);
    Task<GrantQuotaResult> GetQuotaAsync(Guid tenantId, CancellationToken ct = default);
    Task<IReadOnlyList<GrantAuditRow>> ListGrantsAsync(Guid tenantId, int take = 50, CancellationToken ct = default);
    Task<StaffCheckinResult> StaffCheckinAsync(
        Guid tenantId, Guid staffUserId, string customerPhone, CancellationToken ct = default);
    Task<LinkStatusResult> GetLinkStatusAsync(Guid subscriptionId, CancellationToken ct = default);
}

public sealed record OnboardingLinkResult(
    bool Success, string? Error, Guid? CustomerId, string? MagicUrl, bool IsNewCustomer, int ExpiresInSeconds);

public sealed record GrantResult(
    bool Success, string? Error, Guid? SubscriptionId, decimal CreditGrantedVnd,
    DateTime? MembershipEndsAt, int QuotaUsed, int QuotaLimit);

public sealed record GrantQuotaResult(bool Success, int Used, int Quota, int Remaining);

public sealed record StaffCheckinResult(
    bool Success, string? Error, Guid? SessionId, bool AlreadyCheckedIn);

public sealed record LinkStatusResult(
    bool Success, bool IsPaid, string? Status, DateTime? CurrentPeriodEnd);

public sealed record GrantAuditRow(
    Guid SubscriptionId, Guid CustomerId, Guid GrantedByUserId, Guid GrantedTenantId,
    string Reason, DateTime CreatedAtUtc, DateTime MembershipEndsAtUtc);

public sealed class PriorityOnboardingGatewayClient(
    IHttpClientFactory httpClientFactory,
    ILogger<PriorityOnboardingGatewayClient>? logger = null) : IPriorityOnboardingGatewayClient
{
    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web);

    public async Task<OnboardingLinkResult> CreateOnboardingLinkAsync(
        Guid tenantId, Guid staffUserId, string customerPhone, string planCode, CancellationToken ct = default)
    {
        try
        {
            var client = httpClientFactory.CreateClient("GatewayInternal");
            var resp = await client.PostAsJsonAsync("/api/internal/priority/onboarding-links",
                new { tenantId, staffUserId, customerPhone, planCode, returnUrl = (string?)null }, JsonOpts, ct);
            var body = await resp.Content.ReadFromJsonAsync<OnboardingLinkDto>(JsonOpts, ct);
            if (!resp.IsSuccessStatusCode)
                return new OnboardingLinkResult(false, body?.Error ?? $"http_{(int)resp.StatusCode}", null, null, false, 0);
            return new OnboardingLinkResult(true, null, body?.CustomerId, body?.MagicUrl,
                body?.IsNewCustomer ?? false, body?.ExpiresInSeconds ?? 0);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            logger?.LogWarning(ex, "Onboarding link transport error");
            return new OnboardingLinkResult(false, "unavailable", null, null, false, 0);
        }
    }

    public async Task<GrantResult> CreateGrantAsync(
        Guid tenantId, Guid staffUserId, string customerPhone, string reason, CancellationToken ct = default)
    {
        try
        {
            var client = httpClientFactory.CreateClient("GatewayInternal");
            var resp = await client.PostAsJsonAsync("/api/internal/priority/grants",
                new { tenantId, staffUserId, customerPhone, reason }, JsonOpts, ct);
            var body = await resp.Content.ReadFromJsonAsync<GrantDto>(JsonOpts, ct);
            if (!resp.IsSuccessStatusCode)
                return new GrantResult(false, body?.Error ?? $"http_{(int)resp.StatusCode}", null, 0m, null, body?.QuotaUsed ?? 0, body?.QuotaLimit ?? 0);
            return new GrantResult(true, null, body?.SubscriptionId, body?.CreditGrantedVnd ?? 0m,
                body?.MembershipEndsAt, body?.QuotaUsed ?? 0, body?.QuotaLimit ?? 0);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            logger?.LogWarning(ex, "Grant transport error");
            return new GrantResult(false, "unavailable", null, 0m, null, 0, 0);
        }
    }

    public async Task<GrantQuotaResult> GetQuotaAsync(Guid tenantId, CancellationToken ct = default)
    {
        try
        {
            var client = httpClientFactory.CreateClient("GatewayInternal");
            var dto = await client.GetFromJsonAsync<QuotaDto>($"/api/internal/priority/grants/quota?tenantId={tenantId}", JsonOpts, ct);
            return dto is null
                ? new GrantQuotaResult(false, 0, 0, 0)
                : new GrantQuotaResult(true, dto.Used, dto.Quota, dto.Remaining);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            logger?.LogWarning(ex, "Grant quota transport error");
            return new GrantQuotaResult(false, 0, 0, 0);
        }
    }

    public async Task<IReadOnlyList<GrantAuditRow>> ListGrantsAsync(Guid tenantId, int take = 50, CancellationToken ct = default)
    {
        try
        {
            var client = httpClientFactory.CreateClient("GatewayInternal");
            var rows = await client.GetFromJsonAsync<List<GrantAuditRow>>(
                $"/api/internal/priority/grants?tenantId={tenantId}&take={take}", JsonOpts, ct);
            return rows ?? [];
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            logger?.LogWarning(ex, "Grant audit transport error");
            return [];
        }
    }

    public async Task<StaffCheckinResult> StaffCheckinAsync(
        Guid tenantId, Guid staffUserId, string customerPhone, CancellationToken ct = default)
    {
        try
        {
            var client = httpClientFactory.CreateClient("GatewayInternal");
            var resp = await client.PostAsJsonAsync("/api/internal/priority/staff-initiated-checkin",
                new { tenantId, staffUserId, customerPhone }, JsonOpts, ct);
            var body = await resp.Content.ReadFromJsonAsync<StaffCheckinDto>(JsonOpts, ct);
            if (!resp.IsSuccessStatusCode)
                return new StaffCheckinResult(false, body?.Error ?? $"http_{(int)resp.StatusCode}", null, false);
            return new StaffCheckinResult(true, null, body?.SessionId, body?.AlreadyCheckedIn ?? false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            logger?.LogWarning(ex, "Staff check-in transport error");
            return new StaffCheckinResult(false, "unavailable", null, false);
        }
    }

    public async Task<LinkStatusResult> GetLinkStatusAsync(Guid subscriptionId, CancellationToken ct = default)
    {
        try
        {
            var client = httpClientFactory.CreateClient("GatewayInternal");
            var dto = await client.GetFromJsonAsync<LinkStatusDto>(
                $"/api/internal/priority/subscriptions/{subscriptionId}/status", JsonOpts, ct);
            return dto is null
                ? new LinkStatusResult(false, false, null, null)
                : new LinkStatusResult(true, dto.IsPaid, dto.Status, dto.CurrentPeriodEnd);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            logger?.LogWarning(ex, "Link status transport error");
            return new LinkStatusResult(false, false, null, null);
        }
    }

    private sealed record LinkStatusDto(string? Status, bool IsPaid, DateTime? CurrentPeriodEnd, string? PlanCode);
    private sealed record OnboardingLinkDto(
        Guid CustomerId, string? MagicUrl, bool IsNewCustomer, int ExpiresInSeconds, string? Error);
    private sealed record GrantDto(
        Guid? SubscriptionId, decimal CreditGrantedVnd, DateTime? MembershipEndsAt,
        int QuotaUsed, int QuotaLimit, string? Error);
    private sealed record QuotaDto(int Used, int Quota, int Remaining);
    private sealed record StaffCheckinDto(Guid? SessionId, bool AlreadyCheckedIn, string? Error);
}
