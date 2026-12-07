using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Components.Authorization;
using VanAn.CoreHub.Services;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Aggregates.TenantAggregate;

namespace VanAn.ShopERP.Services
{
    /// <summary>
    /// ShopERP client for the Gateway Tenants admin API.
    /// Calls /api/v1/tenants with SystemAdmin Bearer JWT.
    /// Uses PostgreSQL (Gateway DB) — NOT ShopERP SQLite.
    /// </summary>
    public sealed class TenantApiClient : GatewayAdminApiClientBase
    {
        public TenantApiClient(
            IHttpClientFactory httpClientFactory,
            IConfiguration configuration,
            IJwtTokenService jwtTokenService,
            AuthenticationStateProvider authStateProvider,
            ILogger<TenantApiClient> logger)
            : base(httpClientFactory, configuration, jwtTokenService, authStateProvider, logger) { }

        public async Task<List<TenantApiDto>> ListAllAsync(CancellationToken ct = default)
        {
            var req = await CreateRequestAsync(HttpMethod.Get, "api/v1/tenants");
            return await SendAndReadAsync<List<TenantApiDto>>(HttpClient, req, ct) ?? new();
        }

        /// <summary>
        /// Admin đợt-2: server-side paged list — filter/paging chạy trên gateway PG.
        /// </summary>
        public async Task<TenantPageDto> ListPagedAsync(
            int page = 1, int pageSize = 25,
            string? search = null, string? businessType = null, string? status = null,
            string? posting = null, Guid? shopInstanceId = null,
            string? sort = null, string? sortDir = null,
            CancellationToken ct = default)
        {
            var qs = $"api/v1/tenants/paged?page={page}&pageSize={pageSize}";
            if (!string.IsNullOrWhiteSpace(search)) qs += $"&search={Uri.EscapeDataString(search)}";
            if (!string.IsNullOrWhiteSpace(businessType)) qs += $"&businessType={Uri.EscapeDataString(businessType)}";
            if (!string.IsNullOrWhiteSpace(status)) qs += $"&status={Uri.EscapeDataString(status)}";
            if (!string.IsNullOrWhiteSpace(posting)) qs += $"&posting={Uri.EscapeDataString(posting)}";
            if (shopInstanceId.HasValue && shopInstanceId.Value != Guid.Empty) qs += $"&shopInstanceId={shopInstanceId.Value}";
            if (!string.IsNullOrWhiteSpace(sort)) qs += $"&sort={Uri.EscapeDataString(sort)}";
            if (!string.IsNullOrWhiteSpace(sortDir)) qs += $"&sortDir={Uri.EscapeDataString(sortDir)}";
            var req = await CreateRequestAsync(HttpMethod.Get, qs);
            return await SendAndReadAsync<TenantPageDto>(HttpClient, req, ct)
                ?? new TenantPageDto(new(), 0, page, pageSize);
        }

        /// <summary>Đợt-3: chi tiết 1 tenant cho trang /admin/tenants/{id}.</summary>
        public async Task<TenantApiDto?> GetByIdAsync(Guid tenantId, CancellationToken ct = default)
        {
            var req = await CreateRequestAsync(HttpMethod.Get, $"api/v1/tenants/{tenantId}");
            var resp = await HttpClient.SendAsync(req, ct);
            if (resp.StatusCode == System.Net.HttpStatusCode.NotFound) return null;
            resp.EnsureSuccessStatusCode();
            return await resp.Content.ReadFromJsonAsync<TenantApiDto>(cancellationToken: ct);
        }

