using System.Globalization;
using Microsoft.EntityFrameworkCore;
using VanAn.CoreHub.Infrastructure;
using VanAn.Shared.Domain.Aggregates.TenantAggregate;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Common;
using Tenant = VanAn.Shared.Domain.Aggregates.TenantAggregate.Tenant;

namespace VanAn.CoreHub.Services.Compliance;

/// <summary>Ngày dùng định dạng dd/MM/yyyy; sellerType nhận "ca-nhan" hoặc "doanh-nghiep".</summary>
public sealed record SaveLegalProfileRequest
{
    public string? SellerType { get; init; }
    public string? RepresentativeName { get; init; }
    public string? RepresentativeTitle { get; init; }
    public string? Cccd { get; init; }
    public string? BusinessLicenseNo { get; init; }
    public string? BusinessLicenseIssueDate { get; init; }
    public string? BusinessLicenseIssuePlace { get; init; }
    public string? BankName { get; init; }
    public string? BankAccountNumber { get; init; }
    public string? BankAccountHolder { get; init; }
    public string? IspName { get; init; }
    public string? LaunchDate { get; init; }
    public string? WorkingHours { get; init; }
}

public sealed record UpdateLegalDossierRequest(string? DossierStatus, string? MoitPublicUrl, string? MoitBadgeHtml);

public sealed record SaveLegalPageRequest(string? RenderedHtml, bool? IsPublished);

public sealed record LegalProfileDto(
    string SellerType,
    string RepresentativeName,
    string? RepresentativeTitle,
    string? Cccd,
    string? BusinessLicenseNo,
    string? BusinessLicenseIssueDate,
    string? BusinessLicenseIssuePlace,
    string? BankName,
    string? BankAccountNumber,
    string? BankAccountHolder,
    string IspName,
    string LaunchDate,
    string? WorkingHours,
    string DossierStatus,
    string? MoitPublicUrl,
    string? MoitBadgeHtml,
    DateTime UpdatedAt);

public sealed record LegalPageDto(string Key, bool IsPublished, DateTime UpdatedAt);

/// <summary>Dữ liệu footer công khai — KHÔNG thêm CCCD, số ĐKDN hay số tài khoản vào đây.</summary>
public sealed record LegalDisclosureDto(
    string LegalName,
    string SellerType,
    string RepresentativeName,
    string? RepresentativeTitle,
    string? TaxCode,
    string? Address,
    string? ContactPhone,
    string? ContactEmail,
    string? WorkingHours,
    string LaunchDate,
    string? MoitPublicUrl,
    string? MoitBadgeHtml,
    IReadOnlyList<string> PageKeys);

public sealed class LegalValidationException(IReadOnlyDictionary<string, string> errors)
    : ArgumentException("Dữ liệu hồ sơ pháp lý không hợp lệ.")
{
    public IReadOnlyDictionary<string, string> Errors { get; } = errors;
}

public interface ITenantLegalComplianceService
{
    Task<LegalProfileDto?> GetProfileAsync(Guid tenantId, bool includeCccd, CancellationToken ct);
    Task<LegalProfileDto> SaveProfileAsync(Guid tenantId, SaveLegalProfileRequest request, bool includeCccd, string? actor, CancellationToken ct);
    Task<LegalProfileDto> UpdateDossierAsync(Guid tenantId, UpdateLegalDossierRequest request, string? actor, CancellationToken ct);
    Task<LegalPageDto> SavePageAsync(Guid tenantId, string key, SaveLegalPageRequest request, string? actor, CancellationToken ct);
    Task<LegalDisclosureDto?> GetDisclosureAsync(Guid tenantId, CancellationToken ct);
    Task<string?> GetPublishedPageHtmlAsync(Guid tenantId, string key, CancellationToken ct);
}

/// <summary>
/// Hồ sơ pháp lý TMĐT + trang chính sách. Admin và public gọi ngoài tenant context nên mọi query
/// bỏ global filter và lọc tenantId tường minh.
/// </summary>
public class TenantLegalComplianceService(VanAnDbContext context) : ITenantLegalComplianceService
{
    public async Task<LegalProfileDto?> GetProfileAsync(Guid tenantId, bool includeCccd, CancellationToken ct)
    {
        TenantLegalProfile? profile = await Profiles(tenantId).AsNoTracking().FirstOrDefaultAsync(ct);
        return profile is null ? null : ToDto(profile, includeCccd);
    }

    public async Task<LegalProfileDto> SaveProfileAsync(
        Guid tenantId, SaveLegalProfileRequest request, bool includeCccd, string? actor, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);

        Tenant tenant = await FindTenantAsync(tenantId, ct)
            ?? throw new KeyNotFoundException("Tenant not found.");
        TenantLegalProfile? profile = await Profiles(tenantId).FirstOrDefaultAsync(ct);

