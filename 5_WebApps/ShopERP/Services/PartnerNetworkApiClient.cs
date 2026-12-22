using Microsoft.AspNetCore.Components.Authorization;
using VanAn.CoreHub.Services;

namespace VanAn.ShopERP.Services
{
    public interface IPartnerNetworkApiClient
    {
        Task<List<PartnerNetworkListItem>> ListNetworksAsync(bool includeArchived = false, CancellationToken ct = default);
        Task<PartnerNetworkDetailItem?> GetNetworkAsync(Guid id, CancellationToken ct = default);
        Task<Guid> CreateNetworkAsync(CreatePartnerNetworkApiRequest request, CancellationToken ct = default);
        Task ActivateNetworkAsync(Guid id, CancellationToken ct = default);
        Task SuspendNetworkAsync(Guid id, string reason, CancellationToken ct = default);
        Task ArchiveNetworkAsync(Guid id, string reason, CancellationToken ct = default);
        Task AssignManagingHtxAsync(Guid id, Guid? htxTenantId, CancellationToken ct = default);
        Task<AddPartnerNetworkTenantApiResult> AddTenantAsync(Guid id, Guid tenantId, string role, CancellationToken ct = default);
        Task ApproveTenantAsync(Guid id, Guid tenantId, CancellationToken ct = default);
        Task SuspendTenantAsync(Guid id, Guid tenantId, string reason, CancellationToken ct = default);
        Task RemoveTenantAsync(Guid id, Guid tenantId, string reason, CancellationToken ct = default);
        Task UpdateTrustPolicyAsync(Guid id, Guid tenantId, UpdateTrustPolicyApiRequest request, CancellationToken ct = default);
    }

    /// <summary>
    /// PR5B: ShopERP SystemAdmin client for Gateway /api/v1/admin/partner-networks/* endpoints.
    /// </summary>
    public sealed class PartnerNetworkApiClient : GatewayAdminApiClientBase, IPartnerNetworkApiClient
    {
        public PartnerNetworkApiClient(
            IHttpClientFactory httpClientFactory,
            IConfiguration configuration,
            IJwtTokenService jwtTokenService,
            AuthenticationStateProvider authStateProvider,
            ILogger<PartnerNetworkApiClient> logger)
            : base(httpClientFactory, configuration, jwtTokenService, authStateProvider, logger) { }

        public async Task<List<PartnerNetworkListItem>> ListNetworksAsync(bool includeArchived = false, CancellationToken ct = default)
        {
            var req = await CreateRequestAsync(HttpMethod.Get, $"api/v1/admin/partner-networks?includeArchived={includeArchived.ToString().ToLowerInvariant()}");
            var wrapper = await SendAndReadAsync<PartnerNetworkListResponse>(HttpClient, req, ct);
            return wrapper?.Items ?? new();
        }

        public async Task<PartnerNetworkDetailItem?> GetNetworkAsync(Guid id, CancellationToken ct = default)
        {
            var req = await CreateRequestAsync(HttpMethod.Get, $"api/v1/admin/partner-networks/{id}");
            return await SendAndReadAsync<PartnerNetworkDetailItem>(HttpClient, req, ct);
        }

        public async Task<Guid> CreateNetworkAsync(CreatePartnerNetworkApiRequest request, CancellationToken ct = default)
        {
            var req = await CreateRequestAsync(HttpMethod.Post, "api/v1/admin/partner-networks", request);
            var created = await SendAndReadAsync<CreatedIdResponse>(HttpClient, req, ct);
            return created?.Id ?? Guid.Empty;
        }

        public async Task ActivateNetworkAsync(Guid id, CancellationToken ct = default)
        {
            var req = await CreateRequestAsync(HttpMethod.Post, $"api/v1/admin/partner-networks/{id}/activate");
            var resp = await HttpClient.SendAsync(req, ct);
            resp.EnsureSuccessStatusCode();
        }

        public async Task SuspendNetworkAsync(Guid id, string reason, CancellationToken ct = default)
        {
            var req = await CreateRequestAsync(HttpMethod.Post, $"api/v1/admin/partner-networks/{id}/suspend", new { reason });
            var resp = await HttpClient.SendAsync(req, ct);
            resp.EnsureSuccessStatusCode();
        }

        public async Task ArchiveNetworkAsync(Guid id, string reason, CancellationToken ct = default)
        {
            var req = await CreateRequestAsync(HttpMethod.Post, $"api/v1/admin/partner-networks/{id}/archive", new { reason });
            var resp = await HttpClient.SendAsync(req, ct);
            resp.EnsureSuccessStatusCode();
        }

        public async Task AssignManagingHtxAsync(Guid id, Guid? htxTenantId, CancellationToken ct = default)
        {
            var req = await CreateRequestAsync(HttpMethod.Post, $"api/v1/admin/partner-networks/{id}/managing-htx", new { htxTenantId });
            var resp = await HttpClient.SendAsync(req, ct);
            resp.EnsureSuccessStatusCode();
        }

