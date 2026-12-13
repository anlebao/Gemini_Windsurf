using System.Globalization;
using Microsoft.EntityFrameworkCore;
using VanAn.CoreHub.Infrastructure;
using VanAn.CoreHub.Services.Cooperative;
using VanAn.Shared.Domain;

namespace VanAn.CoreHub.Services.Documents;

/// <summary>
/// DOCLIB-D1: dựng param-context cho auto-fill form văn bản — aggregate dữ liệu
/// hệ thống đã có (Tenant/Settings, HtxProfile, CoopTerm, DistributionConfig,
/// Approved Resolution) thành dict source-key → value. Chỉ trả key có giá trị;
/// khối HTX chỉ query khi tenant có HtxProfile (tenant thường không bị 500).
/// Source keys gồm 2 nhóm: "tenant.*"/"htx.*"/"coop.*"/"distConfig.*"/"resolution.*"
/// (schema mới) + semantic labels của BizRegTemplateCatalog (ten_doanh_nghiep, tru_so...).
/// </summary>
public sealed class DocumentParamContextService(
    IVanAnDbContext db,
    ICoopGovernanceService governance,
    IDistributionResolutionService resolutions)
{
    public async Task<Dictionary<string, string>> BuildAsync(Guid tenantId, CancellationToken ct = default)
    {
        var ctx = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var tid = new TenantId(tenantId);

        var tenant = await db.Tenants.IgnoreQueryFilters()
            .FirstOrDefaultAsync(t => t.Id == tid && !t.IsDeleted, ct);
        if (tenant is not null)
        {
            ctx["tenant.name"] = tenant.Name;
            Put("tenant.address", tenant.Settings.Address);
            Put("tenant.taxCode", tenant.Settings.TaxCode);
            Put("tenant.phone", tenant.Settings.ContactPhone);
            Put("tenant.email", tenant.Settings.ContactEmail);

            // Semantic labels của BizRegTemplateCatalog (label chính là nguồn).
            ctx["ten_doanh_nghiep"] = tenant.Name;
            ctx["ten_ho_kinh_doanh"] = tenant.Name;
            ctx["ten_hop_tac_xa"] = tenant.Name;
            Put("tru_so", tenant.Settings.Address);
            Put("dia_diem_kinh_doanh", tenant.Settings.Address);
            Put("ma_so_doanh_nghiep", tenant.Settings.TaxCode);
            Put("sdt_lien_he", tenant.Settings.ContactPhone);
            Put("email_lien_he", tenant.Settings.ContactEmail);
            Put("nganh_nghe_ds", tenant.Settings.BusinessField);
            if (tenant.Settings.CharterCapital is { } settingsCapital)
                ctx["von_dieu_le"] = settingsCapital.ToString("#,##0", CultureInfo.InvariantCulture);

            // Người đại diện / chủ hộ: OwnerCustomer → Customer.FullName.
            if (tenant.OwnerCustomerId is { } ownerId)
            {
                var ownerName = await db.Customers.IgnoreQueryFilters()
                    .Where(c => c.Id == ownerId && !c.IsDeleted)
                    .Select(c => c.FullName)
                    .FirstOrDefaultAsync(ct);
                if (!string.IsNullOrWhiteSpace(ownerName))
                {
                    ctx["dai_dien_phap_luat"] = ownerName;
                    ctx["chu_ho"] = ownerName;
                }
            }
        }

        ctx["ngay_thang"] = DateTime.Today.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);

        var htx = await db.HtxProfiles.IgnoreQueryFilters()
            .FirstOrDefaultAsync(h => h.TenantId == tid, ct);
        if (htx is null) return ctx; // tenant thường — bỏ khối HTX

        if (htx.CharterCapital is { } capital)
        {
            ctx["htx.charterCapital"] = capital.ToString("#,##0", CultureInfo.InvariantCulture);
            ctx["von_dieu_le"] = ctx["htx.charterCapital"];
        }
        ctx["htx.publishFinancials"] = htx.PublishFinancialsToMembers ? "Có" : "Không";
        Put("htx.charterVersion", htx.CharterVersion);

        var activeTerm = (await governance.ListTermsAsync(tenantId, ct))
            .FirstOrDefault(t => !t.IsClosed);
        if (activeTerm is not null) ctx["coop.activeTerm"] = activeTerm.Name;

        var cfg = await resolutions.GetConfigAsync(tenantId, asOf: null, ct);
        ctx["distConfig.patronagePoolMinPct"] = Fmt(cfg.PatronagePoolMinPct);
        ctx["distConfig.fundMinPctExternal"] = Fmt(cfg.FundMinPctExternal);
        ctx["distConfig.usageWeight"] = Fmt(cfg.UsageWeight);
        ctx["distConfig.laborWeight"] = Fmt(cfg.LaborWeight);

        var approved = (await resolutions.ListAsync(tenantId, ct))
            .Where(r => r.Status == "Approved")
            .OrderByDescending(r => r.ApprovedAt)
            .FirstOrDefault();
        if (approved is not null)
        {
            ctx["resolution.period"] = approved.Period;
            ctx["resolution.totalDistributable"] = FmtMoney(approved.TotalDistributable);
            ctx["resolution.fundAllocationPct"] = Fmt(approved.FundAllocationPct);
            ctx["resolution.otherFundPct"] = Fmt(approved.OtherFundPct);
            if (approved.QuorumPct is { } quorum) ctx["resolution.quorumPct"] = Fmt(quorum);
        }

        return ctx;

        void Put(string key, string? value)
        {
            if (!string.IsNullOrWhiteSpace(value)) ctx[key] = value;
        }
    }

    private static string Fmt(decimal v) => v.ToString("0.##", CultureInfo.InvariantCulture);
    private static string FmtMoney(decimal v) => v.ToString("#,##0", CultureInfo.InvariantCulture);
}
