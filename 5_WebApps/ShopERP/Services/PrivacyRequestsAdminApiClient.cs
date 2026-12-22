using Microsoft.AspNetCore.Components.Authorization;
using VanAn.CoreHub.Services;
using VanAn.CoreHub.Services.Privacy;
using PrivacyRequestPagedResult = VanAn.CoreHub.Services.Privacy.PagedResult<VanAn.CoreHub.Services.Privacy.PrivacyRequestDto>;

namespace VanAn.ShopERP.Services;

public interface IPrivacyRequestsAdminApiClient
{
    Task<PrivacyRequestPagedResult> ListRequestsAsync(
        string? status = null,
        string? type = null,
        bool overdueOnly = false,
        int page = 1,
        int pageSize = 20,
        CancellationToken ct = default);

    Task<PrivacyRequestDto?> StartReviewAsync(Guid requestId, CancellationToken ct = default);

    Task<PrivacyRequestDto?> CompleteAsync(
        Guid requestId,
        string outcome,
        string? resolutionNotes = null,
        CancellationToken ct = default);

    Task<PrivacyRequestDto?> RejectAsync(Guid requestId, string reason, CancellationToken ct = default);
}

/// <summary>
/// PR5C (G5): ShopERP SystemAdmin client for Gateway /api/v1/admin/privacy-requests/* endpoints.
/// </summary>
public sealed class PrivacyRequestsAdminApiClient : GatewayAdminApiClientBase, IPrivacyRequestsAdminApiClient
{
    public PrivacyRequestsAdminApiClient(
        IHttpClientFactory httpClientFactory,
        IConfiguration configuration,
        IJwtTokenService jwtTokenService,
        AuthenticationStateProvider authStateProvider,
        ILogger<PrivacyRequestsAdminApiClient> logger)
        : base(httpClientFactory, configuration, jwtTokenService, authStateProvider, logger) { }

    public async Task<PrivacyRequestPagedResult> ListRequestsAsync(
        string? status = null,
        string? type = null,
        bool overdueOnly = false,
        int page = 1,
        int pageSize = 20,
        CancellationToken ct = default)
    {
        var qs = new List<string>
        {
            $"page={page}",
            $"pageSize={pageSize}"
        };
        if (!string.IsNullOrWhiteSpace(status))
            qs.Add($"status={Uri.EscapeDataString(status.Trim())}");
        if (!string.IsNullOrWhiteSpace(type))
            qs.Add($"type={Uri.EscapeDataString(type.Trim())}");
        if (overdueOnly)
            qs.Add("overdueOnly=true");

        var req = await CreateRequestAsync(HttpMethod.Get, $"api/v1/admin/privacy-requests?{string.Join('&', qs)}");
        var result = await SendAndReadAsync<PrivacyRequestPagedResult>(HttpClient, req, ct);
        return result ?? new PrivacyRequestPagedResult(Array.Empty<PrivacyRequestDto>(), page, pageSize, 0);
    }

    public async Task<PrivacyRequestDto?> StartReviewAsync(Guid requestId, CancellationToken ct = default)
    {
        var req = await CreateRequestAsync(HttpMethod.Post, $"api/v1/admin/privacy-requests/{requestId}/start-review");
        return await SendAndReadAsync<PrivacyRequestDto>(HttpClient, req, ct);
    }

    public async Task<PrivacyRequestDto?> CompleteAsync(
        Guid requestId,
        string outcome,
        string? resolutionNotes = null,
        CancellationToken ct = default)
    {
        var req = await CreateRequestAsync(
            HttpMethod.Post,
            $"api/v1/admin/privacy-requests/{requestId}/complete",
            new { outcome, resolutionNotes });
        return await SendAndReadAsync<PrivacyRequestDto>(HttpClient, req, ct);
    }

    public async Task<PrivacyRequestDto?> RejectAsync(Guid requestId, string reason, CancellationToken ct = default)
    {
        var req = await CreateRequestAsync(
            HttpMethod.Post,
            $"api/v1/admin/privacy-requests/{requestId}/reject",
            new { reason });
        return await SendAndReadAsync<PrivacyRequestDto>(HttpClient, req, ct);
    }
}