        /// <summary>
        /// Đợt-3: CSV export — cùng filter với paged. Trả bytes cho vanAn.downloadFile.
        /// </summary>
        public async Task<byte[]> ExportCsvAsync(
            string? search = null, string? businessType = null, string? status = null,
            string? posting = null, Guid? shopInstanceId = null,
            string? sort = null, string? sortDir = null,
            CancellationToken ct = default)
        {
            var qs = "api/v1/tenants/export?x=1";
            if (!string.IsNullOrWhiteSpace(search)) qs += $"&search={Uri.EscapeDataString(search)}";
            if (!string.IsNullOrWhiteSpace(businessType)) qs += $"&businessType={Uri.EscapeDataString(businessType)}";
            if (!string.IsNullOrWhiteSpace(status)) qs += $"&status={Uri.EscapeDataString(status)}";
            if (!string.IsNullOrWhiteSpace(posting)) qs += $"&posting={Uri.EscapeDataString(posting)}";
            if (shopInstanceId.HasValue && shopInstanceId.Value != Guid.Empty) qs += $"&shopInstanceId={shopInstanceId.Value}";
            if (!string.IsNullOrWhiteSpace(sort)) qs += $"&sort={Uri.EscapeDataString(sort)}";
            if (!string.IsNullOrWhiteSpace(sortDir)) qs += $"&sortDir={Uri.EscapeDataString(sortDir)}";
            var req = await CreateRequestAsync(HttpMethod.Get, qs);
            var resp = await HttpClient.SendAsync(req, ct);
            resp.EnsureSuccessStatusCode();
            return await resp.Content.ReadAsByteArrayAsync(ct);
        }

        /// <summary>#110 fix: Create tenant via Gateway PG (NOT local SQLite).</summary>
        public async Task<TenantApiDto> CreateAsync(CreateTenantApiRequest request, CancellationToken ct = default)
        {
            var req = await CreateRequestAsync(HttpMethod.Post, "api/v1/tenants", request);
            var resp = await HttpClient.SendAsync(req, ct);
            resp.EnsureSuccessStatusCode();
            return (await resp.Content.ReadFromJsonAsync<TenantApiDto>(GatewayJsonOptions, ct))!;
        }

        public async Task UpdateProfileAsync(Guid tenantId, UpdateTenantProfileApiRequest request, CancellationToken ct = default)
        {
            var req = await CreateRequestAsync(HttpMethod.Put, $"api/v1/tenants/{tenantId}/profile", request);
            var resp = await HttpClient.SendAsync(req, ct);
            resp.EnsureSuccessStatusCode();
        }

        public async Task AssignShopInstanceAsync(Guid tenantId, Guid shopInstanceId, CancellationToken ct = default)
        {
            var req = await CreateRequestAsync(HttpMethod.Put, $"api/v1/tenants/{tenantId}/shop-instance",
                new { ShopInstanceId = shopInstanceId });
            var resp = await HttpClient.SendAsync(req, ct);
            resp.EnsureSuccessStatusCode();
        }

        /// <summary>Tenant Profile Page (2026-07-21): Update URL slug for /store/{slug} route.</summary>
        public async Task UpdateSlugAsync(Guid tenantId, string? slug, CancellationToken ct = default)
        {
            var req = await CreateRequestAsync(HttpMethod.Put, $"api/v1/tenants/{tenantId}/slug",
                new { Slug = slug });
            var resp = await HttpClient.SendAsync(req, ct);
            resp.EnsureSuccessStatusCode();
        }

        /// <summary>Bug 1 fix: Change tenant BusinessType (SystemAdmin correction).</summary>
        public async Task ChangeBusinessTypeAsync(Guid tenantId, BusinessType newType, HKDGroup? hkdGroup, string reason, CancellationToken ct = default)
        {
            var req = await CreateRequestAsync(HttpMethod.Put, $"api/v1/tenants/{tenantId}/business-type",
                new { BusinessType = newType, HkdGroup = hkdGroup, Reason = reason });
            var resp = await HttpClient.SendAsync(req, ct);
            resp.EnsureSuccessStatusCode();
        }

