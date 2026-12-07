using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using VanAn.CoreHub.Services;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Aggregates.TenantAggregate;
using Tenant = VanAn.Shared.Domain.Aggregates.TenantAggregate.Tenant;

namespace VanAn.Gateway.Controllers
{
    /// <summary>
    /// Gateway API for tenant management (SystemAdmin).
    /// All operations go to PostgreSQL (Gateway DB) — NOT ShopERP SQLite.
    /// </summary>
    [ApiController]
    [Route("api/v1/tenants")]
    [Authorize(Policy = "SystemAdmin")]
    public class TenantsController(
        ITenantManagementService tenantService,
        VanAn.Shared.Services.IShopFeatureSettingsService featureSettings,
        ILogger<TenantsController> logger,
        VanAn.CoreHub.Infrastructure.IVanAnDbContext? db = null) : ControllerBase
    {
        private readonly ITenantManagementService _tenantService = tenantService;
        private readonly VanAn.Shared.Services.IShopFeatureSettingsService _featureSettings = featureSettings;
        private readonly ILogger<TenantsController> _logger = logger;
        private readonly VanAn.CoreHub.Infrastructure.IVanAnDbContext? _db = db;

        [HttpGet]
        public async Task<ActionResult<List<TenantDto>>> ListAll(CancellationToken ct)
        {
            try
            {
                var tenants = await _tenantService.ListTenantsAsync();
                var flags = await LoadAccountingPostingFlagsAsync(ct);
                return Ok(tenants.Select(t =>
                {
                    var dto = MapToDto(t);
                    return dto with
                    {
                        AccountingPostingEnabled = flags is null ? null : flags.GetValueOrDefault(t.Id.Value, true)
                    };
                }).ToList());
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error listing tenants");
                return StatusCode(500, new { error = "Internal server error" });
            }
        }

        /// <summary>
        /// Admin đợt-2 (2026-12-07): server-side paged tenant list — tất cả filter
        /// chạy SQL, trả { items, total, page, pageSize } cho pager UI.
        /// đợt-3: sort=name|createdat + sortDir=asc|desc; LastOrderAt batch-load theo trang.
        /// </summary>
        [HttpGet("paged")]
        public async Task<ActionResult<TenantPageDto>> ListPaged(
            [FromQuery] int page = 1,
            [FromQuery] int pageSize = 25,
            [FromQuery] string? search = null,
            [FromQuery] string? businessType = null,
            [FromQuery] string? status = null,
            [FromQuery] string? posting = null,
            [FromQuery] Guid? shopInstanceId = null,
            [FromQuery] string? sort = null,
            [FromQuery] string? sortDir = null,
            CancellationToken ct = default)
        {
            try
            {
                var result = await _tenantService.ListTenantsPagedAsync(
                    new TenantListQuery(page, pageSize, search, businessType, status, posting, shopInstanceId, sort, sortDir), ct);
                var flags = await LoadAccountingPostingFlagsAsync(ct);
                var lastOrders = await LoadLastOrderAtAsync(result.Items.Select(t => t.Id).ToList(), ct);
                var items = result.Items.Select(t => MapToDto(t) with
                {
                    AccountingPostingEnabled = flags is null ? null : flags.GetValueOrDefault(t.Id.Value, true),
                    // TryGetValue — GetValueOrDefault trả DateTime.MinValue (không phải null) → serialize 0001-01-01
                    LastOrderAt = lastOrders is not null && lastOrders.TryGetValue(t.Id, out var lo) ? lo : (DateTime?)null
                }).ToList();
                return Ok(new TenantPageDto(items, result.Total, result.Page, result.PageSize));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error listing tenants (paged)");
                return StatusCode(500, new { error = "Internal server error" });
            }
        }

        /// <summary>
        /// Admin đợt-3: MAX(Order.OrderDate) per tenant cho các tenant trong trang hiện tại
        /// — 1 group-by query, chỉ scan orders của ≤pageSize tenant.
        /// </summary>
        private async Task<Dictionary<TenantId, DateTime>?> LoadLastOrderAtAsync(List<TenantId> tenantIds, CancellationToken ct)
        {
            if (_db is null || tenantIds.Count == 0) return null;
            var rows = await _db.Orders
                .IgnoreQueryFilters()
                .Where(o => tenantIds.Contains(o.TenantId))
                .GroupBy(o => o.TenantId)
                .Select(g => new { Tid = g.Key, Last = g.Max(o => o.OrderDate) })
                .ToListAsync(ct);
            return rows.ToDictionary(r => r.Tid, r => r.Last);
        }

        /// <summary>
        /// Admin đợt-3: CSV export danh sách tenant đã lọc (cùng filter với /paged).
        /// </summary>
        [HttpGet("export")]
        public async Task<IActionResult> ExportCsv(
            [FromQuery] string? search = null,
            [FromQuery] string? businessType = null,
            [FromQuery] string? status = null,
            [FromQuery] string? posting = null,
            [FromQuery] Guid? shopInstanceId = null,
            [FromQuery] string? sort = null,
            [FromQuery] string? sortDir = null,
            CancellationToken ct = default)
        {
            try
            {
                var tenants = await _tenantService.ListTenantsFilteredAsync(
                    new TenantListQuery(1, 1, search, businessType, status, posting, shopInstanceId, sort, sortDir), ct);
                var flags = await LoadAccountingPostingFlagsAsync(ct);

                var sb = new System.Text.StringBuilder();
                sb.AppendLine("Name,Status,BusinessType,Type,TaxCode,Email,Phone,Slug,ShopInstanceId,CellId,PostingEnabled,CreatedAt");
                static string Csv(string? v) => v is null ? "" : $"\"{v.Replace("\"", "\"\"")}\"";
                foreach (var t in tenants)
                {
                    var postingEnabled = flags is null ? "" : flags.GetValueOrDefault(t.Id.Value, true).ToString();
                    sb.AppendLine(string.Join(',',
                        Csv(t.Name), t.Status, t.BusinessType, t.Type?.ToString() ?? "",
                        Csv(t.Settings?.TaxCode), Csv(t.Settings?.ContactEmail), Csv(t.Settings?.ContactPhone),
                        Csv(t.Settings?.Slug), t.ShopInstanceId, t.CellId, postingEnabled,
                        t.CreatedAt.ToString("yyyy-MM-dd")));
                }
                var bytes = System.Text.Encoding.UTF8.GetPreamble()
                    .Concat(System.Text.Encoding.UTF8.GetBytes(sb.ToString())).ToArray();
                return File(bytes, "text/csv", $"tenants-{DateTime.UtcNow:yyyyMMdd-HHmm}.csv");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error exporting tenants CSV");
                return StatusCode(500, new { error = "Internal server error" });
            }
        }

        /// <summary>
        /// Batch-read Accounting_Sync_Enabled cho toàn bộ tenants — 1 query thay vì
        /// N×GetSettingsAsync (tenant-admin list page hiển thị badge posting).
        /// .Value trên TenantId VO không translate trong Contains → project + filter in-memory
        /// (bảng 1 row/tenant, nhỏ — Known Error #1 pattern).
        /// </summary>
        private async Task<Dictionary<Guid, bool>?> LoadAccountingPostingFlagsAsync(CancellationToken ct)
        {
            if (_db is null) return null;
            var rows = await _db.ShopFeatureSettings
                .Select(s => new { TenantGuid = s.TenantId.Value, s.Accounting_Sync_Enabled })
                .ToListAsync(ct);
            return rows.ToDictionary(r => r.TenantGuid, r => r.Accounting_Sync_Enabled);
        }

        /// <summary>
        /// #110 fix: Create a new tenant in Gateway PostgreSQL (NOT ShopERP SQLite).
        /// ShopERP's TenantManagementService writes to SQLite via IVanAnDbContext,
        /// but the tenant list is loaded from Gateway PG — causing create→list mismatch.
        /// This endpoint ensures tenant creation goes to PG (source of truth).
        /// </summary>
        [HttpPost]
        public async Task<ActionResult<TenantDto>> Create([FromBody] CreateTenantApiRequest request, CancellationToken ct)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(request.Name))
                    return BadRequest(new { error = "Name is required." });

                var createRequest = new CreateTenantRequest(
                    request.Name,
                    request.BusinessType,
                    request.HkdGroup,
                    request.ContactEmail,
                    request.ContactPhone,
                    request.Address,
                    request.TaxCode);

                var tenant = await _tenantService.CreateTenantAsync(createRequest, ct);
                return Ok(MapToDto(tenant));
            }
            catch (InvalidOperationException ex)
            {
                _logger.LogWarning(ex, "Invalid operation creating tenant {TenantName}", request.Name);
                return BadRequest(new { error = ex.Message });
            }
            catch (ArgumentException ex)
            {
                return BadRequest(new { error = ex.Message });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error creating tenant {TenantName}", request.Name);
                return StatusCode(500, new { error = ex.Message });
            }
        }

        /// <summary>
        /// Get a single tenant by ID. Used by ShopERP AdminController.Impersonate
        /// to validate tenant existence + status against the PG source of truth (Option C)
        /// instead of querying ShopERP SQLite (which has no Tenants table).
        /// </summary>
        [HttpGet("{tenantId:guid}")]
        public async Task<ActionResult<TenantDto>> GetById(Guid tenantId)
        {
            try
            {
                var tenant = await _tenantService.GetTenantByIdAsync(new TenantId(tenantId));
                if (tenant == null)
                {
                    return NotFound(new { error = $"Tenant {tenantId} not found." });
                }
                return Ok(MapToDto(tenant));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error getting tenant {TenantId}", tenantId);
                return StatusCode(500, new { error = "Internal server error" });
            }
        }

        [HttpPut("{tenantId:guid}/profile")]
        public async Task<ActionResult> UpdateProfile(Guid tenantId, [FromBody] UpdateTenantProfileApiRequest request)
        {
            try
            {
                var profileRequest = new UpdateTenantProfileRequest(
                    request.Name, request.ContactEmail, request.ContactPhone,
                    request.Address, request.TaxCode,
                    Slug: null,
                    Latitude: request.Latitude,
                    Longitude: request.Longitude,
                    SocialLinksFb: request.SocialLinksFb,
                    SocialLinksTiktok: request.SocialLinksTiktok,
                    BrandStory: request.BrandStory,
                    Theme: request.Theme,
                    LogoUrl: request.LogoUrl,
                    NavColor: request.NavColor,
                    HeaderColor: request.HeaderColor,
                    FooterColor: request.FooterColor,
                    StorefrontBannerUrl: request.StorefrontBannerUrl,
                    StorefrontBackdropUrl: request.StorefrontBackdropUrl,
                    StorefrontVertical: request.StorefrontVertical);
                await _tenantService.UpdateProfileAsync(new TenantId(tenantId), profileRequest);
                return Ok(new { success = true });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error updating tenant {TenantId} profile", tenantId);
                return StatusCode(500, new { error = ex.Message });
            }
        }

        [HttpPut("{tenantId:guid}/shop-instance")]
        public async Task<ActionResult> AssignShopInstance(Guid tenantId, [FromBody] AssignShopInstanceRequest request)
        {
            try
            {
                if (request.ShopInstanceId == Guid.Empty)
                    return BadRequest(new { error = "ShopInstanceId is required" });

                await _tenantService.AssignShopInstanceAsync(new TenantId(tenantId), request.ShopInstanceId);
                return Ok(new { success = true });
            }
            catch (KeyNotFoundException ex)
            {
                _logger.LogWarning(ex, "Assign ShopInstance not found: {ShopInstanceId} → tenant {TenantId}",
                    request.ShopInstanceId, tenantId);
                return NotFound(new { error = ex.Message });
            }
            catch (InvalidOperationException ex)
            {
                // Phase 2 Scaling: capacity check failure or inactive instance → 409 Conflict
                _logger.LogWarning(ex, "Assign ShopInstance rejected: {ShopInstanceId} → tenant {TenantId}",
                    request.ShopInstanceId, tenantId);
                return Conflict(new { error = ex.Message });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error assigning ShopInstance {ShopInstanceId} to tenant {TenantId}",
                    request.ShopInstanceId, tenantId);
                return StatusCode(500, new { error = ex.Message });
            }
        }

        /// <summary>
        /// Tenant Profile Page (2026-07-21): Update URL slug for /store/{slug} route.
        /// Slug must be lowercase, alphanumeric + hyphens, max 100 chars. Null clears the slug.
        /// Returns 409 if slug already taken by another tenant.
        /// </summary>
        [HttpPut("{tenantId:guid}/slug")]
        public async Task<ActionResult> UpdateSlug(Guid tenantId, [FromBody] UpdateSlugRequest request)
        {
            try
            {
                await _tenantService.UpdateSlugAsync(new TenantId(tenantId), request.Slug);
                return Ok(new { success = true });
            }
            catch (ArgumentException ex)
            {
                return BadRequest(new { error = ex.Message });
            }
            catch (DbUpdateException ex) when (ex.InnerException?.Message.Contains("IX_Tenants_Settings_Slug") == true)
            {
                return Conflict(new { error = "Slug đã được sử dụng bởi tenant khác. Vui lòng chọn slug khác." });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error updating slug for tenant {TenantId}", tenantId);
                return StatusCode(500, new { error = ex.Message });
            }
        }

        /// <summary>
        /// Bug 1 fix: Change tenant BusinessType (SystemAdmin correction).
        /// Guard: returns 409 Conflict if tenant has accounting data.
        /// </summary>
        [HttpPut("{tenantId:guid}/business-type")]
        public async Task<ActionResult> ChangeBusinessType(Guid tenantId, [FromBody] ChangeBusinessTypeApiRequest request, CancellationToken ct)
        {
            try
            {
                await _tenantService.ChangeBusinessTypeAsync(
                    new TenantId(tenantId),
                    request.BusinessType,
                    request.HkdGroup,
                    request.Reason,
                    ct);
                return Ok(new { success = true });
            }
            catch (InvalidOperationException ex)
            {
                return Conflict(new { error = ex.Message });
            }
            catch (ArgumentException ex)
            {
                return BadRequest(new { error = ex.Message });
            }
            catch (KeyNotFoundException ex)
            {
                return NotFound(new { error = ex.Message });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error changing BusinessType for tenant {TenantId}", tenantId);
                return StatusCode(500, new { error = ex.Message });
            }
        }

        /// <summary>
        /// Regime-lock (2026-10-30): Set accounting standard override + DnsnTaxMethod (TT 58/2026).
        /// standard=null → bỏ override (về mặc định của Type). Validation qua AccountingStandardRules.
        /// </summary>
        [HttpPut("{tenantId:guid}/accounting-standard")]
        public async Task<ActionResult> SetAccountingStandard(Guid tenantId, [FromBody] SetAccountingStandardApiRequest request, CancellationToken ct)
        {
            try
            {
                await _tenantService.SetAccountingStandardAsync(
                    new TenantId(tenantId),
                    request.Standard,
                    request.DnsnTaxMethod,
                    ct);
                return Ok(new { success = true });
            }
            catch (InvalidOperationException ex)
            {
                return Conflict(new { error = ex.Message });
            }
            catch (ArgumentException ex)
            {
                return BadRequest(new { error = ex.Message });
            }
            catch (KeyNotFoundException ex)
            {
                return NotFound(new { error = ex.Message });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error setting accounting standard for tenant {TenantId}", tenantId);
                return StatusCode(500, new { error = ex.Message });
            }
        }

        // ── Lifecycle (2026-10-09): suspend/reactivate/deactivate qua Gateway PG (source of truth).
        // Trước đây ShopERP gọi ITenantManagementService in-process → IVanAnDbContext = SQLite mirror
        // (chỉ 5 tenant cũ) → lifecycle không tác động tenant thật. Endpoint này chạy service với
        // VanAnDbContext (PG) — pattern #UserManagement/#TenantName 2026-10-09.

        [HttpPost("{tenantId:guid}/suspend")]
        public async Task<ActionResult> Suspend(Guid tenantId, [FromBody] LifecycleRequest request)
        {
            try
            {
                await _tenantService.SuspendAsync(new TenantId(tenantId), request.Reason);
                return Ok(new { success = true });
            }
            catch (KeyNotFoundException ex)
            {
                return NotFound(new { error = ex.Message });
            }
            catch (InvalidOperationException ex)
            {
                return Conflict(new { error = ex.Message });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error suspending tenant {TenantId}", tenantId);
                return StatusCode(500, new { error = ex.Message });
            }
        }

        /// <summary>Livestream grant — admin-grant-only (legal gate): tenant KHÔNG
        /// tự bật được; SystemAdmin cấp/thu qua đây. Hiệu lực cần cả
        /// FeatureFlag Livestream_GlobalEnabled (kill switch) + flag này.</summary>
        [HttpPut("{tenantId:guid}/livestream")]
        public async Task<ActionResult> SetLivestreamEnabled(Guid tenantId, [FromBody] SetLivestreamRequest request, CancellationToken ct)
        {
            try
            {
                var dto = await _featureSettings.GetSettingsAsync(tenantId, ct);
                dto.Livestream_Enabled = request.Enabled;
                await _featureSettings.UpdateSettingsAsync(tenantId, dto, ct);
                _logger.LogInformation("Livestream_Enabled={Enabled} for tenant {TenantId} (admin grant)", request.Enabled, tenantId);
                return Ok(new { success = true, enabled = request.Enabled });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error setting livestream flag tenant {TenantId}", tenantId);
                return StatusCode(500, new { error = ex.Message });
            }
        }

        public record SetLivestreamRequest(bool Enabled);

        /// <summary>
        /// PA-11: per-tenant accounting posting toggle (canonical flag =
        /// ShopFeatureSettings.Accounting_Sync_Enabled — "có cho phép dữ liệu đẩy qua
        /// accounting"). OFF → order/payment/loyalty events vẫn ghi nhận + sync bình thường
        /// nhưng posting strategy skip → 0 AccountingEntry mới (cell lẫn ingest path —
        /// retry intent cũng bị drop, KHÔNG retro-post khi bật lại).
        /// UpdateSettingsAsync trên Gateway ghi PG + enqueue
        /// "vanan.cloud.shop.feature.settings.changed" → TenantSyncSubscriber áp xuống
        /// cell SQLite (tenant-settings sync hiện có).
        /// </summary>
        [HttpGet("{tenantId:guid}/accounting-posting")]
        public async Task<ActionResult> GetAccountingPosting(Guid tenantId, CancellationToken ct)
        {
            try
            {
                var dto = await _featureSettings.GetSettingsAsync(tenantId, ct);
                return Ok(new { enabled = dto.Accounting_Sync_Enabled });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error reading accounting-posting flag tenant {TenantId}", tenantId);
                return StatusCode(500, new { error = ex.Message });
            }
        }

        [HttpPut("{tenantId:guid}/accounting-posting")]
        public async Task<ActionResult> SetAccountingPosting(Guid tenantId, [FromBody] SetAccountingPostingRequest request, CancellationToken ct)
        {
            try
            {
                var dto = await _featureSettings.GetSettingsAsync(tenantId, ct);
                dto.Accounting_Sync_Enabled = request.Enabled;
                await _featureSettings.UpdateSettingsAsync(tenantId, dto, ct);
                _logger.LogInformation(
                    "Accounting_Sync_Enabled={Enabled} for tenant {TenantId} (admin toggle — no retro-post on re-enable)",
                    request.Enabled, tenantId);
                return Ok(new { success = true, enabled = request.Enabled });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error setting accounting-posting flag tenant {TenantId}", tenantId);
                return StatusCode(500, new { error = ex.Message });
            }
        }

        public record SetAccountingPostingRequest(bool Enabled);

        [HttpPost("{tenantId:guid}/reactivate")]
        public async Task<ActionResult> Reactivate(Guid tenantId)
        {
            try
            {
                await _tenantService.ReactivateAsync(new TenantId(tenantId));
                return Ok(new { success = true });
            }
            catch (KeyNotFoundException ex)
            {
                return NotFound(new { error = ex.Message });
            }
            catch (InvalidOperationException ex)
            {
                return Conflict(new { error = ex.Message });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error reactivating tenant {TenantId}", tenantId);
                return StatusCode(500, new { error = ex.Message });
            }
        }

        [HttpPost("{tenantId:guid}/deactivate")]
        public async Task<ActionResult> Deactivate(Guid tenantId, [FromBody] LifecycleRequest request)
        {
            try
            {
                await _tenantService.DeactivateAsync(new TenantId(tenantId), request.Reason);
                return Ok(new { success = true });
            }
            catch (KeyNotFoundException ex)
            {
                return NotFound(new { error = ex.Message });
            }
            catch (InvalidOperationException ex)
            {
                return Conflict(new { error = ex.Message });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error deactivating tenant {TenantId}", tenantId);
                return StatusCode(500, new { error = ex.Message });
            }
        }

        private static TenantDto MapToDto(Tenant t) => new()
        {
            Id = t.Id,
            Name = t.Name,
            BusinessType = t.BusinessType,
            Type = t.Type,
            AccountingStandard = t.AccountingStandard,
            DnsnTaxMethod = t.Settings?.DnsnTaxMethod,
            Status = t.Status,
            ShopInstanceId = t.ShopInstanceId,
            CellId = t.CellId,
            ContactEmail = t.Settings?.ContactEmail,
            ContactPhone = t.Settings?.ContactPhone,
            Address = t.Settings?.Address,
            TaxCode = t.Settings?.TaxCode,
            Slug = t.Settings?.Slug,
            Latitude = t.Settings?.Latitude,
            Longitude = t.Settings?.Longitude,
            SocialLinksFb = t.Settings?.SocialLinksFb,
            SocialLinksTiktok = t.Settings?.SocialLinksTiktok,
            BrandStory = t.Settings?.BrandStory,
            Theme = t.Settings?.Theme ?? ThemeType.Classic,
            LogoUrl = t.Settings?.LogoUrl,
            NavColor = t.Settings?.NavColor,
            HeaderColor = t.Settings?.HeaderColor,
            FooterColor = t.Settings?.FooterColor,
            // Storefront 2-ảnh: raw stored value (R2 key hoặc external URL) — admin UI hiển thị/sửa
            StorefrontBannerUrl = t.Settings?.StorefrontBannerUrl,
            StorefrontBackdropUrl = t.Settings?.StorefrontBackdropUrl,
            StorefrontVertical = t.Settings?.StorefrontVertical ?? StorefrontVertical.General,
            CreatedAt = t.CreatedAt
        };
    }

    public record TenantDto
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
        /// <summary>Edge-cell: cell binding (null = không thuộc cell nào — central-hosted).</summary>
        public Guid? CellId { get; init; }
        /// <summary>PA-11: Accounting_Sync_Enabled batch-read (null khi service không khả dụng — treat as enabled).</summary>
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
        /// <summary>Storefront 2-ảnh background (2026-11-24): raw stored value — R2 key hoặc external URL. Null nếu chưa set.</summary>
        public string? StorefrontBannerUrl { get; init; }
        public string? StorefrontBackdropUrl { get; init; }
        /// <summary>Storefront vertical (Phương án A): ngành nghề → preset labels trên /store/{slug}.</summary>
        public StorefrontVertical StorefrontVertical { get; init; } = StorefrontVertical.General;
        public DateTime CreatedAt { get; init; }
    }

    /// <summary>Admin đợt-2: envelope cho GET /api/v1/tenants/paged.</summary>
    public record TenantPageDto(List<TenantDto> Items, int Total, int Page, int PageSize);

    /// <summary>Tenant Profile Page (2026-07-21): Request body for PUT /api/v1/tenants/{id}/slug.</summary>
    public record UpdateSlugRequest
    {
        /// <summary>Lowercase, alphanumeric + hyphens, max 100 chars. Null clears the slug.</summary>
        public string? Slug { get; init; }
    }

    public record UpdateTenantProfileApiRequest
    {
        public string Name { get; init; } = "";
        public string? ContactEmail { get; init; }
        public string? ContactPhone { get; init; }
        public string? Address { get; init; }
        public string? TaxCode { get; init; }
        /// <summary>Store Finder: latitude in decimal degrees. Null = preserve existing.</summary>
        public double? Latitude { get; init; }
        /// <summary>Store Finder: longitude in decimal degrees. Null = preserve existing.</summary>
        public double? Longitude { get; init; }
        public string? SocialLinksFb { get; init; }
        public string? SocialLinksTiktok { get; init; }
        public string? BrandStory { get; init; }
        public ThemeType Theme { get; init; } = ThemeType.Classic;
        /// <summary>#93 — KhachLink style customization. Null = preserve existing.</summary>
        public string? LogoUrl { get; init; }
        public string? NavColor { get; init; }
        public string? HeaderColor { get; init; }
        public string? FooterColor { get; init; }
        /// <summary>Storefront 2-ảnh background: null = giữ nguyên · "" = xoá · value = set (R2 key hoặc URL ngoài).</summary>
        public string? StorefrontBannerUrl { get; init; }
        public string? StorefrontBackdropUrl { get; init; }
        /// <summary>Storefront vertical (Phương án A): null = giữ nguyên · value = set.</summary>
        public StorefrontVertical? StorefrontVertical { get; init; }
    }

    public record AssignShopInstanceRequest
    {
        public Guid ShopInstanceId { get; init; }
    }

    /// <summary>Lifecycle (suspend/deactivate) request body — admin reason (audit trail).</summary>
    public record LifecycleRequest
    {
        public string Reason { get; init; } = "";
    }

    /// <summary>Bug 1 fix: Request body for PUT /api/v1/tenants/{id}/business-type.</summary>
    public record ChangeBusinessTypeApiRequest
    {
        public BusinessType BusinessType { get; init; }
        /// <summary>Required when BusinessType=HouseholdBusiness. Must be null when BusinessType=Company.</summary>
        public HKDGroup? HkdGroup { get; init; }
        /// <summary>Admin reason for the change (audit trail).</summary>
        public string Reason { get; init; } = "";
    }

    /// <summary>Regime-lock (2026-10-30): Request body for PUT /api/v1/tenants/{id}/accounting-standard.</summary>
    public record SetAccountingStandardApiRequest
    {
        /// <summary>Chuẩn kế toán bầu chọn (override). Null = bỏ override, về mặc định của Type.</summary>
        public AccountingStandard? Standard { get; init; }
        /// <summary>Phương pháp nộp thuế DNSN (TT 58/2026 Điều 4-8). Null = giữ nguyên.</summary>
        public DnsnTaxMethod? DnsnTaxMethod { get; init; }
    }

    /// <summary>#110 fix: Request body for POST /api/v1/tenants (create tenant in Gateway PG).</summary>
    public record CreateTenantApiRequest
    {
        public string Name { get; init; } = "";
        public BusinessType BusinessType { get; init; } = BusinessType.Company;
        /// <summary>Required when BusinessType=HouseholdBusiness. Null when BusinessType=Company.</summary>
        public HKDGroup? HkdGroup { get; init; }
        public string? ContactEmail { get; init; }
        public string? ContactPhone { get; init; }
        public string? Address { get; init; }
        public string? TaxCode { get; init; }
    }
}
