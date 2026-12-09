using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using VanAn.CoreHub.Infrastructure;
using VanAn.CoreHub.Services.Onboarding;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Aggregates.BusinessRegistrationAggregate;
using VanAn.Shared.Domain.Aggregates.TenantAggregate;
using VanAn.Shared.Domain.Common;
using CaseStatus = VanAn.Shared.Domain.Aggregates.BusinessRegistrationAggregate.BusinessRegistrationCase.CaseStatus;

namespace VanAn.CoreHub.Services.BusinessRegistration
{
    /// <summary>
    /// BR-6 (SRS §3.7, FR-11..16): đóng vòng — amendment prefill/sync Tenant.Settings,
    /// post-issuance provision tenant qua onboarding pipeline sẵn có (audit D1–D3),
    /// checklist hậu kiểm, notify badge. Seam interfaces only (SRS §3.11).
    /// </summary>
    public sealed class PostIssuanceService(
        IVanAnDbContext db,
        RegistrationProcedureRegistry registry,
        ITenantOnboardingService? onboarding,
        INotificationCenterService? notify,
        ILogger<PostIssuanceService> logger)
    {
        private async Task<BusinessRegistrationCase> RequireCase(Guid caseId, CancellationToken ct)
            => await db.BusinessRegistrationCases.IgnoreQueryFilters()
                .FirstOrDefaultAsync(c => c.Id == caseId && !c.IsDeleted, ct)
                ?? throw new KeyNotFoundException($"Case {caseId} không tồn tại.");

        // ── FR-13 Amendment: prefill profile từ tenant hiện có ───────────────

        /// <summary>Prefill profile amendment từ Tenant + Settings (audit D4).</summary>
        public async Task<CaseProfileData> PrefillFromTenantAsync(Guid caseId, CancellationToken ct = default)
        {
            var kase = await RequireCase(caseId, ct);
            if (kase.Kind != BusinessRegistrationCase.CaseKind.Amendment || kase.LinkedTenantId == null)
                throw new InvalidOperationException("Prefill chỉ áp dụng cho case Amendment có LinkedTenantId.");

            var tenant = await db.Tenants.IgnoreQueryFilters()
                .FirstOrDefaultAsync(t => t.Id == new TenantId(kase.LinkedTenantId.Value) && !t.IsDeleted, ct)
                ?? throw new KeyNotFoundException($"Tenant {kase.LinkedTenantId} không tồn tại.");

            var profile = new CaseProfileData
            {
                ProposedNames = new() { tenant.Name },
                HeadquartersAddress = tenant.Settings.Address,
                ContactEmail = tenant.Settings.ContactEmail,
                ContactPhone = tenant.Settings.ContactPhone,
                LegalRepresentativeName = null,
                ExistingTaxCode = tenant.Settings.TaxCode,
                // AmendmentTypes để sysadmin chọn — prefill để trống
            };
            kase.UpdateProfileJson(profile.ToJson());
            await db.SaveChangesAsync(ct);
            return profile;
        }

        // ── FR-11 Post-issuance: ghi nhận GCN + provision tenant ─────────────

        /// <summary>OwnerSubmitted → Issued + ghi MST/GCN + notify badge.</summary>
        public async Task<BusinessRegistrationCase> RecordIssuanceAsync(
            Guid caseId, string taxCode, string? gcnUrl, Guid byUserId, CancellationToken ct = default)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(taxCode);
            var kase = await RequireCase(caseId, ct);

            var history = kase.TransitionTo(CaseStatus.Issued,
                note: $"MST {taxCode}", byUserId: byUserId, source: "system");
            db.BusinessRegistrationCaseStatusHistories.Add(history);
            kase.RecordIssuance(taxCode, gcnUrl);
            await db.SaveChangesAsync(ct);

            await NotifyAsync(kase, "Đã cấp GCN/MST",
                $"Case {kase.Id.ToString("N")[..8]} đã cấp MST {taxCode}.", ct);
            return kase;
        }