        /// <summary>Regime-lock (2026-10-30): set accounting standard override + DnsnTaxMethod (TT 58/2026).</summary>
        public async Task SetAccountingStandardAsync(Guid tenantId, AccountingStandard? standard, DnsnTaxMethod? dnsnTaxMethod, CancellationToken ct = default)
        {
            var req = await CreateRequestAsync(HttpMethod.Put, $"api/v1/tenants/{tenantId}/accounting-standard",
                new { Standard = standard, DnsnTaxMethod = dnsnTaxMethod });
            var resp = await HttpClient.SendAsync(req, ct);
            if (!resp.IsSuccessStatusCode)
            {
                var body = await resp.Content.ReadAsStringAsync(ct);
                throw new InvalidOperationException($"Set accounting standard failed ({(int)resp.StatusCode}): {body}");
            }
        }

        // ── Lifecycle (2026-10-09): qua Gateway PG (source of truth) — KHÔNG gọi service in-process
        // (IVanAnDbContext = SQLite mirror chỉ 5 tenant cũ — lifecycle không tác động tenant thật).

        public async Task SuspendAsync(Guid tenantId, string reason, CancellationToken ct = default)
        {
            var req = await CreateRequestAsync(HttpMethod.Post, $"api/v1/tenants/{tenantId}/suspend",
                new { Reason = reason });
            var resp = await HttpClient.SendAsync(req, ct);
            resp.EnsureSuccessStatusCode();
        }

        public async Task ReactivateAsync(Guid tenantId, CancellationToken ct = default)
        {
            var req = await CreateRequestAsync(HttpMethod.Post, $"api/v1/tenants/{tenantId}/reactivate");
            var resp = await HttpClient.SendAsync(req, ct);
            resp.EnsureSuccessStatusCode();
        }

        public async Task DeactivateAsync(Guid tenantId, string reason, CancellationToken ct = default)
        {
            var req = await CreateRequestAsync(HttpMethod.Post, $"api/v1/tenants/{tenantId}/deactivate",
                new { Reason = reason });
            var resp = await HttpClient.SendAsync(req, ct);
            resp.EnsureSuccessStatusCode();
        }

        /// <summary>PA-11: đọc per-tenant accounting posting toggle (ShopFeatureSettings.Accounting_Sync_Enabled).</summary>
        public async Task<bool> GetAccountingPostingAsync(Guid tenantId, CancellationToken ct = default)
        {
            var req = await CreateRequestAsync(HttpMethod.Get, $"api/v1/tenants/{tenantId}/accounting-posting");
            var dto = await SendAndReadAsync<AccountingPostingDto>(HttpClient, req, ct);
            return dto?.Enabled ?? true;
        }

        /// <summary>PA-11: admin toggle — OFF = order vẫn ghi nhận nhưng 0 bút toán mới (no retro-post khi bật lại).</summary>
        public async Task SetAccountingPostingAsync(Guid tenantId, bool enabled, CancellationToken ct = default)
        {
            var req = await CreateRequestAsync(HttpMethod.Put, $"api/v1/tenants/{tenantId}/accounting-posting",
                new { Enabled = enabled });
            var resp = await HttpClient.SendAsync(req, ct);
            resp.EnsureSuccessStatusCode();
        }

        private sealed record AccountingPostingDto(bool Enabled);
    }

    /// <summary>Admin đợt-2: envelope GET /api/v1/tenants/paged.</summary>
    public record TenantPageDto(List<TenantApiDto> Items, int Total, int Page, int PageSize);

