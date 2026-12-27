using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using VanAn.Shared.Domain;

namespace VanAn.ShopERP.Services.Priority;

/// <summary>
/// PR7B (SRS v2.3 §6): ShopERP → Gateway silo plan CRUD boundary.
/// Owner session validate ở ShopERP controller trước — client này chỉ forward
/// qua GatewayInternal (X-Internal-Api-Key). Fail-safe: transport error → Success=false.
/// </summary>
public interface IPriorityPlansGatewayClient
{
    Task<IReadOnlyList<SiloPlanInfo>> ListPlansAsync(Guid tenantId, CancellationToken ct = default);
    Task<SiloPlanResult> CreatePlanAsync(Guid tenantId, SiloPlanUpsert plan, CancellationToken ct = default);
    Task<SiloPlanResult> UpdatePlanAsync(Guid tenantId, string code, SiloPlanUpsert plan, CancellationToken ct = default);
    Task<SiloPlanResult> DeactivatePlanAsync(Guid tenantId, string code, CancellationToken ct = default);
    Task<SiloReportInfo> GetReportAsync(Guid tenantId, CancellationToken ct = default);
}

public sealed record SiloPlanUpsert(
    string? Code, string? NameVi, int DurationDays, decimal PriceVnd, bool AutoRenew,
    CreditExpiryPolicy? ExpiryPolicy, bool? GrantsAnnualDiscount, int? SortOrder, PriorityMechanism? Mechanism);

public sealed record SiloPlanInfo(
    Guid Id, string Code, string NameVi, int DurationDays, decimal PriceVnd,
    bool AutoRenew, bool IsActive, CreditExpiryPolicy ExpiryPolicy,
    bool GrantsAnnualDiscount, int SortOrder, PriorityMechanism? Mechanism, Guid TenantId);

public sealed record SiloPlanResult(bool Success, string? Error, SiloPlanInfo? Plan);

/// <summary>PR7F: aggregate cho owner report — tổng credit đã bán + đã burn tại quán.</summary>
public sealed record SiloReportInfo(decimal SoldVnd, decimal BurnedVnd, int ActivePlans);

public sealed class PriorityPlansGatewayClient(
    IHttpClientFactory httpClientFactory,
    ILogger<PriorityPlansGatewayClient>? logger = null) : IPriorityPlansGatewayClient
{
    /// <summary>Gateway serializes enums as strings (JsonStringEnumConverter global) —
    /// client PHẢI mirror: thiếu converter → deserialize expiryPolicy throw →
    /// catch fail-open trả list rỗng im lặng (F18-class bug).</summary>
    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web)
    {
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() }
    };

    public async Task<IReadOnlyList<SiloPlanInfo>> ListPlansAsync(Guid tenantId, CancellationToken ct = default)
    {
        try
        {
            var client = httpClientFactory.CreateClient("GatewayInternal");
            var rows = await client.GetFromJsonAsync<List<SiloPlanInfo>>(
                $"/api/internal/priority/tenants/{tenantId}/plans", JsonOpts, ct);
            return rows ?? [];
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            logger?.LogWarning(ex, "Silo plan list transport error");
            return [];
        }
    }

    public async Task<SiloPlanResult> CreatePlanAsync(Guid tenantId, SiloPlanUpsert plan, CancellationToken ct = default)
    {
        try
        {
            var client = httpClientFactory.CreateClient("GatewayInternal");
            var resp = await client.PostAsJsonAsync($"/api/internal/priority/tenants/{tenantId}/plans",
                plan, JsonOpts, ct);
            return await MapAsync(resp, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            logger?.LogWarning(ex, "Silo plan create transport error");
            return new SiloPlanResult(false, "unavailable", null);
        }
    }

    public async Task<SiloPlanResult> UpdatePlanAsync(Guid tenantId, string code, SiloPlanUpsert plan, CancellationToken ct = default)
    {
        try
        {
            var client = httpClientFactory.CreateClient("GatewayInternal");
            var resp = await client.PutAsJsonAsync($"/api/internal/priority/tenants/{tenantId}/plans/{code}",
                plan, JsonOpts, ct);
            return await MapAsync(resp, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            logger?.LogWarning(ex, "Silo plan update transport error");
            return new SiloPlanResult(false, "unavailable", null);
        }
    }

    public async Task<SiloPlanResult> DeactivatePlanAsync(Guid tenantId, string code, CancellationToken ct = default)
    {
        try
        {
            var client = httpClientFactory.CreateClient("GatewayInternal");
            var resp = await client.PostAsync($"/api/internal/priority/tenants/{tenantId}/plans/{code}/deactivate",
                content: null, ct);
            return await MapAsync(resp, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            logger?.LogWarning(ex, "Silo plan deactivate transport error");
            return new SiloPlanResult(false, "unavailable", null);
        }
    }

    /// <summary>PR7F: aggregate report — sold/burned tại tenant. Transport error → zeros
    /// (report read-only, không ảnh hưởng money path).</summary>
    public async Task<SiloReportInfo> GetReportAsync(Guid tenantId, CancellationToken ct = default)
    {
        try
        {
            var client = httpClientFactory.CreateClient("GatewayInternal");
            var report = await client.GetFromJsonAsync<SiloReportInfo>(
                $"/api/internal/priority/tenants/{tenantId}/report", JsonOpts, ct);
            return report ?? new SiloReportInfo(0m, 0m, 0);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            logger?.LogWarning(ex, "Silo report transport error");
            return new SiloReportInfo(0m, 0m, 0);
        }
    }

    private static async Task<SiloPlanResult> MapAsync(HttpResponseMessage resp, CancellationToken ct)
    {
        var body = await resp.Content.ReadAsStringAsync(ct);
        if (!resp.IsSuccessStatusCode)
        {
            string? err = null;
            try
            {
                using var doc = JsonDocument.Parse(body);
                err = doc.RootElement.TryGetProperty("error", out var e) ? e.GetString() : null;
            }
            catch { /* non-json error body */ }
            return new SiloPlanResult(false, err ?? $"http_{(int)resp.StatusCode}", null);
        }
        var plan = JsonSerializer.Deserialize<SiloPlanInfo>(body, JsonOpts);
        return new SiloPlanResult(true, null, plan);
    }
}
