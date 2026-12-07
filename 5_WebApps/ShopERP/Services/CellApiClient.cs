using Microsoft.AspNetCore.Components.Authorization;
using VanAn.CoreHub.Services;

namespace VanAn.ShopERP.Services
{
    /// <summary>
    /// Edge-Cell S2-9 (2026-12-06): ShopERP client for the Gateway cell fleet admin API.
    /// Calls /api/v1/cells with SystemAdmin Bearer JWT.
    /// </summary>
    public sealed class CellApiClient : GatewayAdminApiClientBase
    {
        public CellApiClient(
            IHttpClientFactory httpClientFactory,
            IConfiguration configuration,
            IJwtTokenService jwtTokenService,
            AuthenticationStateProvider authStateProvider,
            ILogger<CellApiClient> logger)
            : base(httpClientFactory, configuration, jwtTokenService, authStateProvider, logger) { }

        public async Task<List<CellDto>> ListAsync(CancellationToken ct = default)
        {
            var req = await CreateRequestAsync(HttpMethod.Get, "api/v1/cells");
            return await SendAndReadAsync<List<CellDto>>(HttpClient, req, ct) ?? new();
        }

        public async Task<CellDto> RegisterAsync(RegisterCellRequest request, CancellationToken ct = default)
        {
            var req = await CreateRequestAsync(HttpMethod.Post, "api/v1/cells", request);
            return await SendAndReadAsync<CellDto>(HttpClient, req, ct)
                ?? throw new InvalidOperationException("Gateway returned an empty Cell response.");
        }

        public async Task ActivateAsync(Guid id, CancellationToken ct = default)
        {
            var req = await CreateRequestAsync(HttpMethod.Put, $"api/v1/cells/{id}/activate");
            HttpResponseMessage response = await HttpClient.SendAsync(req, ct);
            response.EnsureSuccessStatusCode();
        }

        public async Task DecommissionAsync(Guid id, CancellationToken ct = default)
        {
            var req = await CreateRequestAsync(HttpMethod.Put, $"api/v1/cells/{id}/decommission");
            HttpResponseMessage response = await HttpClient.SendAsync(req, ct);
            response.EnsureSuccessStatusCode();
        }

        public async Task<CellHealthResult?> HealthCheckAsync(Guid id, CancellationToken ct = default)
        {
            var req = await CreateRequestAsync(HttpMethod.Post, $"api/v1/cells/{id}/health-check");
            return await SendAndReadAsync<CellHealthResult>(HttpClient, req, ct);
        }

        /// <summary>PA-4: approve a pending announced device (code/siteId optional — server defaults).</summary>
        public async Task<CellDto> ApproveAsync(Guid id, string? code, string? siteId, CancellationToken ct = default)
        {
            var req = await CreateRequestAsync(HttpMethod.Post, $"api/v1/cells/{id}/approve",
                new { code, siteId });
            return await SendAndReadAsync<CellDto>(HttpClient, req, ct)
                ?? throw new InvalidOperationException("Gateway returned an empty Cell response.");
        }

        /// <summary>PA-4: reject a pending announced device (pending-cap hygiene).</summary>
        public async Task<CellDto> RejectAsync(Guid id, CancellationToken ct = default)
        {
            var req = await CreateRequestAsync(HttpMethod.Post, $"api/v1/cells/{id}/reject");
            return await SendAndReadAsync<CellDto>(HttpClient, req, ct)
                ?? throw new InvalidOperationException("Gateway returned an empty Cell response.");
        }
    }

    // DTOs mirror Gateway CellsController DTOs
    public sealed class RegisterCellRequest
    {
        public string Code { get; set; } = string.Empty;
        public string Type { get; set; } = "edge";
        public string? NatsLeafUrl { get; set; }
        public string? ApiBaseUrl { get; set; }
        public string? SiteId { get; set; }
        public string? IngressRelayRoute { get; set; }
    }

    public sealed class CellDto
    {
        public Guid Id { get; set; }
        public string Code { get; set; } = string.Empty;
        public string Type { get; set; } = "edge";
        public string Status { get; set; } = "Provisioning";
        public string? SiteId { get; set; }
        public string? NatsLeafUrl { get; set; }
        public string? ApiBaseUrl { get; set; }
        public string? IngressRelayRoute { get; set; }
        public string HealthStatus { get; set; } = "Unknown";
        public DateTime? LastHealthCheck { get; set; }
        public string ProvisionState { get; set; } = "Enrolled";
        public string? DeviceFingerprint { get; set; }
        public string? ImageVersion { get; set; }
        public DateTime? AnnouncedAt { get; set; }
        public List<string> BoundInstances { get; set; } = new();
        public List<CellTenantDto> BoundTenants { get; set; } = new();
        public DateTime CreatedAt { get; set; }
    }

    public sealed class CellTenantDto
    {
        public Guid TenantId { get; set; }
        public string Name { get; set; } = string.Empty;
        public Guid? ShopInstanceId { get; set; }
    }
}