    public record TenantApiDto
    {
        public Guid Id { get; init; }
        public string Name { get; init; } = "";
        public BusinessType BusinessType { get; init; }
        /// <summary>HTX / Enterprise subtype classification (Type=null for plain Company tenants).</summary>
        public TenantType? Type { get; init; }
        /// <summary>Regime-lock (2026-10-30): chuẩn kế toán bầu chọn (override). Null = mặc định của Type.</summary>
        public AccountingStandard? AccountingStandard { get; init; }
        /// <summary>TT 58/2026: phương pháp nộp thuế DNSN (Điều 4-8). Null = mặc định.</summary>
        public DnsnTaxMethod? DnsnTaxMethod { get; init; }
        public TenantStatus Status { get; init; }
        public Guid? ShopInstanceId { get; init; }
        /// <summary>Edge-cell: cell binding (null = không thuộc cell nào).</summary>
        public Guid? CellId { get; init; }
        /// <summary>PA-11: Accounting_Sync_Enabled — null khi gateway cũ/service không khả dụng (treat as ON).</summary>
        public bool? AccountingPostingEnabled { get; init; }
        /// <summary>Đợt-3: MAX(Order.OrderDate) — hoạt động gần nhất (null = chưa có order).</summary>
        public DateTime? LastOrderAt { get; init; }
        public string? ContactEmail { get; init; }
        public string? ContactPhone { get; init; }
        public string? Address { get; init; }
        public string? TaxCode { get; init; }
        /// <summary>Tenant Profile Page (2026-07-21): URL slug for /store/{slug}. Null if not set.</summary>
        public string? Slug { get; init; }
        /// <summary>Store Finder: latitude in decimal degrees. Null if not set.</summary>
        public double? Latitude { get; init; }
        /// <summary>Store Finder: longitude in decimal degrees. Null if not set.</summary>
        public double? Longitude { get; init; }
        public string? SocialLinksFb { get; init; }
        public string? SocialLinksTiktok { get; init; }
        public string? BrandStory { get; init; }
        public ThemeType Theme { get; init; } = ThemeType.Classic;
        /// <summary>#93 — KhachLink style customization.</summary>
        public string? LogoUrl { get; init; }
        public string? NavColor { get; init; }
        public string? HeaderColor { get; init; }
        public string? FooterColor { get; init; }
        /// <summary>Storefront 2-ảnh (2026-11-24): raw stored value — R2 key hoặc external URL.</summary>
        public string? StorefrontBannerUrl { get; init; }
        public string? StorefrontBackdropUrl { get; init; }
        /// <summary>Storefront vertical (Phương án A): ngành nghề → preset labels.</summary>
        public StorefrontVertical StorefrontVertical { get; init; } = StorefrontVertical.General;
        public DateTime CreatedAt { get; init; }
    }

    public record UpdateTenantProfileApiRequest
    {
        public string Name { get; init; } = "";
        public string? ContactEmail { get; init; }
        public string? ContactPhone { get; init; }
        public string? Address { get; init; }
        public string? TaxCode { get; init; }
        /// <summary>Store Finder: latitude in decimal degrees. Null = clear.</summary>
        public double? Latitude { get; init; }
        /// <summary>Store Finder: longitude in decimal degrees. Null = clear.</summary>
        public double? Longitude { get; init; }
        public string? SocialLinksFb { get; init; }
        public string? SocialLinksTiktok { get; init; }
        public string? BrandStory { get; init; }
        public ThemeType Theme { get; init; } = ThemeType.Classic;
        /// <summary>#93 — KhachLink style customization.</summary>
        public string? LogoUrl { get; init; }
        public string? NavColor { get; init; }
        public string? HeaderColor { get; init; }
        public string? FooterColor { get; init; }
        /// <summary>Storefront 2-ảnh (2026-11-24): null = giữ nguyên · "" = xoá · value = set (R2 key hoặc URL ngoài).</summary>
        public string? StorefrontBannerUrl { get; init; }
        public string? StorefrontBackdropUrl { get; init; }
        /// <summary>Storefront vertical (Phương án A): null = giữ nguyên · value = set.</summary>
        public StorefrontVertical? StorefrontVertical { get; init; }
    }

    /// <summary>#110 fix: Request body for POST /api/v1/tenants (create tenant via Gateway PG).</summary>
    public record CreateTenantApiRequest
    {
        public string Name { get; init; } = "";
        public BusinessType BusinessType { get; init; } = BusinessType.Company;
        public HKDGroup? HkdGroup { get; init; }
        public string? ContactEmail { get; init; }
        public string? ContactPhone { get; init; }
        public string? Address { get; init; }
        public string? TaxCode { get; init; }
    }
}
