using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using System.Text.Json;
using VanAn.CoreHub.Infrastructure;
using VanAn.CoreHub.Infrastructure.Messaging;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Aggregates.TenantAggregate;
using Tenant = VanAn.Shared.Domain.Aggregates.TenantAggregate.Tenant;
using UserRole = VanAn.Shared.Domain.Aggregates.UserAggregate.UserRole;

namespace VanAn.CoreHub.Services
{
    /// <summary>
    /// Tenant lifecycle management — Wave 5.
    /// Orchestrates: domain aggregate creation → persistence → domain event dispatch → notification.
    ///
    /// Crawl-to-Onboard Pipeline (2026-08-25, Option A — H7): UpdateProfileAsync now publishes
    /// TenantProfileUpdatedEvent to Outbox → NATS → TenantSyncSubscriber (ShopERP) updates SQLite row.
    /// This keeps SQLite tenant row in sync with PG after admin profile update (avoids stale data
    /// in ProductsController.cs:146 + UserManagement.razor.cs:45 tenant name lookups).
    /// </summary>
    public class TenantManagementService(
        IVanAnDbContext dbContext,
        IAccountingDbContext accountingDbContext,
        INotificationService notificationService,
        IShopInstanceService shopInstanceService,
        IOutboxRepository? outboxRepository,
        ILogger<TenantManagementService> logger,
        INatsEventPublisher? natsEventPublisher = null) : ITenantManagementService
    {
        public async Task<Tenant> CreateTenantAsync(CreateTenantRequest request, CancellationToken ct = default)
        {
            var id = new TenantId(Guid.NewGuid());
            // Auto slug từ tên — directory "Xem trang cửa hàng" cần Settings.Slug;
            // trước đây tenant tạo tay (admin/API) không có slug → không có storefront.
            // Admin vẫn override qua UpdateSlugAsync (TenantManagement edit form).
            var slug = await SlugHelper.GenerateUniqueSlugAsync(dbContext, request.Name, id, ct);
            var settings = new TenantSettings(
                request.ContactEmail,
                request.ContactPhone,
                request.Address,
                taxCode: request.TaxCode).WithSlug(slug);

            Tenant tenant = request.BusinessType == BusinessType.HouseholdBusiness && request.HKDGroup.HasValue
                ? Tenant.CreateHouseholdBusiness(id, request.Name, request.HKDGroup.Value, settings)
                : Tenant.CreateCompany(id, request.Name, settings);

            // Fix Nhóm 1A: classify Company tenant for VAS feature flag routing.
            // CreateCompany() doesn't set Type (by design — W8 SetTenantType method exists for this).
            // Without this, VasFeatureFlagService.CanAccessVasReportsAsync returns false (Type=null → access denied).
            if (request.BusinessType == BusinessType.Company)
            {
                tenant.SetTenantType(TenantType.Enterprise_SME, AccountingStandard.TT133_2016);
            }

            dbContext.Tenants.Add(tenant);
            await dbContext.SaveChangesAsync(ct);

            // Dispatch domain events after successful persist
            foreach (var domainEvent in tenant.DomainEvents)
            {
                if (domainEvent is TenantCreatedEvent created)
                    await HandleTenantCreatedAsync(created);
            }
            tenant.ClearDomainEvents();

            logger.LogInformation("Tenant created: {TenantId} ({Name})", id.Value, request.Name);
            return tenant;
        }

        public async Task<Tenant?> GetTenantByIdAsync(TenantId id, CancellationToken ct = default)
            => await dbContext.Tenants
                .IgnoreQueryFilters()
                .FirstOrDefaultAsync(t => t.Id == id, ct);

        public async Task<IReadOnlyList<Tenant>> ListTenantsAsync(CancellationToken ct = default)
            => await dbContext.Tenants
                .IgnoreQueryFilters()
                .OrderBy(t => t.Name)
                .ToListAsync(ct);

        /// <inheritdoc cref="ITenantManagementService.ListTenantsPagedAsync"/>
        public async Task<TenantPage> ListTenantsPagedAsync(TenantListQuery query, CancellationToken ct = default)
        {
            var page = Math.Max(1, query.Page);
            var pageSize = Math.Clamp(query.PageSize, 1, 200);
            var q = await BuildFilteredQueryAsync(query, ct);

            var total = await q.CountAsync(ct);
            var items = await ApplySort(q, query)
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .ToListAsync(ct);
            return new TenantPage(items, total, page, pageSize);
        }

        /// <inheritdoc cref="ITenantManagementService.ListTenantsFilteredAsync"/>
        public async Task<IReadOnlyList<Tenant>> ListTenantsFilteredAsync(TenantListQuery query, CancellationToken ct = default)
            => await ApplySort(await BuildFilteredQueryAsync(query, ct), query)
                .Take(10_000)
                .ToListAsync(ct);

        private static IOrderedQueryable<Tenant> ApplySort(IQueryable<Tenant> q, TenantListQuery query)
        {
            var desc = string.Equals(query.SortDir, "desc", StringComparison.OrdinalIgnoreCase);
            return (query.Sort, desc) switch
            {
                ("createdat", true) => q.OrderByDescending(t => t.CreatedAt),
                ("createdat", false) => q.OrderBy(t => t.CreatedAt),
                (_, true) => q.OrderByDescending(t => t.Name),
                _ => q.OrderBy(t => t.Name),
            };
        }

        private async Task<IQueryable<Tenant>> BuildFilteredQueryAsync(TenantListQuery query, CancellationToken ct)
        {
            var q = dbContext.Tenants.IgnoreQueryFilters().AsQueryable();

            switch (query.BusinessType)
            {
                case "hkd":
                    q = q.Where(t => t.BusinessType == BusinessType.HouseholdBusiness);
                    break;
                case "dn":
                    q = q.Where(t => t.BusinessType == BusinessType.Company && t.Type != TenantType.HTX);
                    break;
                case "htx":
                    q = q.Where(t => t.Type == TenantType.HTX);
                    break;
                case "khac":
                    q = q.Where(t => t.BusinessType != BusinessType.Company
                        && t.BusinessType != BusinessType.HouseholdBusiness
                        && t.Type != TenantType.HTX);
                    break;
            }

            switch (query.Status)
            {
                case "verified": // Đã verify = không còn Pending
                    q = q.Where(t => t.Status != TenantStatus.Pending);
                    break;
                case "unverified":
                case "pending":
                    q = q.Where(t => t.Status == TenantStatus.Pending);
                    break;
                case "active":
                    q = q.Where(t => t.Status == TenantStatus.Active);
                    break;
                case "suspended":
                    q = q.Where(t => t.Status == TenantStatus.Suspended);
                    break;
                case "inactive":
                    q = q.Where(t => t.Status == TenantStatus.Inactive);
                    break;
            }

            // PA-11 posting filter: tenant có ShopFeatureSettings.Accounting_Sync_Enabled=false.
            // offIds là List<TenantId> (KHÔNG phải Guid) — Contains(t.Id) để EF áp
            // TenantIdConverter tự động; .Value trong Contains không translate (Known Error #1).
            if (query.Posting is "off" or "on")
            {
                var offIds = await dbContext.ShopFeatureSettings
                    .IgnoreQueryFilters() // SystemAdmin list — bỏ tenant filter như ListTenants
                    .Where(s => !s.Accounting_Sync_Enabled)
                    .Select(s => s.TenantId)
                    .ToListAsync(ct);
                q = query.Posting == "off"
                    ? q.Where(t => offIds.Contains(t.Id))
                    : q.Where(t => !offIds.Contains(t.Id));
            }

            if (!string.IsNullOrWhiteSpace(query.Search))
            {
                var term = query.Search.Trim().ToLower();
                q = q.Where(t =>
                    t.Name.ToLower().Contains(term)
                    || (t.Settings.TaxCode != null && t.Settings.TaxCode.ToLower().Contains(term))
                    || (t.Settings.Slug != null && t.Settings.Slug.ToLower().Contains(term))
                    || (t.Settings.ContactEmail != null && t.Settings.ContactEmail.ToLower().Contains(term))
                    || (t.Settings.ContactPhone != null && t.Settings.ContactPhone.Contains(term)));
            }

            if (query.ShopInstanceId.HasValue && query.ShopInstanceId.Value != Guid.Empty)
            {
                var instId = query.ShopInstanceId.Value;
                q = q.Where(t => t.ShopInstanceId == instId);
            }

            return q;
        }

        public async Task UpdateProfileAsync(TenantId id, UpdateTenantProfileRequest request, CancellationToken ct = default)
        {
            var tenant = await GetTenantByIdAsync(id, ct)
                ?? throw new KeyNotFoundException($"Tenant {id.Value} not found.");

            // Preserve existing slug — updated via dedicated UpdateSlugAsync.
            // Apply new coordinates if provided; otherwise preserve existing.
            var existingSettings = tenant.Settings;
            var latitude = request.Latitude ?? existingSettings?.Latitude;
            var longitude = request.Longitude ?? existingSettings?.Longitude;
            // Social links + brand story: preserve existing if request omits them
            var socialFb = request.SocialLinksFb ?? existingSettings?.SocialLinksFb;
            var socialTiktok = request.SocialLinksTiktok ?? existingSettings?.SocialLinksTiktok;
            var brandStory = request.BrandStory ?? existingSettings?.BrandStory;
            // Theme: always apply from request (admin UI always sends the actual theme value)
            var theme = request.Theme;

            var settings = new TenantSettings(
                request.ContactEmail,
                request.ContactPhone,
                request.Address,
                logoUrl: request.LogoUrl ?? existingSettings?.LogoUrl,
                taxCode: request.TaxCode,
                latitude: latitude,
                longitude: longitude,
                slug: tenant.Settings?.Slug,
                socialLinksFb: socialFb,
                socialLinksTiktok: socialTiktok,
                brandStory: brandStory,
                theme: theme,
                navColor: request.NavColor ?? existingSettings?.NavColor,
                headerColor: request.HeaderColor ?? existingSettings?.HeaderColor,
                footerColor: request.FooterColor ?? existingSettings?.FooterColor,
                // Storefront 2-ảnh: 3-state — null=giữ nguyên, ""=xoá, value=set (R2 key hoặc URL ngoài)
                storefrontBannerUrl: ResolveOptionalImage(request.StorefrontBannerUrl, existingSettings?.StorefrontBannerUrl),
                storefrontBackdropUrl: ResolveOptionalImage(request.StorefrontBackdropUrl, existingSettings?.StorefrontBackdropUrl),
                // Storefront vertical (Phương án A): null = giữ nguyên
                storefrontVertical: request.StorefrontVertical ?? existingSettings?.StorefrontVertical ?? StorefrontVertical.General);

            tenant.UpdateProfile(request.Name, settings);
            await dbContext.SaveChangesAsync(ct);
            logger.LogInformation("Tenant profile updated: {TenantId}", id.Value);

            // Crawl-to-Onboard (2026-08-25, Option A — H7): Publish TenantProfileUpdatedEvent to Outbox
            // → NATS vanan.cloud.tenant.profile.updated → TenantSyncSubscriber (ShopERP) updates SQLite row.
            // Keeps SQLite tenant in sync with PG after admin profile update (data integrity PG↔SQLite).
            await PublishTenantProfileUpdatedEventAsync(tenant, ct);
        }

        /// <summary>
        /// Tenant Profile Page (2026-07-21): Update URL slug for /store/{slug} route.
        /// Slug uniqueness is enforced by DB unique index (TenantConfiguration).
        /// Throws DbUpdateException if slug already taken by another tenant.
        /// </summary>
        public async Task UpdateSlugAsync(TenantId id, string? slug, CancellationToken ct = default)
        {
            var tenant = await GetTenantByIdAsync(id, ct)
                ?? throw new KeyNotFoundException($"Tenant {id.Value} not found.");

            tenant.UpdateSlug(slug);
            await dbContext.SaveChangesAsync(ct);
            logger.LogInformation("Tenant slug updated: {TenantId} -> {Slug}", id.Value, slug ?? "(null)");
        }

        public async Task SuspendAsync(TenantId id, string reason, CancellationToken ct = default)
        {
            var tenant = await GetTenantByIdAsync(id, ct)
                ?? throw new KeyNotFoundException($"Tenant {id.Value} not found.");

            tenant.Suspend(reason);
            await dbContext.SaveChangesAsync(ct);
            logger.LogInformation("Tenant suspended: {TenantId}. Reason: {Reason}", id.Value, reason);
        }

        public async Task ReactivateAsync(TenantId id, CancellationToken ct = default)
        {
            var tenant = await GetTenantByIdAsync(id, ct)
                ?? throw new KeyNotFoundException($"Tenant {id.Value} not found.");

            tenant.Reactivate();
            await dbContext.SaveChangesAsync(ct);
            logger.LogInformation("Tenant reactivated: {TenantId}", id.Value);
        }

        public async Task DeactivateAsync(TenantId id, string reason, CancellationToken ct = default)
        {
            var tenant = await GetTenantByIdAsync(id, ct)
                ?? throw new KeyNotFoundException($"Tenant {id.Value} not found.");

            tenant.Deactivate(reason);

            // ID-P1 (REVIEW B3 — user duyệt 2026-11-10): tenant mất hiệu lực → owner BusinessVerified → ContactVerified.
            // Suspend KHÔNG downgrade (tạm ngưng ≠ chấm dứt tư cách chủ thể).
            await RevokeOwnerBusinessTrustAsync(id.Value, ct);

            await dbContext.SaveChangesAsync(ct);
            logger.LogInformation("Tenant deactivated: {TenantId}. Reason: {Reason}", id.Value, reason);
        }

        /// <summary>ID-P1 (REVIEW B3): tìm owner user (UserTenant.Role==Owner) → RevokeBusinessVerification (no-op nếu không phải BusinessVerified).</summary>
        private async Task RevokeOwnerBusinessTrustAsync(Guid tenantId, CancellationToken ct)
        {
            var ownerUserId = await dbContext.UserTenants
                .IgnoreQueryFilters()
                .Where(ut => ut.TenantIdValue == tenantId && ut.Role == UserRole.Owner)
                .Select(ut => (Guid?)ut.UserId)
                .FirstOrDefaultAsync(ct);
            if (ownerUserId is null) return;

            var owner = await dbContext.Users
                .IgnoreQueryFilters()
                .FirstOrDefaultAsync(u => u.Id == ownerUserId.Value, ct);
            if (owner is null) return;

            owner.RevokeBusinessVerification();
            logger.LogInformation(
                "ID-P1: revoked BusinessVerified for owner {UserId} — tenant {TenantId} inactive",
                owner.Id, tenantId);
        }

        /// <summary>Phase 6: Assign tenant to a ShopERP hosting instance (multi-VPS routing).
        /// Phase 2 Scaling: Enforce capacity check — throws InvalidOperationException if ShopInstance is full.</summary>
        public async Task AssignShopInstanceAsync(TenantId id, Guid shopInstanceId, CancellationToken ct = default)
        {
            if (shopInstanceId == Guid.Empty)
                throw new ArgumentException("ShopInstanceId cannot be empty.", nameof(shopInstanceId));

            var tenant = await GetTenantByIdAsync(id, ct)
                ?? throw new KeyNotFoundException($"Tenant {id.Value} not found.");

            // Phase 2 Scaling: Capacity check — prevent overloading a ShopInstance beyond MaxTenants.
            var instance = await shopInstanceService.GetByIdAsync(shopInstanceId, ct);
            if (instance == null)
                throw new KeyNotFoundException($"ShopInstance {shopInstanceId} not found.");

            if (!instance.IsActive)
                throw new InvalidOperationException(
                    $"ShopInstance '{instance.Label}' không hoạt động. Không thể gán tenant.");

            int currentCount = await shopInstanceService.CountTenantsAsync(shopInstanceId, ct);
            // Skip capacity check if tenant is already on this instance (re-assign is OK)
            if (tenant.ShopInstanceId != shopInstanceId && currentCount >= instance.MaxTenants)
                throw new InvalidOperationException(
                    $"ShopInstance '{instance.Label}' đã đầy ({currentCount}/{instance.MaxTenants}). " +
                    "Vui lòng chọn Instance khác hoặc tăng MaxTenants.");

            tenant.AssignToShopInstance(shopInstanceId);
            await dbContext.SaveChangesAsync(ct);
            logger.LogInformation("Tenant {TenantId} assigned to ShopInstance {ShopInstanceId} (capacity {Current}/{Max})",
                id.Value, shopInstanceId, currentCount + 1, instance.MaxTenants);
        }

        /// <summary>
        /// Bug 1 fix (approved 2026-08-03): Change tenant BusinessType (SystemAdmin correction).
        /// Guard: throws InvalidOperationException if tenant has ANY AccountingEntry.
        /// </summary>
        public async Task ChangeBusinessTypeAsync(TenantId tenantId, BusinessType newType, HKDGroup? hkdGroup, string reason, CancellationToken ct = default)
        {
            var tenant = await GetTenantByIdAsync(tenantId, ct)
                ?? throw new KeyNotFoundException($"Tenant {tenantId.Value} not found.");

            // DATA INTEGRITY GUARD (approved 2026-08-03): block if tenant has ANY AccountingEntry
            bool hasAccountingData = await accountingDbContext.AccountingEntries
                .AsNoTracking()
                .AnyAsync(e => e.TenantId == tenantId, ct);
            if (hasAccountingData)
            {
                throw new InvalidOperationException(
                    "Không thể đổi loại hình tenant: tenant đã có dữ liệu kế toán (AccountingEntry). " +
                    "HKD và DN dùng chuẩn kế toán khác nhau (TT 152 vs TT 99/133/58). " +
                    "Nếu cần chuyển đổi, hãy dùng tính năng HKD→DN Conversion (D9).");
            }

            tenant.ChangeBusinessType(newType, hkdGroup, reason);
            await dbContext.SaveChangesAsync(ct);
            logger.LogInformation("Tenant {TenantId} BusinessType changed to {NewType} (reason: {Reason})",
                tenantId.Value, newType, reason);
        }

        /// <inheritdoc />
        public async Task SetAccountingStandardAsync(TenantId tenantId, AccountingStandard? standard, DnsnTaxMethod? dnsnTaxMethod, CancellationToken ct = default)
        {
            var tenant = await GetTenantByIdAsync(tenantId, ct)
                ?? throw new KeyNotFoundException($"Tenant {tenantId.Value} not found.");

            // Regime-lock: override phải thuộc allowed set của Type (AccountingStandardRules — SSOT).
            if (standard is { } s && !AccountingStandardRules.AllowedStandards(tenant.Type, s).Contains(s))
            {
                throw new InvalidOperationException(
                    $"Chuẩn {s} không được phép cho loại hình tenant ({tenant.Type?.ToString() ?? "chưa phân loại"}).");
            }

            tenant.ElectAccountingStandard(standard);
            tenant.SetDnsnTaxMethod(dnsnTaxMethod);
            await dbContext.SaveChangesAsync(ct);
            logger.LogInformation(
                "Tenant {TenantId} accounting standard set to {Standard} (DnsnTaxMethod={Method})",
                tenantId.Value, standard?.ToString() ?? "(default)", dnsnTaxMethod?.ToString() ?? "null");

            // NATS vanan.cloud.tenant.type.changed → TenantSyncSubscriber cập nhật SQLite mirror
            // (Type + AccountingStandard) — UI kế toán đọc mirror cho regime-lock.
            if (natsEventPublisher is not null)
            {
                try
                {
                    var payload = new
                    {
                        TenantId = tenantId.Value,
                        Type = tenant.Type.HasValue ? (int)tenant.Type.Value : (int?)null,
                        AccountingStandard = tenant.AccountingStandard.HasValue ? (int)tenant.AccountingStandard.Value : (int?)null,
                        DnsnTaxMethod = tenant.Settings?.DnsnTaxMethod.HasValue == true ? (int)tenant.Settings.DnsnTaxMethod.Value : (int?)null,
                        UpdatedAt = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss.fffffffZ")
                    };
                    byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(payload);
                    await natsEventPublisher.PublishAsync("vanan.cloud.tenant.type.changed", bytes);
                }
                catch (Exception ex)
                {
                    logger.LogWarning(ex, "Failed to publish tenant type.changed for {TenantId} — SQLite mirror may be stale", tenantId.Value);
                }
            }
        }

        /// <summary>Storefront image 3-state: incoming null → giữ existing; whitespace → clear (null); else trimmed value.</summary>
        private static string? ResolveOptionalImage(string? incoming, string? existing)
            => incoming is null ? existing : (string.IsNullOrWhiteSpace(incoming) ? null : incoming.Trim());

        // ── Private event handlers ─────────────────────────────────────────────

        private async Task HandleTenantCreatedAsync(TenantCreatedEvent evt)
        {
            if (string.IsNullOrWhiteSpace(evt.ContactEmail))
                return;

            try
            {
                var subject = $"Chào mừng {evt.TenantName} đến với Vạn An!";
                var body = WelcomeEmailBody(evt.TenantName, evt.ContactEmail);
                await notificationService.SendEmailAsync(evt.ContactEmail, subject, body);
            }
            catch (Exception ex)
            {
                // Email failure must NOT roll back the tenant creation
                logger.LogWarning(ex, "Welcome email failed for tenant {TenantId}", evt.TenantId);
            }
        }

        private static string WelcomeEmailBody(string tenantName, string email)
            => $"""
                <html>
                <body>
                  <h2>Chào mừng {tenantName} đến với Vạn An!</h2>
                  <p>Tài khoản của bạn đã được tạo thành công.</p>
                  <p>Email đăng nhập: <strong>{email}</strong></p>
                  <p>Vui lòng liên hệ support@vanan.vn nếu cần hỗ trợ.</p>
                </body>
                </html>
                """;

        /// <summary>
        /// Crawl-to-Onboard (2026-08-25, Option A — H7): Publishes TenantProfileUpdatedEvent to Outbox
        /// → NATS vanan.cloud.tenant.profile.updated → TenantSyncSubscriber (ShopERP) updates SQLite row.
        /// Keeps SQLite tenant row in sync with PG after admin profile update.
        /// </summary>
        private async Task PublishTenantProfileUpdatedEventAsync(Tenant tenant, CancellationToken ct)
        {
            if (outboxRepository is null)
            {
                logger.LogWarning(
                    "OutboxRepository not available — TenantProfileUpdatedEvent not published for tenant {TenantId}",
                    tenant.Id.Value);
                return;
            }

            var snapshot = TenantSettingsSnapshot.From(tenant.Settings);
            var evt = new TenantProfileUpdatedEvent(tenant.Id.Value, tenant.Name, snapshot, DateTime.UtcNow);
            var eventData = JsonSerializer.Serialize(evt);
            var outboxEvent = new OutboxEvent(
                tenant.TenantId,
                new ElectronicInvoiceId(Guid.Empty),
                "TenantProfileUpdated",
                eventData,
                correlationId: tenant.Id.Value);

            await outboxRepository.EnqueueAsync(outboxEvent, ct);
            logger.LogInformation(
                "Enqueued TenantProfileUpdatedEvent to Outbox for tenant {TenantId} (EventId={EventId})",
                tenant.Id.Value, evt.EventId);
        }
    }
}
