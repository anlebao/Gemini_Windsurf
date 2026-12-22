using Microsoft.AspNetCore.Components.Authorization;
using VanAn.CoreHub.Services;
using VanAn.CoreHub.Services.Credentials;

namespace VanAn.ShopERP.Services;

public interface ICredentialIssuerApiClient
{
    Task<List<CredentialIssuerDto>> ListIssuersAsync(string? status = null, CancellationToken ct = default);
    Task ActivateIssuerAsync(Guid id, string? note = null, CancellationToken ct = default);
    Task SuspendIssuerAsync(Guid id, string reason, CancellationToken ct = default);
    Task RevokeIssuerAsync(Guid id, string reason, CancellationToken ct = default);
}

/// <summary>
/// PR5C (G4): ShopERP SystemAdmin client for Gateway /api/v1/admin/credential-issuers/* endpoints.
/// </summary>
public sealed class CredentialIssuerApiClient : GatewayAdminApiClientBase, ICredentialIssuerApiClient
{
    public CredentialIssuerApiClient(
        IHttpClientFactory httpClientFactory,
        IConfiguration configuration,
        IJwtTokenService jwtTokenService,
        AuthenticationStateProvider authStateProvider,
        ILogger<CredentialIssuerApiClient> logger)
        : base(httpClientFactory, configuration, jwtTokenService, authStateProvider, logger) { }

    public async Task<List<CredentialIssuerDto>> ListIssuersAsync(string? status = null, CancellationToken ct = default)
    {
        var url = string.IsNullOrWhiteSpace(status)
            ? "api/v1/admin/credential-issuers"
            : $"api/v1/admin/credential-issuers?status={Uri.EscapeDataString(status.Trim())}";
        var req = await CreateRequestAsync(HttpMethod.Get, url);
        var wrapper = await SendAndReadAsync<CredentialIssuerListResponse>(HttpClient, req, ct);
        return wrapper?.Items ?? new();
    }

    public async Task ActivateIssuerAsync(Guid id, string? note = null, CancellationToken ct = default)
    {
        var req = await CreateRequestAsync(HttpMethod.Post, $"api/v1/admin/credential-issuers/{id}/activate", new { note });
        var resp = await HttpClient.SendAsync(req, ct);
        if (!resp.IsSuccessStatusCode)
        {
            var body = await resp.Content.ReadAsStringAsync(ct);
            throw new InvalidOperationException($"Activate issuer failed ({(int)resp.StatusCode}): {body}");
        }
    }

    public async Task SuspendIssuerAsync(Guid id, string reason, CancellationToken ct = default)
    {
        var req = await CreateRequestAsync(HttpMethod.Post, $"api/v1/admin/credential-issuers/{id}/suspend", new { reason });
        var resp = await HttpClient.SendAsync(req, ct);
        if (!resp.IsSuccessStatusCode)
        {
            var body = await resp.Content.ReadAsStringAsync(ct);
            throw new InvalidOperationException($"Suspend issuer failed ({(int)resp.StatusCode}): {body}");
        }
    }

    public async Task RevokeIssuerAsync(Guid id, string reason, CancellationToken ct = default)
    {
        var req = await CreateRequestAsync(HttpMethod.Post, $"api/v1/admin/credential-issuers/{id}/revoke", new { reason });
        var resp = await HttpClient.SendAsync(req, ct);
        if (!resp.IsSuccessStatusCode)
        {
            var body = await resp.Content.ReadAsStringAsync(ct);
            throw new InvalidOperationException($"Revoke issuer failed ({(int)resp.StatusCode}): {body}");
        }
    }

    private sealed class CredentialIssuerListResponse
    {
        public List<CredentialIssuerDto> Items { get; set; } = new();
    }
}