        /// <summary>
        /// Tạo tenant từ case Issued: OCR GCN (nếu có ảnh) → OnboardUnverifiedAsync
        /// (SourceSite="BRC-GCN", SourceUrl="brc://case/{id}" — audit D1) → VerifyAsync
        /// auto creds (audit D3) → LinkTenant. Dedup MST = pipeline sẵn có
        /// (MarkPotentialDuplicateOf trong onboarding — audit D2, không code thêm).
        /// </summary>
        public async Task<Guid> ProvisionTenantAsync(Guid caseId, Guid byUserId, CancellationToken ct = default)
        {
            if (onboarding == null)
                throw new InvalidOperationException("Tenant onboarding không cấu hình.");
            var kase = await RequireCase(caseId, ct);
            if (kase.Status != CaseStatus.Issued)
                throw new InvalidOperationException($"Case phải Issued mới provision tenant (hiện {kase.Status}).");
            if (kase.LinkedTenantId != null)
                throw new InvalidOperationException($"Case đã link tenant {kase.LinkedTenantId}.");
            if (string.IsNullOrWhiteSpace(kase.IssuedTaxCode))
                throw new InvalidOperationException("Case chưa có IssuedTaxCode — RecordIssuance trước.");

            var p = CaseProfileData.TryParse(kase.ProfileJson) ?? new CaseProfileData();
            var name = p.ProposedNames.FirstOrDefault(n => !string.IsNullOrWhiteSpace(n))
                ?? $"BRC-{kase.Id.ToString("N")[..8]}";

            var (businessType, hkdGroup) = kase.Form switch
            {
                BusinessRegistrationCase.LegalForm.HouseholdBusiness
                    => (BusinessType.HouseholdBusiness, (HKDGroup?)HKDGroup.Group2),
                _ => (BusinessType.Company, null)
            };

            var listing = new CrawlListingDto(
                Name: name,
                TaxCode: kase.IssuedTaxCode,
                Address: p.HeadquartersAddress,
                CrawledPhone: p.ContactPhone,
                ContactName: p.LegalRepresentativeName,
                IndustryCode: p.VsicCodes.FirstOrDefault(),
                SourceSite: "BRC-GCN",
                SourceUrl: $"brc://case/{kase.Id}",
                CrawledAt: DateTime.UtcNow);

            var tenantId = await onboarding.OnboardUnverifiedAsync(
                listing, ct, businessType, hkdGroup);

            // Auto creds — sysadmin hiển thị 1 lần (audit D3 precedent).
            var id8 = kase.Id.ToString("N")[..8];
            var password = Convert.ToHexString(RandomNumberGenerator.GetBytes(9));
            await onboarding.VerifyAsync(tenantId, new VerifyTenantRequest(
                OwnerUsername: $"owner_{id8}",
                OwnerPassword: password,
                OwnerDisplayName: p.LegalRepresentativeName ?? name,
                OwnerPhone: p.ContactPhone,
                OwnerEmail: p.ContactEmail,
                ApprovedByUserId: byUserId), ct);

            kase.LinkTenant(tenantId);
            await db.SaveChangesAsync(ct);
            logger.LogInformation("Case {CaseId} → tenant {TenantId} provisioned (owner_{Id8}).",
                kase.Id, tenantId, id8);
            return tenantId;
        }

        /// <summary>HKD Case B / tenant unregistered sẵn có — link tay (FR-11).</summary>
        public async Task<BusinessRegistrationCase> LinkExistingTenantAsync(
            Guid caseId, Guid tenantId, CancellationToken ct = default)
        {
            var kase = await RequireCase(caseId, ct);
            var exists = await db.Tenants.IgnoreQueryFilters()
                .AnyAsync(t => t.Id == new TenantId(tenantId) && !t.IsDeleted, ct);
            if (!exists)
                throw new KeyNotFoundException($"Tenant {tenantId} không tồn tại.");
            kase.LinkTenant(tenantId);
            await db.SaveChangesAsync(ct);
            return kase;
        }

