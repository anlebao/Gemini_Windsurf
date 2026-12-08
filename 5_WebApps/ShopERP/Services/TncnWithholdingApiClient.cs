using Microsoft.AspNetCore.Components.Authorization;
using VanAn.CoreHub.Services;

namespace VanAn.ShopERP.Services
{
    /// <summary>
    /// A1 TNCN (2026-12-08): ShopERP client cho Gateway TNCN withholding admin APIs.
    /// Calls /api/admin/tncn-withholding/* với SystemAdmin Bearer JWT.
    /// </summary>
    public sealed class TncnWithholdingApiClient : GatewayAdminApiClientBase
    {
        public TncnWithholdingApiClient(
            IHttpClientFactory httpClientFactory,
            IConfiguration configuration,
            IJwtTokenService jwtTokenService,
            AuthenticationStateProvider authStateProvider,
            ILogger<TncnWithholdingApiClient> logger)
            : base(httpClientFactory, configuration, jwtTokenService, authStateProvider, logger) { }

        public async Task<TncnReportDto> GetReportAsync(Guid tenantId, DateTime from, DateTime to, Guid? payeeId = null, CancellationToken ct = default)
        {
            var uri = $"api/admin/tncn-withholding/report?tenantId={tenantId}&from={from:O}&to={to:O}"
                + (payeeId.HasValue ? $"&payeeId={payeeId.Value}" : string.Empty);
            var req = await CreateRequestAsync(HttpMethod.Get, uri);
            return await SendAndReadAsync<TncnReportDto>(HttpClient, req, ct) ?? new();
        }

        public async Task<TncnConfigDto> GetConfigAsync(Guid tenantId, CancellationToken ct = default)
        {
            var req = await CreateRequestAsync(HttpMethod.Get, $"api/admin/tncn-withholding/config?tenantId={tenantId}");
            return await SendAndReadAsync<TncnConfigDto>(HttpClient, req, ct) ?? new();
        }

        public async Task SaveConfigAsync(Guid tenantId, TncnConfigDto config, CancellationToken ct = default)
        {
            var req = await CreateRequestAsync(HttpMethod.Put, "api/admin/tncn-withholding/config", new
            {
                TenantId = tenantId,
                Enabled = config.Enabled,
                Rate = config.Rate,
                Threshold = config.Threshold
            });
            _ = await SendAndReadAsync<object>(HttpClient, req, ct);
        }
    }

    public class TncnReportDto
    {
        public List<TncnItemDto> Items { get; set; } = new();
        public decimal TotalGross { get; set; }
        public decimal TotalWithheld { get; set; }
        public decimal TotalNet { get; set; }
    }

    public class TncnItemDto
    {
        public Guid Id { get; set; }
        public Guid WithdrawalRequestId { get; set; }
        public Guid PayeeCustomerId { get; set; }
        public string? PayeeName { get; set; }
        public decimal GrossAmount { get; set; }
        public decimal WithheldAmount { get; set; }
        public decimal NetAmount { get; set; }
        public decimal Rate { get; set; }
        public DateTime CreatedAt { get; set; }
    }

    public class TncnConfigDto
    {
        public bool Enabled { get; set; }
        public decimal Rate { get; set; } = 0.10m;
        public decimal Threshold { get; set; } = 2_000_000m;
    }
}