        // Người không phải chủ shop chỉ thấy CCCD đã che; gửi lại nguyên giá trị che nghĩa là không đổi.
        string? cccd = profile?.Cccd is not null && request.Cccd?.Trim() == TenantLegalProfileValidator.MaskCccd(profile.Cccd)
            ? profile.Cccd
            : request.Cccd;

        TenantLegalProfileDetails details = ParseAndValidate(request with { Cccd = cccd }, tenant.Settings);

        if (profile is null)
        {
            profile = new TenantLegalProfile(tenant.Id, details);
            context.TenantLegalProfiles.Add(profile);
        }
        else
        {
            profile.UpdateDetails(details, actor);
        }
        profile.MarkIntakeDone();

        await SaveAsync(ct);
        return ToDto(profile, includeCccd);
    }

    public async Task<LegalProfileDto> UpdateDossierAsync(
        Guid tenantId, UpdateLegalDossierRequest request, string? actor, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);

        string? statusName = Enum.GetNames<DossierStatus>()
            .FirstOrDefault(n => string.Equals(n, request.DossierStatus?.Trim(), StringComparison.OrdinalIgnoreCase));
        if (statusName is null)
        {
            throw new LegalValidationException(new Dictionary<string, string>
            {
                ["dossierStatus"] = $"dossierStatus phải là một trong: {string.Join(", ", Enum.GetNames<DossierStatus>())}."
            });
        }

        TenantLegalProfile profile = await Profiles(tenantId).FirstOrDefaultAsync(ct)
            ?? throw new KeyNotFoundException("Legal profile not found.");
        profile.UpdateDossier(Enum.Parse<DossierStatus>(statusName), request.MoitPublicUrl, request.MoitBadgeHtml, actor);

        await SaveAsync(ct);
        return ToDto(profile, includeCccd: false);
    }

    public async Task<LegalPageDto> SavePageAsync(
        Guid tenantId, string key, SaveLegalPageRequest request, string? actor, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);

        Dictionary<string, string> errors = [];
        string? normalizedKey = TenantLegalPage.NormalizeKey(key);
        if (normalizedKey is null)
            errors["key"] = $"key phải là một trong: {string.Join(", ", TenantLegalPage.AllowedKeys)}.";
        if (string.IsNullOrWhiteSpace(request.RenderedHtml))
            errors["renderedHtml"] = "renderedHtml là bắt buộc.";
        if (request.IsPublished is null)
            errors["isPublished"] = "isPublished là bắt buộc.";
        if (errors.Count > 0)
            throw new LegalValidationException(errors);

        Tenant tenant = await FindTenantAsync(tenantId, ct)
            ?? throw new KeyNotFoundException("Tenant not found.");

        TenantLegalPage? page = await Pages(tenantId, normalizedKey!).FirstOrDefaultAsync(ct);
        if (page is null)
        {
            page = new TenantLegalPage(tenant.Id, normalizedKey!, request.RenderedHtml!, request.IsPublished!.Value);
            context.TenantLegalPages.Add(page);
        }
        else
        {
            page.Update(request.RenderedHtml!, request.IsPublished!.Value, actor);
        }

        await SaveAsync(ct);
        return new LegalPageDto(page.Key, page.IsPublished, page.UpdatedAt);
    }

    public async Task<LegalDisclosureDto?> GetDisclosureAsync(Guid tenantId, CancellationToken ct)
    {
        Tenant? tenant = await FindTenantAsync(tenantId, ct);
        if (tenant is not { Status: TenantStatus.Active })
            return null;

        TenantLegalProfile? profile = await Profiles(tenantId).AsNoTracking().FirstOrDefaultAsync(ct);
        if (profile is null)
            return null;

        // Footer chỉ link tới trang thực sự published — tránh link chết (unique (TenantId,Key)).
        TenantId tid = new(tenantId);
        List<string> pageKeys = await context.TenantLegalPages
            .IgnoreQueryFilters()
            .Where(p => p.TenantId == tid && p.IsPublished && !p.IsDeleted)
            .Select(p => p.Key)
            .ToListAsync(ct);

        bool confirmed = profile.DossierStatus == DossierStatus.Confirmed;
        return new LegalDisclosureDto(
            tenant.Name,
            ToWire(profile.SellerType),
            profile.RepresentativeName,
            profile.RepresentativeTitle,
            TenantLegalProfileValidator.ToPublicTaxCode(tenant.Settings.TaxCode),
            tenant.Settings.Address,
            tenant.Settings.ContactPhone,
            tenant.Settings.ContactEmail,
            profile.WorkingHours,
            FormatDate(profile.LaunchDate),
            confirmed ? profile.MoitPublicUrl : null,
            confirmed ? profile.MoitBadgeHtml : null,
            pageKeys);
    }

    public async Task<string?> GetPublishedPageHtmlAsync(Guid tenantId, string key, CancellationToken ct)
    {
        string? normalizedKey = TenantLegalPage.NormalizeKey(key);
        if (normalizedKey is null || await FindTenantAsync(tenantId, ct) is not { Status: TenantStatus.Active })
            return null;

        return await Pages(tenantId, normalizedKey)
            .Where(p => p.IsPublished)
            .Select(p => p.RenderedHtml)
            .FirstOrDefaultAsync(ct);
    }

    private static TenantLegalProfileDetails ParseAndValidate(SaveLegalProfileRequest request, TenantSettings settings)
    {
        Dictionary<string, string> dateErrors = [];
        DateOnly? launchDate = ParseDate(dateErrors, "launchDate", request.LaunchDate);
        DateOnly? issueDate = ParseDate(dateErrors, "businessLicenseIssueDate", request.BusinessLicenseIssueDate);
        _ = TenantLegalProfileValidator.TryParseSellerType(request.SellerType, out SellerType sellerType);

        TenantLegalProfileDetails details = new()
        {
            SellerType = sellerType,
            RepresentativeName = request.RepresentativeName,
            RepresentativeTitle = request.RepresentativeTitle,
            Cccd = request.Cccd,
            BusinessLicenseNo = request.BusinessLicenseNo,
            BusinessLicenseIssueDate = issueDate,
            BusinessLicenseIssuePlace = request.BusinessLicenseIssuePlace,
            BankName = request.BankName,
            BankAccountNumber = request.BankAccountNumber,
            BankAccountHolder = request.BankAccountHolder,
            IspName = request.IspName,
            LaunchDate = launchDate,
            WorkingHours = request.WorkingHours
        };

        Dictionary<string, string> errors = TenantLegalProfileValidator.ValidateDetails(details);
        foreach ((string field, string message) in TenantLegalProfileValidator.ValidateContact(
            settings.TaxCode, settings.Address, settings.ContactPhone, settings.ContactEmail))
        {
            errors[field] = message;
        }
        foreach ((string field, string message) in dateErrors)
            errors[field] = message;

        return errors.Count == 0 ? details : throw new LegalValidationException(errors);
    }

    private static DateOnly? ParseDate(Dictionary<string, string> errors, string field, string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;
        if (TenantLegalProfileValidator.TryParseDate(value, out DateOnly date))
            return date;
        errors[field] = $"{TenantLegalProfileValidator.Label(field)} phải có dạng dd/mm/yyyy.";
        return null;
    }

    private IQueryable<TenantLegalProfile> Profiles(Guid tenantId)
    {
        TenantId id = new(tenantId);
        return context.TenantLegalProfiles.IgnoreQueryFilters().Where(p => p.TenantId == id && !p.IsDeleted);
    }

    private IQueryable<TenantLegalPage> Pages(Guid tenantId, string key)
    {
        TenantId id = new(tenantId);
        return context.TenantLegalPages.IgnoreQueryFilters().Where(p => p.TenantId == id && p.Key == key && !p.IsDeleted);
    }

    private Task<Tenant?> FindTenantAsync(Guid tenantId, CancellationToken ct)
    {
        TenantId id = new(tenantId);
        return context.Tenants.IgnoreQueryFilters().AsNoTracking().FirstOrDefaultAsync(t => t.Id == id, ct);
    }

    private async Task SaveAsync(CancellationToken ct)
    {
        try
        {
            _ = await context.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex)
        {
            throw new InvalidOperationException("Dữ liệu vừa được cập nhật bởi yêu cầu khác, vui lòng thử lại.", ex);
        }
    }

    private static LegalProfileDto ToDto(TenantLegalProfile p, bool includeCccd) => new(
        ToWire(p.SellerType),
        p.RepresentativeName,
        p.RepresentativeTitle,
        includeCccd ? p.Cccd : TenantLegalProfileValidator.MaskCccd(p.Cccd),
        p.BusinessLicenseNo,
        p.BusinessLicenseIssueDate is { } issued ? FormatDate(issued) : null,
        p.BusinessLicenseIssuePlace,
        p.BankName,
        p.BankAccountNumber,
        p.BankAccountHolder,
        p.IspName,
        FormatDate(p.LaunchDate),
        p.WorkingHours,
        p.DossierStatus.ToString(),
        p.MoitPublicUrl,
        p.MoitBadgeHtml,
        p.UpdatedAt);

    private static string ToWire(SellerType type) => type == SellerType.CaNhan ? "ca-nhan" : "doanh-nghiep";

    private static string FormatDate(DateOnly date) =>
        date.ToString(TenantLegalProfileValidator.DateFormat, CultureInfo.InvariantCulture);
}