        /// <summary>
        /// Amendment Issued → sync Tenant.Settings/name/taxCode (FR-13, audit D4).
        /// MST đổi trên tenant Active: WithTaxCode là settings immutable wither —
        /// guard quyền nằm ở API layer; domain KHÔNG chặn.
        /// </summary>
        public async Task SyncTenantFromCaseAsync(Guid caseId, string? newTaxCode = null,
            CancellationToken ct = default)
        {
            var kase = await RequireCase(caseId, ct);
            if (kase.LinkedTenantId == null)
                throw new InvalidOperationException("Case chưa link tenant — không sync được.");
            var tenant = await db.Tenants.IgnoreQueryFilters()
                .FirstOrDefaultAsync(t => t.Id == new TenantId(kase.LinkedTenantId.Value) && !t.IsDeleted, ct)
                ?? throw new KeyNotFoundException($"Tenant {kase.LinkedTenantId} không tồn tại.");

            var p = CaseProfileData.TryParse(kase.ProfileJson) ?? new CaseProfileData();
            var settings = tenant.Settings;
            if (!string.IsNullOrWhiteSpace(p.HeadquartersAddress))
                settings = settings.WithAddress(p.HeadquartersAddress);
            var tax = newTaxCode ?? kase.IssuedTaxCode;
            if (!string.IsNullOrWhiteSpace(tax))
                settings = settings.WithTaxCode(tax);

            var newName = p.AmendmentTypes.Contains("name")
                ? p.ProposedNames.FirstOrDefault(n => !string.IsNullOrWhiteSpace(n)) ?? tenant.Name
                : tenant.Name;
            tenant.UpdateProfile(newName, settings);
            await db.SaveChangesAsync(ct);
            logger.LogInformation("Case {CaseId}: sync tenant {TenantId} sau amendment.", kase.Id, tenant.Id);
        }

        // ── FR-12 Checklist hậu kiểm ─────────────────────────────────────────

        /// <summary>Items checklist từ strategy của case.</summary>
        public async Task<IReadOnlyList<string>> GetChecklistAsync(Guid caseId, CancellationToken ct = default)
        {
            var kase = await RequireCase(caseId, ct);
            var strategy = registry.ResolveForCase(kase)
                ?? throw new InvalidOperationException("Không có strategy cho loại case này.");
            return strategy.Definition.PostIssueChecklist;
        }

        /// <summary>Tick item — idempotent, chỉ khi Issued.</summary>
        public async Task CompleteChecklistItemAsync(Guid caseId, string item, CancellationToken ct = default)
        {
            var kase = await RequireCase(caseId, ct);
            var required = await GetChecklistAsync(caseId, ct);
            if (!required.Contains(item, StringComparer.OrdinalIgnoreCase))
                throw new ArgumentException($"Item '{item}' không thuộc checklist của loại case này.");
            kase.MarkChecklistDone(item);
            await db.SaveChangesAsync(ct);
        }

        /// <summary>Issued → Completed chỉ khi tick hết required items.</summary>
        public async Task<BusinessRegistrationCase> CompleteCaseAsync(
            Guid caseId, Guid byUserId, CancellationToken ct = default)
        {
            var kase = await RequireCase(caseId, ct);
            var required = await GetChecklistAsync(caseId, ct);
            var missing = required.Where(r => !kase.ChecklistDone.Contains(r)).ToList();
            if (missing.Count > 0)
                throw new InvalidOperationException(
                    $"Còn {missing.Count} mục hậu kiểm chưa xong: {string.Join(", ", missing)}.");

            var history = kase.TransitionTo(CaseStatus.Completed,
                note: "hậu kiểm hoàn tất", byUserId: byUserId, source: "system");
            db.BusinessRegistrationCaseStatusHistories.Add(history);
            await db.SaveChangesAsync(ct);

            await NotifyAsync(kase, "Case hoàn tất",
                $"Case {kase.Id.ToString("N")[..8]} đã hoàn tất hậu kiểm.", ct);
            return kase;
        }

        // ── FR-16 notify badge (fail-safe — notify null → skip) ─────────────

        private async Task NotifyAsync(BusinessRegistrationCase kase, string title, string body,
            CancellationToken ct)
        {
            if (notify == null) return;
            try
            {
                await notify.CreateForOwnerAsync(
                    kase.TenantId, NotificationCategory.BizReg, title, body,
                    actionUrl: $"/admin/business-registration/{kase.Id}",
                    referenceType: "BRC", referenceId: kase.Id, ct: ct);
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Notify badge cho case {CaseId} lỗi — bỏ qua.", kase.Id);
            }
        }
    }
}
