using System.Net.Http.Json;
using System.Text.Json;
using VanAn.KhachLink.Models;

namespace VanAn.KhachLink.Services.Http;

/// <summary>
/// PR1C — KhachLink client for the Gateway privacy dashboard endpoints
/// (/api/v1/priority/privacy/* + the consent/sharing reads the dashboard renders).
/// All calls send X-Customer-Token. Read paths fail open (return null → the caller
/// decides error-vs-hidden); write paths throw on non-success so the UI surfaces errors,
/// except PUT settings which returns <see cref="PrivacySettingsUpdateResult"/> (409 code).
/// </summary>
public class PriorityPrivacyHttpService(
    IHttpClientFactory httpClientFactory,
    ILogger<PriorityPrivacyHttpService> logger)
{
    private readonly HttpClient _httpClient = httpClientFactory.CreateClient("gateway");
    private readonly ILogger<PriorityPrivacyHttpService> _logger = logger;

    private static readonly JsonSerializerOptions _jsonOpts = new() { PropertyNameCaseInsensitive = true };

    // ── Reads (fail-open → null) ─────────────────────────────────────────────

    public Task<List<PrivacyConsentItemModel>?> GetConsentsAsync(string token, CancellationToken ct = default)
        => GetItemsAsync<PrivacyConsentItemModel>("/api/v1/priority/consents/me", token, ct);

    public Task<List<PrivacySharingGrantModel>?> GetSharingGrantsAsync(string token, CancellationToken ct = default)
        => GetItemsAsync<PrivacySharingGrantModel>("/api/v1/priority/sharing/me", token, ct);

    public async Task<PrivacySettingsModel?> GetSettingsAsync(string token, CancellationToken ct = default)
    {
        var resp = await SendAsync(HttpMethod.Get, "/api/v1/priority/privacy/settings", token, ct);
        if (resp is null || !resp.IsSuccessStatusCode) return null;
        return await ReadAsync<PrivacySettingsModel>(resp, ct);
    }

    public async Task<PrivacyAccessHistoryPageModel?> GetAccessHistoryAsync(string token, int page = 1, int pageSize = 10, CancellationToken ct = default)
    {
        var resp = await SendAsync(HttpMethod.Get,
            $"/api/v1/priority/privacy/access-history?page={page}&pageSize={pageSize}", token, ct);
        if (resp is null || !resp.IsSuccessStatusCode) return null;
        return await ReadAsync<PrivacyAccessHistoryPageModel>(resp, ct);
    }

    public Task<List<PrivacyRequestItemModel>?> GetRequestsAsync(string token, CancellationToken ct = default)
        => GetItemsAsync<PrivacyRequestItemModel>("/api/v1/priority/privacy/requests", token, ct);

    /// <summary>PV2 — GET /api/v1/priority/privacy/tenants (per-shop sharing matrix).</summary>
    public Task<List<PrivacyTenantMatrixItemModel>?> GetTenantMatrixAsync(string token, CancellationToken ct = default)
        => GetItemsAsync<PrivacyTenantMatrixItemModel>("/api/v1/priority/privacy/tenants", token, ct);

    /// <summary>Export JSON download — short alias route, returns payload + attachment filename.</summary>
    public async Task<(string Json, string FileName)?> GetExportAsync(string token, CancellationToken ct = default)
    {
        var resp = await SendAsync(HttpMethod.Get, "/api/v1/privacy/export", token, ct);
        if (resp is null || !resp.IsSuccessStatusCode) return null;
        var json = await resp.Content.ReadAsStringAsync(ct);
        var fileName = resp.Content.Headers.ContentDisposition?.FileName?.Trim('"')
            ?? $"vanan-privacy-export-{DateTime.UtcNow:yyyyMMddHHmmss}.json";
        return (json, fileName);
    }

    // ── Writes ───────────────────────────────────────────────────────────────

    /// <summary>POST /consents/revoke — revokes the current effective consent for a purpose.</summary>
    public async Task RevokeConsentAsync(string purpose, Guid? tenantScopeId, string token, CancellationToken ct = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/priority/consents/revoke");
        request.Headers.Add("X-Customer-Token", token);
        request.Content = JsonContent.Create(new
        {
            purpose,
            tenantScopeId,
            reason = "privacy-dashboard",
            idempotencyKey = Guid.NewGuid().ToString("N")
        });
        var resp = await _httpClient.SendAsync(request, ct);
        resp.EnsureSuccessStatusCode();
    }

    /// <summary>
    /// PV2 — POST /api/v1/priority/sharing/grants. Server-side EnsurePurposeConsentAsync
    /// (C6) auto-grants the matching consent purpose — client needs no separate consent call.
    /// </summary>
    public async Task<bool> CreateSharingGrantAsync(Guid tenantId, string category, string token, CancellationToken ct = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/priority/sharing/grants");
        request.Headers.Add("X-Customer-Token", token);
        request.Content = JsonContent.Create(new
        {
            tenantId,
            dataCategory = category,
            source = "KhachLinkProfile",
            idempotencyKey = Guid.NewGuid().ToString("N")
        });
        try
        {
            var resp = await _httpClient.SendAsync(request, ct);
            return resp.IsSuccessStatusCode;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Create sharing grant failed tenant={TenantId} category={Category}", tenantId, category);
            return false;
        }
    }

    /// <summary>PV2 — DELETE /api/v1/priority/sharing/grants/{id} (grant revoke; consent kept — D4).</summary>
    public async Task<bool> RevokeSharingGrantAsync(Guid grantId, string token, CancellationToken ct = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Delete, $"/api/v1/priority/sharing/grants/{grantId}");
        request.Headers.Add("X-Customer-Token", token);
        try
        {
            var resp = await _httpClient.SendAsync(request, ct);
            return resp.IsSuccessStatusCode || resp.StatusCode == System.Net.HttpStatusCode.NotFound;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Revoke sharing grant failed grant={GrantId}", grantId);
            return false;
        }
    }

    /// <summary>PUT /privacy/settings — full replace; 409 codes surface as ErrorCode ("minor_restricted").</summary>
    public async Task<PrivacySettingsUpdateResult> UpdateSettingsAsync(PrivacySettingsModel settings, string token, CancellationToken ct = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Put, "/api/v1/priority/privacy/settings");
        request.Headers.Add("X-Customer-Token", token);
        request.Content = JsonContent.Create(new
        {
            settings.HideBasicProfileFromTenants,
            settings.HideContactInfoFromTenants,
            settings.HidePreferencesFromTenants,
            settings.HideCredentialsFromTenants,
            settings.HideLoyaltySummaryFromTenants,
            settings.HidePresenceHistoryFromTenants
        });
        var resp = await _httpClient.SendAsync(request, ct);
        if (resp.IsSuccessStatusCode)
            return new PrivacySettingsUpdateResult(true);

        if (resp.StatusCode == System.Net.HttpStatusCode.Conflict)
        {
            var body = await resp.Content.ReadAsStringAsync(ct);
            var code = ExtractErrorCode(body) ?? "conflict";
            return new PrivacySettingsUpdateResult(false, code);
        }
        return new PrivacySettingsUpdateResult(false, $"http_{(int)resp.StatusCode}");
    }

    /// <summary>PR5C: POST /api/v1/priority/privacy/requests — submit Access/Erasure/Restriction request (72h SLA).</summary>
    public async Task<SubmitPrivacyRequestResult> SubmitRequestAsync(
        string type,
        string? customerNote,
        string token,
        CancellationToken ct = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/priority/privacy/requests");
        request.Headers.Add("X-Customer-Token", token);
        request.Content = JsonContent.Create(new
        {
            type,
            customerNote = string.IsNullOrWhiteSpace(customerNote) ? null : customerNote.Trim(),
            idempotencyKey = Guid.NewGuid().ToString("N")
        });
        var resp = await _httpClient.SendAsync(request, ct);
        if (resp.IsSuccessStatusCode)
        {
            var created = await ReadAsync<PrivacyRequestItemModel>(resp, ct);
            return new SubmitPrivacyRequestResult(true, created);
        }

        if (resp.StatusCode == System.Net.HttpStatusCode.Conflict)
        {
            var body = await resp.Content.ReadAsStringAsync(ct);
            var code = ExtractErrorCode(body) ?? "conflict";
            return new SubmitPrivacyRequestResult(false, null, code);
        }

        return new SubmitPrivacyRequestResult(false, null, $"http_{(int)resp.StatusCode}");
    }

    // ── Internals ────────────────────────────────────────────────────────────

    private async Task<List<T>?> GetItemsAsync<T>(string path, string token, CancellationToken ct)
    {
        var resp = await SendAsync(HttpMethod.Get, path, token, ct);
        if (resp is null || !resp.IsSuccessStatusCode) return null;
        var wrapper = await ReadAsync<ItemsWrapper<T>>(resp, ct);
        return wrapper?.Items;
    }

    private async Task<HttpResponseMessage?> SendAsync(HttpMethod method, string path, string token, CancellationToken ct)
    {
        try
        {
            using var request = new HttpRequestMessage(method, path);
            request.Headers.Add("X-Customer-Token", token);
            var resp = await _httpClient.SendAsync(request, ct);
            if (!resp.IsSuccessStatusCode)
                _logger.LogDebug("Privacy call {Path} returned {StatusCode}", path, (int)resp.StatusCode);
            return resp;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Privacy call {Path} failed", path);
            return null;
        }
    }

    private static async Task<T?> ReadAsync<T>(HttpResponseMessage resp, CancellationToken ct)
    {
        try { return await resp.Content.ReadFromJsonAsync<T>(_jsonOpts, ct); }
        catch { return default; }
    }

    private static string? ExtractErrorCode(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            return doc.RootElement.TryGetProperty("error", out var e) ? e.GetString() : null;
        }
        catch { return null; }
    }

    private sealed class ItemsWrapper<T>
    {
        public List<T>? Items { get; set; }
    }
}
