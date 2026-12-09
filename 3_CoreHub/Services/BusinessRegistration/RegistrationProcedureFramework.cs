using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.DependencyInjection;
using VanAn.Shared.Domain.Aggregates.BusinessRegistrationAggregate;

namespace VanAn.CoreHub.Services.BusinessRegistration;

// ── BR-2: Registration Procedure Framework (mirror VoucherFramework — audit F) ──
// Thêm thủ tục mới = 1 definition + 1 strategy đăng ký qua AddRegistrationProcedure<T>().
// CẤM tạo form/page riêng từng thủ tục. Module boundary: SRS §3.11 (D15).

/// <summary>Profile có cấu trúc của case — serialize vào BusinessRegistrationCase.ProfileJson (camelCase).</summary>
public sealed record CaseProfileData
{
    public List<string> ProposedNames { get; init; } = new();          // tên DN phương án 1..3
    public string? HeadquartersAddress { get; init; }                  // trụ sở chính / địa điểm KD (HKD)
    public decimal? CharterCapital { get; init; }                      // vốn điều lệ (KHÔNG dùng cho HKD)
    public List<string> VsicCodes { get; init; } = new();              // mã ngành cấp 4
    public string? LegalRepresentativeName { get; init; }              // ĐDPL / chủ hộ
    public List<string> AmendmentTypes { get; init; } = new();         // loại thay đổi (amendment)
    public string? ExistingTaxCode { get; init; }                    // MST hiện có (amendment/prefill)
    public bool DeclaredNoBeneficialOwner { get; init; }               // khai "không có CSHL" (SRS §2.3)
    public string? ContactEmail { get; init; }
    public string? ContactPhone { get; init; }

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public static CaseProfileData? TryParse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try { return JsonSerializer.Deserialize<CaseProfileData>(json, JsonOpts); }
        catch (JsonException) { return null; }
    }

    public string ToJson() => JsonSerializer.Serialize(this, JsonOpts);
}

/// <summary>Định nghĩa thủ tục — checklist + bộ mẫu + hậu kiểm theo SRS §3.3.</summary>
public sealed record RegistrationProcedureDefinition(
    string Code,                                         // "DN_NEW_TNHH1" | ... | "HKD_NEW" | "HTX_NEW"
    BusinessRegistrationCase.CaseKind Kind,
    BusinessRegistrationCase.LegalForm Form,
    string Name,                                         // tên hiển thị
    IReadOnlyList<string> RequiredDocKinds,              // checklist giấy tờ intake bắt buộc
    IReadOnlyList<string> DossierTemplateCodes,          // bộ mẫu cần render (BR-3)
    IReadOnlyList<string> PostIssueChecklist);           // hậu kiểm steps (BR-6)

/// <summary>
/// Strategy thủ tục — validate domain rules theo loại hình + hướng dẫn nộp.
/// Stateless (đăng ký singleton).
/// </summary>
public interface IRegistrationProcedureStrategy
{
    RegistrationProcedureDefinition Definition { get; }

    /// <summary>Domain rules FR-04 — trả danh sách lỗi (rỗng = hợp lệ).</summary>
    IReadOnlyList<string> ValidateProfile(
        CaseProfileData profile,
        IReadOnlyList<CaseMember> members,
        IReadOnlyList<CaseDocument> docs);

    /// <summary>Params đổ vào DocumentTemplate (BR-3 dùng — map profile + members).</summary>
    IReadOnlyDictionary<string, string> BuildTemplateParams(
        BusinessRegistrationCase @case,
        IReadOnlyList<CaseMember> members);

    /// <summary>Markdown hướng dẫn nộp cho chủ hộ/đội dịch vụ (FR-08).</summary>
    string BuildSubmissionGuide(BusinessRegistrationCase @case);
}

/// <summary>Registry — mirror VoucherTypeRegistry: resolve theo code; duplicate → throw.</summary>
public sealed class RegistrationProcedureRegistry
{
    private readonly Dictionary<string, RegistrationProcedureDefinition> _byCode = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, IRegistrationProcedureStrategy> _strategies = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<RegistrationProcedureDefinition> _registered = new();

    public RegistrationProcedureRegistry() { }

