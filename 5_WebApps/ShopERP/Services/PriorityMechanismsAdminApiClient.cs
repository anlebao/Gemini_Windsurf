using Microsoft.AspNetCore.Components.Authorization;
using VanAn.CoreHub.Services;
using VanAn.Shared.Domain;

namespace VanAn.ShopERP.Services;

public interface IPriorityMechanismsAdminApiClient
{
    Task<IReadOnlyList<PriorityMechanismStateModel>> GetMechanismsAsync(CancellationToken ct = default);
    Task SetMechanismAsync(PriorityMechanism mechanism, bool enabled, CancellationToken ct = default);
    Task<IReadOnlyList<PriorityPlanModel>> GetPlansAsync(CancellationToken ct = default);
    Task<PriorityPlanModel> CreatePlanAsync(PriorityPlanUpsertModel plan, CancellationToken ct = default);
    Task<PriorityPlanModel> UpdatePlanAsync(string code, PriorityPlanUpsertModel plan, CancellationToken ct = default);
}

/// <summary>Client-side mirror của Gateway DTOs (enum serialize camelCase qua GatewayJsonOptions).</summary>
public sealed record PriorityMechanismStateModel(
    PriorityMechanism Mechanism,
    bool IsPlatformLevel,
    bool GlobalEnabled,
    bool GlobalIsDefault,
    bool? TenantEnabled,
    bool TenantDefault,
    bool EffectiveActive,
    DateTime? GlobalUpdatedAt,
    Guid? GlobalUpdatedBy);

public sealed record PriorityPlanModel(
    Guid Id, string Code, string NameVi, int DurationDays, decimal PriceVnd,
    bool AutoRenew, bool IsActive,
    Guid? TenantId = null, string? TenantName = null);

public sealed record PriorityPlanUpsertModel(
    string? Code, string? NameVi, int DurationDays, decimal PriceVnd, bool AutoRenew, bool? IsActive = null);

/// <summary>
/// PR6A (SRS v2.1 §6.1): ShopERP SystemAdmin client cho Gateway /api/admin/priority/* endpoints.
/// </summary>
public sealed class PriorityMechanismsAdminApiClient : GatewayAdminApiClientBase, IPriorityMechanismsAdminApiClient
{
    public PriorityMechanismsAdminApiClient(
        IHttpClientFactory httpClientFactory,
        IConfiguration configuration,
        IJwtTokenService jwtTokenService,
        AuthenticationStateProvider authStateProvider,
        ILogger<PriorityMechanismsAdminApiClient> logger)
        : base(httpClientFactory, configuration, jwtTokenService, authStateProvider, logger) { }

    public async Task<IReadOnlyList<PriorityMechanismStateModel>> GetMechanismsAsync(CancellationToken ct = default)
    {
        using var request = await CreateRequestAsync(HttpMethod.Get, "/api/admin/priority/mechanisms");
        var result = await SendAndReadAsync<List<PriorityMechanismStateModel>>(HttpClient, request, ct);
        return result ?? new List<PriorityMechanismStateModel>();
    }

    public async Task SetMechanismAsync(PriorityMechanism mechanism, bool enabled, CancellationToken ct = default)
    {
        using var request = await CreateRequestAsync(HttpMethod.Put,
            $"/api/admin/priority/mechanisms/{mechanism}", new { isEnabled = enabled });
        await SendAndReadAsync<System.Text.Json.JsonElement>(HttpClient, request, ct);
    }

    public async Task<IReadOnlyList<PriorityPlanModel>> GetPlansAsync(CancellationToken ct = default)
    {
        using var request = await CreateRequestAsync(HttpMethod.Get, "/api/admin/priority/plans");
        var result = await SendAndReadAsync<List<PriorityPlanModel>>(HttpClient, request, ct);
        return result ?? new List<PriorityPlanModel>();
    }

    public async Task<PriorityPlanModel> CreatePlanAsync(PriorityPlanUpsertModel plan, CancellationToken ct = default)
    {
        using var request = await CreateRequestAsync(HttpMethod.Post, "/api/admin/priority/plans", plan);
        var result = await SendAndReadAsync<PriorityPlanModel>(HttpClient, request, ct);
        return result ?? throw new InvalidOperationException("Create plan returned empty body");
    }

    public async Task<PriorityPlanModel> UpdatePlanAsync(string code, PriorityPlanUpsertModel plan, CancellationToken ct = default)
    {
        using var request = await CreateRequestAsync(HttpMethod.Put, $"/api/admin/priority/plans/{code}", plan);
        var result = await SendAndReadAsync<PriorityPlanModel>(HttpClient, request, ct);
        return result ?? throw new InvalidOperationException("Update plan returned empty body");
    }
}
