using Microsoft.AspNetCore.Components.Authorization;
using VanAn.CoreHub.Services;
using VanAn.Shared.DTOs;

namespace VanAn.ShopERP.Services
{
    /// <summary>
    /// LIVESTREAM GOVERNANCE (2026-12, admin-grant-only — legal gate): SystemAdmin client
    /// cho Gateway /api/admin/livestreams (live monitor + force-end + per-tenant grant).
    /// Mints SystemAdmin JWT cho user hiện tại (pattern GatewayAdminApiClientBase).
    /// </summary>
    public sealed class LivestreamAdminApiClient : GatewayAdminApiClientBase
    {
        public LivestreamAdminApiClient(
            IHttpClientFactory httpClientFactory,
            IConfiguration configuration,
            IJwtTokenService jwtTokenService,
            AuthenticationStateProvider authStateProvider,
            ILogger<LivestreamAdminApiClient> logger)
            : base(httpClientFactory, configuration, jwtTokenService, authStateProvider, logger)
        {
        }

        /// <summary>GET /api/admin/livestreams/live — mọi phiên đang Live toàn hệ thống.</summary>
        public async Task<List<LivestreamAdminItem>> GetLiveAsync(CancellationToken ct = default)
        {
            using HttpRequestMessage request = await CreateRequestAsync(HttpMethod.Get, "api/admin/livestreams/live");
            return await SendAndReadAsync<List<LivestreamAdminItem>>(HttpClient, request, ct) ?? new List<LivestreamAdminItem>();
        }

        /// <summary>GET /api/admin/livestreams/grants — grant map per-tenant.</summary>
        public async Task<List<LivestreamGrantItem>> GetGrantsAsync(CancellationToken ct = default)
        {
            using HttpRequestMessage request = await CreateRequestAsync(HttpMethod.Get, "api/admin/livestreams/grants");
            return await SendAndReadAsync<List<LivestreamGrantItem>>(HttpClient, request, ct) ?? new List<LivestreamGrantItem>();
        }

        /// <summary>PUT /api/admin/livestreams/grants/{tenantId} — cấp/thu Livestream_Enabled.</summary>
        public async Task SetGrantAsync(Guid tenantId, bool enabled, CancellationToken ct = default)
        {
            using HttpRequestMessage request = await CreateRequestAsync(HttpMethod.Put,
                $"api/admin/livestreams/grants/{tenantId}", new { Enabled = enabled });
            await SendAndReadAsync<object>(HttpClient, request, ct);
        }

        /// <summary>POST /api/admin/livestreams/{id}/force-end — cắt stream vi phạm ngay.</summary>
        public async Task ForceEndAsync(Guid streamId, CancellationToken ct = default)
        {
            using HttpRequestMessage request = await CreateRequestAsync(HttpMethod.Post,
                $"api/admin/livestreams/{streamId}/force-end");
            await SendAndReadAsync<object>(HttpClient, request, ct);
        }
    }
}
