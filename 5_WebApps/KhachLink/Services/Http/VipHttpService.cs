using System.Net.Http.Json;
using System.Text.Json;

namespace VanAn.KhachLink.Services.Http;

/// <summary>
/// PR2E (VanAn Priority VIP): customer VIP display client → ShopERP qua YARP
/// route "shoperp/api/..." (precedent ComboHttpService BC2). Endpoint trả rank
/// per-tenant; tenant chưa cấu hình / flag OFF → configured=false (ẩn section).
/// Fail-open: mọi lỗi → null (page không block).
/// </summary>
public sealed class VipHttpService(IHttpClientFactory httpClientFactory, ILogger<VipHttpService> logger)
{
    private static readonly JsonSerializerOptions JsonOpts = new() { PropertyNameCaseInsensitive = true };

    public async Task<VipMeDto?> GetVipAsync(Guid tenantId, string customerToken, CancellationToken ct = default)
    {
        if (tenantId == Guid.Empty || string.IsNullOrWhiteSpace(customerToken))
            return null;
        try
        {
            var http = httpClientFactory.CreateClient("gateway");
            var req = new HttpRequestMessage(HttpMethod.Get, $"shoperp/api/tenants/{tenantId}/vip/me");
            req.Headers.Add("X-Customer-Token", customerToken);
            var resp = await http.SendAsync(req, ct);
            if (!resp.IsSuccessStatusCode)
                return null;
            return await resp.Content.ReadFromJsonAsync<VipMeDto>(JsonOpts, ct);
        }
        catch (Exception ex)
        {
            logger.LogDebug(ex, "vip/me fetch failed for tenant {TenantId}", tenantId);
            return null;
        }
    }

    public sealed class VipMeDto
    {
        public Guid TenantId { get; set; }
        public Guid CustomerId { get; set; }
        public bool Configured { get; set; }
        public string? Rank { get; set; }
        public int Points { get; set; }
        public int? NextThresholdPoints { get; set; }
        public string? Benefits { get; set; }
        public DateTime? RankComputedAt { get; set; }
        public int? RankConfigVersion { get; set; }
    }
}
