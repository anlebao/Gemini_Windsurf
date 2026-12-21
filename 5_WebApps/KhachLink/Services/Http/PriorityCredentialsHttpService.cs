using System.Net.Http.Json;
using System.Text.Json;

namespace VanAn.KhachLink.Services.Http;

public sealed record CustomerCredentialCardModel(
    Guid Id,
    string CredentialType,
    string Status,
    Guid IssuerId,
    string IssuerDisplayName,
    string IssuerTrustLevel,
    DateTime IssuedAt,
    DateTime? ExpiresAt,
    DateTime? RevokedAt,
    string? RevokedReason);

public sealed record CreatePresentationResponseModel(
    Guid PresentationId,
    string RawCode,
    DateTime ExpiresAt);

public sealed record CreateSharingResponseModel(
    Guid GrantId,
    string DataCategory,
    Guid TargetTenantId,
    DateTime? ExpiresAt);

/// <summary>
/// PR5A — KhachLink HTTP client for Gateway customer credential & presentation endpoints.
/// Sends X-Customer-Token; raw presentation code is returned once and never cached or refetched.
/// </summary>
public class PriorityCredentialsHttpService(
    IHttpClientFactory httpClientFactory,
    ILogger<PriorityCredentialsHttpService> logger)
{
    private readonly HttpClient _httpClient = httpClientFactory.CreateClient("gateway");
    private readonly ILogger<PriorityCredentialsHttpService> _logger = logger;

    private static readonly JsonSerializerOptions JsonOpts = new() { PropertyNameCaseInsensitive = true };

    public async Task<List<CustomerCredentialCardModel>?> GetMyCredentialsAsync(string token, CancellationToken ct = default)
    {
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, "/api/v1/credentials/my");
            req.Headers.Add("X-Customer-Token", token);
            using var resp = await _httpClient.SendAsync(req, ct);
            if (!resp.IsSuccessStatusCode) return null;

            using var doc = await JsonDocument.ParseAsync(await resp.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
            if (doc.RootElement.TryGetProperty("items", out var items))
            {
                return JsonSerializer.Deserialize<List<CustomerCredentialCardModel>>(items.GetRawText(), JsonOpts) ?? [];
            }
            return [];
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to load customer credentials");
            return null;
        }
    }

    public async Task<CreatePresentationResponseModel> CreatePresentationAsync(
        string token,
        Guid targetTenantId,
        IReadOnlyList<Guid> credentialIds,
        string consentNoticeVersion = "v1",
        CancellationToken ct = default)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, "/api/v1/credentials/presentations")
        {
            Content = JsonContent.Create(new
            {
                targetTenantId,
                credentialIds,
                consentNoticeVersion
            })
        };
        req.Headers.Add("X-Customer-Token", token);
        using var resp = await _httpClient.SendAsync(req, ct);
        if (!resp.IsSuccessStatusCode)
        {
            var body = await resp.Content.ReadAsStringAsync(ct);
            throw new InvalidOperationException(string.IsNullOrWhiteSpace(body)
                ? $"Không thể tạo mã trình xuất (HTTP {(int)resp.StatusCode})."
                : body);
        }

        var result = await resp.Content.ReadFromJsonAsync<CreatePresentationResponseModel>(JsonOpts, ct);
        return result ?? throw new InvalidOperationException("Phản hồi tạo mã trình xuất không hợp lệ.");
    }

    public async Task RevokePresentationAsync(string token, Guid presentationId, CancellationToken ct = default)
    {
        using var req = new HttpRequestMessage(HttpMethod.Delete, $"/api/v1/credentials/presentations/{presentationId}");
        req.Headers.Add("X-Customer-Token", token);
        using var resp = await _httpClient.SendAsync(req, ct);
        if (!resp.IsSuccessStatusCode)
            throw new InvalidOperationException($"Không thể thu hồi mã trình xuất (HTTP {(int)resp.StatusCode}).");
    }

    public async Task<CreateSharingResponseModel> CreatePersistentSharingAsync(
        string token,
        Guid credentialId,
        Guid tenantId,
        DateTime? expiresAt = null,
        CancellationToken ct = default)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/credentials/{credentialId}/sharing")
        {
            Content = JsonContent.Create(new { tenantId, expiresAt, consentNoticeVersion = "v1" })
        };
        req.Headers.Add("X-Customer-Token", token);
        using var resp = await _httpClient.SendAsync(req, ct);
        if (!resp.IsSuccessStatusCode)
            throw new InvalidOperationException($"Không thể tạo chia sẻ chứng nhận (HTTP {(int)resp.StatusCode}).");

        var result = await resp.Content.ReadFromJsonAsync<CreateSharingResponseModel>(JsonOpts, ct);
        return result ?? throw new InvalidOperationException("Phản hồi chia sẻ chứng nhận không hợp lệ.");
    }
}
