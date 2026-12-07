using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Aggregates.TenantAggregate;
using Tenant = VanAn.Shared.Domain.Aggregates.TenantAggregate.Tenant;

namespace VanAn.CoreHub.Services
{
    /// <summary>
    /// Tenant lifecycle management service — Wave 5.
    /// SystemAdmin-only operations: create, list, update profile, suspend, deactivate.
    /// </summary>
    public interface ITenantManagementService
    {
        /// <summary>Creates a new tenant and raises TenantCreatedEvent (welcome email).</summary>
        Task<Tenant> CreateTenantAsync(CreateTenantRequest request, CancellationToken ct = default);

        /// <summary>Returns tenant by ID. Returns null if not found.</summary>
        Task<Tenant?> GetTenantByIdAsync(TenantId id, CancellationToken ct = default);

        /// <summary>Lists all tenants (no tenant filter — SystemAdmin sees all).</summary>
        Task<IReadOnlyList<Tenant>> ListTenantsAsync(CancellationToken ct = default);

        /// <summary>
        /// Admin đợt-2 (2026-12-07): server-side paged + filtered tenant list.
        /// Thay cho ListAll + client-side filter khi tenant count lớn — tất cả filter
        /// (search/businessType/status/posting/shopInstance) chạy trong SQL.
        /// </summary>
        Task<TenantPage> ListTenantsPagedAsync(TenantListQuery query, CancellationToken ct = default);

        /// <summary>
        /// Admin đợt-3: toàn bộ tenant khớp filter (không paging) — cho CSV export.
        /// Cap 10.000 rows phòng trường hợp lạm dụng.
        /// </summary>
        Task<IReadOnlyList<Tenant>> ListTenantsFilteredAsync(TenantListQuery query, CancellationToken ct = default);

        /// <summary>Updates tenant display name and settings.</summary>
        Task UpdateProfileAsync(TenantId id, UpdateTenantProfileRequest request, CancellationToken ct = default);

        /// <summary>Tenant Profile Page (2026-07-21): Update URL slug for /store/{slug} route.</summary>
        Task UpdateSlugAsync(TenantId id, string? slug, CancellationToken ct = default);

        /// <summary>Suspends an active tenant (reversible).</summary>
        Task SuspendAsync(TenantId id, string reason, CancellationToken ct = default);

        /// <summary>Reactivates a suspended tenant.</summary>
        Task ReactivateAsync(TenantId id, CancellationToken ct = default);

        /// <summary>Permanently deactivates a tenant (irreversible).</summary>
        Task DeactivateAsync(TenantId id, string reason, CancellationToken ct = default);

        /// <summary>Phase 6: Assign tenant to a ShopERP hosting instance (multi-VPS routing).</summary>
        Task AssignShopInstanceAsync(TenantId id, Guid shopInstanceId, CancellationToken ct = default);

        /// <summary>
        /// Bug 1 fix (approved 2026-08-03): Change tenant BusinessType (SystemAdmin correction).
        /// Guard: throws InvalidOperationException if tenant has ANY AccountingEntry.
        /// </summary>
        Task ChangeBusinessTypeAsync(TenantId tenantId, BusinessType newType, HKDGroup? hkdGroup, string reason, CancellationToken ct = default);

        /// <summary>
        /// Regime-lock (2026-10-30): Bầu chọn chuẩn kế toán tự nguyện + phương pháp thuế DNSN.
        /// standard=null → bỏ override (về mặc định của Type). Validation qua AccountingStandardRules.
        /// Publish NATS vanan.cloud.tenant.type.changed → SQLite mirror đồng bộ.
        /// </summary>
        Task SetAccountingStandardAsync(TenantId tenantId, AccountingStandard? standard, DnsnTaxMethod? dnsnTaxMethod, CancellationToken ct = default);
    }

    public record CreateTenantRequest(
        string Name,
        BusinessType BusinessType,
        HKDGroup? HKDGroup,
        string? ContactEmail,
        string? ContactPhone,
        string? Address,
        string? TaxCode);

    public record UpdateTenantProfileRequest(
        string Name,
        string? ContactEmail,
        string? ContactPhone,
        string? Address,
        string? TaxCode,
        string? Slug = null,
        double? Latitude = null,
        double? Longitude = null,
        string? SocialLinksFb = null,
        string? SocialLinksTiktok = null,
        string? BrandStory = null,
        ThemeType Theme = ThemeType.Classic,
        string? LogoUrl = null,
        string? NavColor = null,
        string? HeaderColor = null,
        string? FooterColor = null,
        // Storefront 2-ảnh background (2026-11-24): null = giữ nguyên · "" = xoá · value = set
        // (R2 key từ upload HOẶC absolute http(s) URL ngoài).
        string? StorefrontBannerUrl = null,
        string? StorefrontBackdropUrl = null,
        // Storefront vertical (Phương án A, 2026-11-24): null = giữ nguyên · value = set
        StorefrontVertical? StorefrontVertical = null);

    /// <summary>
    /// Admin đợt-2: filter query cho GET /tenants/paged. Giá trị giống filter bar UI:
    /// businessType: hkd|dn|htx|khac · status: verified|unverified|active|suspended|inactive|pending
    /// · posting: on|off (PA-11 Accounting_Sync_Enabled).
    /// đợt-3: Sort = name|createdat (default name), SortDir = asc|desc (default asc).
    /// </summary>
    public sealed record TenantListQuery(
        int Page = 1,
        int PageSize = 25,
        string? Search = null,
        string? BusinessType = null,
        string? Status = null,
        string? Posting = null,
        Guid? ShopInstanceId = null,
        string? Sort = null,
        string? SortDir = null);

    /// <summary>Một trang tenant + tổng số khớp filter (cho pager UI).</summary>
    public sealed record TenantPage(
        IReadOnlyList<Tenant> Items,
        int Total,
        int Page,
        int PageSize);
}