    /// <summary>DI ctor — nhận mọi IRegistrationProcedureStrategy đã đăng ký, fail-fast nếu trùng code.</summary>
    public RegistrationProcedureRegistry(IEnumerable<IRegistrationProcedureStrategy> strategies)
    {
        foreach (var s in strategies) Register(s);
    }

    public void Register(IRegistrationProcedureStrategy strategy)
    {
        var def = strategy.Definition;
        if (_byCode.ContainsKey(def.Code))
            throw new InvalidOperationException($"Duplicate registration procedure code '{def.Code}'.");
        _byCode[def.Code] = def;
        _registered.Add(def);
        _strategies[def.Code] = strategy;
    }

    public RegistrationProcedureDefinition? ResolveByCode(string code)
        => _byCode.TryGetValue(code, out var d) ? d : null;

    public IRegistrationProcedureStrategy? ResolveStrategy(string code)
        => _strategies.TryGetValue(code, out var s) ? s : null;

    /// <summary>Resolve strategy theo (Kind, Form) — case engine dùng.</summary>
    public IRegistrationProcedureStrategy? ResolveForCase(BusinessRegistrationCase @case)
        => _registered.Count == 0 ? null
            : _strategies.Values.FirstOrDefault(s =>
                s.Definition.Kind == @case.Kind && s.Definition.Form == @case.Form);

    public IReadOnlyList<RegistrationProcedureDefinition> All => _registered;
}

/// <summary>
/// Module boundary (SRS §3.11 / D15): MỌI DI của BizReg module gom tại đây —
/// Program.cs gọi đúng 1 dòng; tách service sau này = move block này.
/// </summary>
public static class BusinessRegistrationModuleExtensions
{
    public static IServiceCollection AddBusinessRegistrationModule(this IServiceCollection services)
    {
        services.AddRegistrationProcedure<NewTnhh1Strategy>();
        services.AddRegistrationProcedure<NewTnhh2Strategy>();
        services.AddRegistrationProcedure<NewCpStrategy>();
        services.AddRegistrationProcedure<NewDntnStrategy>();
        services.AddRegistrationProcedure<NewHkdStrategy>();
        services.AddRegistrationProcedure<NewHtxStrategy>();
        // BR-6: amendment per LegalForm — biên bản theo loại hình (SRS §3.7)
        services.AddRegistrationProcedure<AmendTnhh1Strategy>();
        services.AddRegistrationProcedure<AmendTnhh2Strategy>();
        services.AddRegistrationProcedure<AmendCpStrategy>();
        services.AddRegistrationProcedure<AmendDntnStrategy>();
        services.AddRegistrationProcedure<AmendHkdStrategy>();
        services.AddRegistrationProcedure<AmendHtxStrategy>();

        services.AddSingleton(sp =>
            new RegistrationProcedureRegistry(sp.GetServices<IRegistrationProcedureStrategy>()));
        services.AddSingleton<VsicCatalog>();
        services.AddScoped<IRegistrationCaseService, RegistrationCaseService>();
        services.AddScoped<DossierPackService>();
        services.AddScoped<RegistrationMailIngestService>(sp => new RegistrationMailIngestService(
            sp.GetRequiredService<VanAn.CoreHub.Infrastructure.IVanAnDbContext>(),
            sp.GetService<IR2StorageService>(),
            sp.GetService<VanAn.CoreHub.Services.Ocr.IOcrAssistService>(),
            sp.GetRequiredService<Microsoft.Extensions.Logging.ILogger<RegistrationMailIngestService>>()));
        services.AddScoped<PostIssuanceService>(sp => new PostIssuanceService(
            sp.GetRequiredService<VanAn.CoreHub.Infrastructure.IVanAnDbContext>(),
            sp.GetRequiredService<RegistrationProcedureRegistry>(),
            sp.GetService<VanAn.CoreHub.Services.Onboarding.ITenantOnboardingService>(),
            sp.GetService<INotificationCenterService>(),
            sp.GetRequiredService<Microsoft.Extensions.Logging.ILogger<PostIssuanceService>>()));
        return services;
    }

    /// <summary>1 definition + 1 strategy (giống AddVoucherType). Strategy stateless → singleton.</summary>
    public static IServiceCollection AddRegistrationProcedure<TStrategy>(this IServiceCollection services)
        where TStrategy : class, IRegistrationProcedureStrategy
        => services.AddSingleton<IRegistrationProcedureStrategy, TStrategy>();
}
