using System.Net.Http.Json;
using Microsoft.AspNetCore.Components.Authorization;
using VanAn.CoreHub.Services;
using VanAn.Shared.DTOs;

namespace VanAn.ShopERP.Services;

/// <summary>
/// LIVESTREAM (SRS G1): seller control-plane qua Gateway /api/livestreams —
/// tạo phiên (key 1 lần), end, rotate key, pin ≤5 món, lịch sử.
/// Tenant JWT qua GatewayAdminApiClientBase (RequireTenantAccess).
/// </summary>
public interface ILivestreamApiClient
{
    Task<ApiResponse<CreateLivestreamResponse>> CreateAsync(string? title, CancellationToken ct = default);
    Task<ApiResponse<List<LivestreamHistoryItem>>> GetHistoryAsync(int take = 20, CancellationToken ct = default);
    Task<ApiResponse<bool>> EndAsync(Guid streamId, CancellationToken ct = default);
    Task<ApiResponse<RotateKeyResult>> RotateKeyAsync(Guid streamId, CancellationToken ct = default);
    Task<ApiResponse<bool>> UpdatePinnedItemsAsync(Guid streamId, List<LivestreamPinnedItem> items, CancellationToken ct = default);
    Task<ApiResponse<LivestreamPublicDto>> GetPublicAsync(Guid streamId, CancellationToken ct = default);
}

public record RotateKeyResult(string Key, string PublishUrl);

public sealed class LivestreamApiClient : GatewayAdminApiClientBase, ILivestreamApiClient
{
    private const string Base = "api/livestreams";
    private readonly ILogger<LivestreamApiClient> _logger;

    public LivestreamApiClient(
        IHttpClientFactory httpClientFactory,
        IConfiguration configuration,
        IJwtTokenService jwtTokenService,
        AuthenticationStateProvider authStateProvider,
        ILogger<LivestreamApiClient> logger)
        : base(httpClientFactory, configuration, jwtTokenService, authStateProvider, logger)
    {
        _logger = logger;
    }

    public Task<ApiResponse<CreateLivestreamResponse>> CreateAsync(string? title, CancellationToken ct = default)
        => SendAsync<CreateLivestreamResponse>(HttpMethod.Post, Base, new CreateLivestreamRequest(title), ct);

    public Task<ApiResponse<List<LivestreamHistoryItem>>> GetHistoryAsync(int take = 20, CancellationToken ct = default)
        => SendAsync<List<LivestreamHistoryItem>>(HttpMethod.Get, $"{Base}?take={take}", null, ct);

    public Task<ApiResponse<bool>> EndAsync(Guid streamId, CancellationToken ct = default)
        => SendAsync<bool>(HttpMethod.Post, $"{Base}/{streamId}/end", null, ct);

    public async Task<ApiResponse<RotateKeyResult>> RotateKeyAsync(Guid streamId, CancellationToken ct = default)
    {
        var resp = await SendAsync<RotateKeyResult>(HttpMethod.Post, $"{Base}/{streamId}/revoke-key", null, ct);
        return resp;
    }

    public Task<ApiResponse<bool>> UpdatePinnedItemsAsync(Guid streamId, List<LivestreamPinnedItem> items, CancellationToken ct = default)
        => SendAsync<bool>(HttpMethod.Put, $"{Base}/{streamId}/pinned-items", new UpdatePinnedItemsRequest(items), ct);

    public Task<ApiResponse<LivestreamPublicDto>> GetPublicAsync(Guid streamId, CancellationToken ct = default)
        => SendAsync<LivestreamPublicDto>(HttpMethod.Get, $"{Base}/{streamId}", null, ct);

    private async Task<ApiResponse<T>> SendAsync<T>(HttpMethod method, string url, object? body, CancellationToken ct)
    {
        try
        {
            HttpRequestMessage request = await CreateRequestAsync(method, url, body, null);
            HttpResponseMessage response = await HttpClient.SendAsync(request, ct);
            if (response.IsSuccessStatusCode)
            {
                if (typeof(T) == typeof(bool) || response.StatusCode == System.Net.HttpStatusCode.NoContent)
                    return ApiResponse<T>.Success(default!);
                T? data = await response.Content.ReadFromJsonAsync<T>(GatewayJsonOptions, ct);
                return ApiResponse<T>.Success(data!);
            }
            var errBody = await response.Content.ReadAsStringAsync(ct);
            _logger.LogWarning("LivestreamApi {Method} {Url} → {Status}: {Body}", method, url, (int)response.StatusCode, errBody);
            return ApiResponse<T>.Failure($"Lỗi máy chủ ({(int)response.StatusCode}).");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "LivestreamApi {Method} {Url} failed", method, url);
            return ApiResponse<T>.Failure("Không kết nối được máy chủ livestream.");
        }
    }
}