        public async Task<AddPartnerNetworkTenantApiResult> AddTenantAsync(Guid id, Guid tenantId, string role, CancellationToken ct = default)
        {
            var req = await CreateRequestAsync(HttpMethod.Post, $"api/v1/admin/partner-networks/{id}/tenants", new { tenantId, role });
            return await SendAndReadAsync<AddPartnerNetworkTenantApiResult>(HttpClient, req, ct)
                   ?? new AddPartnerNetworkTenantApiResult { NetworkId = id, TenantId = tenantId, Role = role };
        }

        public async Task ApproveTenantAsync(Guid id, Guid tenantId, CancellationToken ct = default)
        {
            var req = await CreateRequestAsync(HttpMethod.Post, $"api/v1/admin/partner-networks/{id}/tenants/{tenantId}/approve");
            var resp = await HttpClient.SendAsync(req, ct);
            resp.EnsureSuccessStatusCode();
        }

        public async Task SuspendTenantAsync(Guid id, Guid tenantId, string reason, CancellationToken ct = default)
        {
            var req = await CreateRequestAsync(HttpMethod.Post, $"api/v1/admin/partner-networks/{id}/tenants/{tenantId}/suspend", new { reason });
            var resp = await HttpClient.SendAsync(req, ct);
            resp.EnsureSuccessStatusCode();
        }

        public async Task RemoveTenantAsync(Guid id, Guid tenantId, string reason, CancellationToken ct = default)
        {
            var req = await CreateRequestAsync(HttpMethod.Post, $"api/v1/admin/partner-networks/{id}/tenants/{tenantId}/remove", new { reason });
            var resp = await HttpClient.SendAsync(req, ct);
            resp.EnsureSuccessStatusCode();
        }

        public async Task UpdateTrustPolicyAsync(Guid id, Guid tenantId, UpdateTrustPolicyApiRequest request, CancellationToken ct = default)
        {
            var req = await CreateRequestAsync(HttpMethod.Put, $"api/v1/admin/partner-networks/{id}/tenants/{tenantId}/trust-policy", request);
            var resp = await HttpClient.SendAsync(req, ct);
            resp.EnsureSuccessStatusCode();
        }

        private sealed class PartnerNetworkListResponse
        {
            public List<PartnerNetworkListItem> Items { get; set; } = new();
        }

        private sealed class CreatedIdResponse
        {
            public Guid Id { get; set; }
        }
    }

    public sealed class PartnerNetworkListItem
    {
        public Guid Id { get; set; }
        public string Code { get; set; } = string.Empty;
        public string DisplayName { get; set; } = string.Empty;
        public string RegionCode { get; set; } = string.Empty;
        public string RegionName { get; set; } = string.Empty;
        public Guid? ManagingHtxTenantId { get; set; }
        public string Status { get; set; } = "Draft";
        public string? StatusReason { get; set; }
        public int ActiveTenantCount { get; set; }
        public DateTime CreatedAt { get; set; }
    }

    public sealed class PartnerNetworkDetailItem
    {
        public Guid Id { get; set; }
        public string Code { get; set; } = string.Empty;
        public string DisplayName { get; set; } = string.Empty;
        public string RegionCode { get; set; } = string.Empty;
        public string RegionName { get; set; } = string.Empty;
        public Guid? ManagingHtxTenantId { get; set; }
        public string Status { get; set; } = "Draft";
        public string? StatusReason { get; set; }
        public List<PartnerNetworkTenantItem> Tenants { get; set; } = new();
    }

    public sealed class PartnerNetworkTenantItem
    {
        public Guid Id { get; set; }
        public Guid NetworkId { get; set; }
        public Guid TenantIdValue { get; set; }
        public string? TenantName { get; set; }
        public string Role { get; set; } = "Member";
        public string Status { get; set; } = "PendingApproval";
        public bool TrustPlatformCredentials { get; set; } = true;
        public bool TrustHtxMemberCredentials { get; set; }
        public bool TrustBusinessLicenseCredentials { get; set; } = true;
        public DateTime JoinedAt { get; set; }
        public DateTime? ApprovedAt { get; set; }
        public DateTime? RemovedAt { get; set; }
        public string? StatusReason { get; set; }
    }

    public sealed class CreatePartnerNetworkApiRequest
    {
        public string Code { get; set; } = string.Empty;
        public string DisplayName { get; set; } = string.Empty;
        public string RegionCode { get; set; } = string.Empty;
        public string RegionName { get; set; } = string.Empty;
        public Guid? ManagingHtxTenantId { get; set; }
    }

    public sealed class UpdateTrustPolicyApiRequest
    {
        public bool TrustPlatformCredentials { get; set; } = true;
        public bool TrustHtxMemberCredentials { get; set; }
        public bool TrustBusinessLicenseCredentials { get; set; } = true;
    }

    public sealed class AddPartnerNetworkTenantApiResult
    {
        public Guid Id { get; set; }
        public Guid NetworkId { get; set; }
        public Guid TenantId { get; set; }
        public string Role { get; set; } = "Member";
        public string Status { get; set; } = "PendingApproval";
        public bool Created { get; set; }
        public bool Reused { get; set; }
    }
}
