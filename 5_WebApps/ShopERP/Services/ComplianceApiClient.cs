using Microsoft.AspNetCore.Components.Authorization;
using VanAn.CoreHub.Services;

namespace VanAn.ShopERP.Services
{
    /// <summary>
    /// A2 (2026-12-08): ShopERP client cho Gateway compliance admin APIs
    /// (/api/admin/compliance/invoice-obligations). SystemAdmin Bearer JWT.
    /// </summary>
    public sealed class ComplianceApiClient : GatewayAdminApiClientBase
    {
        public ComplianceApiClient(
            IHttpClientFactory httpClientFactory,
            IConfiguration configuration,
            IJwtTokenService jwtTokenService,
            AuthenticationStateProvider authStateProvider,
            ILogger<ComplianceApiClient> logger)
            : base(httpClientFactory, configuration, jwtTokenService, authStateProvider, logger) { }

        public async Task<ObligationChecklistDto> GetChecklistAsync(
            Guid tenantId, DateTime from, DateTime to, CancellationToken ct = default)
        {
            var uri = $"api/admin/compliance/invoice-obligations?tenantId={tenantId}&from={from:O}&to={to:O}";
            var req = await CreateRequestAsync(HttpMethod.Get, uri);
            return await SendAndReadAsync<ObligationChecklistDto>(HttpClient, req, ct) ?? new();
        }
    }

    public class ObligationChecklistDto
    {
        public ObligationSummaryDto Summary { get; set; } = new();
        public List<ObligationItemDto> Items { get; set; } = new();
    }

    public class ObligationSummaryDto
    {
        public int Total { get; set; }
        public int Missing { get; set; }
        public int Present { get; set; }
        public int Unknown { get; set; }
        public int NotRequired { get; set; }
    }

    public class ObligationItemDto
    {
        public int Flow { get; set; }
        public int DocKind { get; set; }
        public int Status { get; set; }
        public Guid SourceId { get; set; }
        public string SourceLabel { get; set; } = "";
        public string LegalRef { get; set; } = "";
        public decimal? Amount { get; set; }
    }
}
