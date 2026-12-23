using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using VanAn.Shared.Domain.Common;

namespace VanAn.Shared.Domain.Aggregates.DocumentAggregate;

/// <summary>Loại văn bản mẫu HTX + ĐKDN (BR-1: values 6+ cho mẫu đăng ký kinh doanh).</summary>
public enum DocumentKind
{
    DieuLe = 1,
    NghiQuyet = 2,
    QuyetDinh = 3,
    BienBan = 4,
    HopDong = 5,
    GiayDeNghiDangKy = 6,   // Giấy đề nghị đăng ký DN/HKD/HTX
    DanhSachChuThe = 7,     // DS thành viên / cổ đông SL / CSHL / thành viên HTX
    ThongBaoThayDoi = 8,    // Thông báo thay đổi nội dung ĐKDN/ĐKHKD
    GiayUyQuyen = 9,        // Giấy ủy quyền (nộp hồ sơ / chủ hộ đại diện)
    ChuongTrinhHoatDong = 10, // Chương trình dự kiến hoạt động (HTX)
    HuongDanNop = 11        // Hướng dẫn nộp + checklist (nội bộ platform)
}

/// <summary>Sector annex — Common = khung chung, còn lại = phụ lục ngành.</summary>
public enum HtxSector
{
    Common = 0,
    TradeService = 1,
    Agriculture = 2,
    SmallIndustry = 3
}

/// <summary>
/// DOCLIB-D1: loại hình pháp lý mà mẫu văn bản áp dụng. Flags — một mẫu có thể
/// dùng cho nhiều loại hình (vd giấy ủy quyền, TB thay đổi). Bit position =
/// giá trị BusinessRegistrationCase.LegalForm → map trực tiếp 1 &lt;&lt; (int)form.
/// </summary>
[Flags]
public enum LegalFormScope
{
    None = 0,
    TnhhOneMember = 1,
    TnhhMultiMember = 2,
    JointStock = 4,
    PrivateEnterprise = 8,
    HouseholdBusiness = 16,
    Cooperative = 32,
    All = 63
}

/// <summary>
/// B4: văn bản mẫu có tham số (điều lệ/nghị quyết/…). Versioned theo EffectiveFrom
/// (pattern HtxDistributionConfig) — văn bản đã sinh giữ đúng nội dung lúc sinh.
/// BodyMarkdown chứa placeholder [P.x] hoặc [P.x — gợi ý]; ParamSchemaJson định nghĩa
/// params bắt buộc. IsPlatformDefault = mẫu gốc platform (read-only, HTX chỉ clone).
/// Annex = template có ParentCode → merge vào skeleton khi render.
/// </summary>
public class DocumentTemplate : BaseEntity, IMustHaveTenant
{
    public string Code { get; private set; } = string.Empty;
    public string Name { get; private set; } = string.Empty;
    public DocumentKind Kind { get; private set; }
    public int Version { get; private set; }
    public DateTime EffectiveFrom { get; private set; }
    public HtxSector Sector { get; private set; }
    /// <summary>Code của skeleton mà annex này merge vào (null = skeleton/mẫu độc lập).</summary>
    public string? ParentCode { get; private set; }
    public string BodyMarkdown { get; private set; } = string.Empty;
    /// <summary>[{"key":"P.1","label":"Tên HTX","required":true,"source":"tenant.name"}] — source optional (DOCLIB-D1).</summary>
    public string ParamSchemaJson { get; private set; } = "[]";
    /// <summary>Loại hình pháp lý mẫu này áp dụng (DOCLIB-D1). All = dùng chung mọi loại hình.</summary>
    public LegalFormScope Scope { get; private set; } = LegalFormScope.All;
    public bool IsPlatformDefault { get; private set; }
    public bool IsActive { get; private set; } = true;

    protected DocumentTemplate() { }

    public DocumentTemplate(TenantId tenantId, string code, string name, DocumentKind kind,
        int version, DateTime effectiveFrom, HtxSector sector, string? parentCode,
        string bodyMarkdown, string paramSchemaJson, LegalFormScope scope, bool isPlatformDefault)
        : base(tenantId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(code);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentException.ThrowIfNullOrWhiteSpace(bodyMarkdown);
        if (version <= 0) throw new ArgumentOutOfRangeException(nameof(version));
        if (scope == LegalFormScope.None) throw new ArgumentOutOfRangeException(nameof(scope));
        if (sector == HtxSector.Common && parentCode != null)
            throw new ArgumentException("Common skeleton cannot have ParentCode", nameof(parentCode));
        if (sector != HtxSector.Common && parentCode == null)
            throw new ArgumentException("Sector annex must link to a ParentCode", nameof(parentCode));

        Code = code;
        Name = name;
        Kind = kind;
        Version = version;
        EffectiveFrom = effectiveFrom;
        Sector = sector;
        ParentCode = parentCode;
        BodyMarkdown = bodyMarkdown;
        ParamSchemaJson = paramSchemaJson;
        Scope = scope;
        IsPlatformDefault = isPlatformDefault;
    }

    /// <summary>Mẫu áp dụng cho loại hình này không (in-memory check; LINQ filter theo int).</summary>
    public bool AppliesTo(LegalFormScope form) => (Scope & form) != 0;

    /// <summary>DOCLIB-D1: backfill scope cho row đã tồn tại (seed idempotent).</summary>
    public void SetScope(LegalFormScope scope)
    {
        if (scope == LegalFormScope.None) throw new ArgumentOutOfRangeException(nameof(scope));
        if (Scope == scope) return;
        Scope = scope;
        UpdateAudit();
    }

    /// <summary>DOCLIB-D1: cập nhật schema params (vd thêm source keys) — chỉ platform maintenance.</summary>
    public void SetParamSchema(string paramSchemaJson)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(paramSchemaJson);
        if (ParamSchemaJson == paramSchemaJson) return;
        ParamSchemaJson = paramSchemaJson;
        UpdateAudit();
    }

    public void SetActive(bool active)
    {
        IsActive = active;
        UpdateAudit();
    }
}

/// <summary>
/// B4: văn bản đã sinh — append-only audit. RenderedMarkdown + RenderedHash là snapshot
/// nội dung lúc sinh (docx regenerate từ markdown này, không re-render theo mẫu mới).
/// </summary>
public class GeneratedDocument : BaseEntity, IMustHaveTenant
{
    public Guid TemplateId { get; private set; }
    public int TemplateVersion { get; private set; }
    public string Title { get; private set; } = string.Empty;
    public string ParamsJson { get; private set; } = "{}";
    /// <summary>Nghiệp vụ nguồn — vd "RES:{resolutionId}" khi sinh từ nghị quyết phân phối.</summary>
    public string? SourceRef { get; private set; }
    public string RenderedMarkdown { get; private set; } = string.Empty;
    public string RenderedHash { get; private set; } = string.Empty;
    public Guid? GeneratedByUserId { get; private set; }
    public DateTime GeneratedAt { get; private set; }

    protected GeneratedDocument() { }

    private GeneratedDocument(TenantId tenantId) : base(tenantId) { }

    public static GeneratedDocument Create(TenantId tenantId, DocumentTemplate template,
        string title, string paramsJson, string? sourceRef, string renderedMarkdown,
        Guid? generatedByUserId)
    {
        ArgumentNullException.ThrowIfNull(template);
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        ArgumentException.ThrowIfNullOrWhiteSpace(renderedMarkdown);

        return new GeneratedDocument(tenantId)
        {
            TemplateId = template.Id,
            TemplateVersion = template.Version,
            Title = title,
            ParamsJson = paramsJson,
            SourceRef = sourceRef,
            RenderedMarkdown = renderedMarkdown,
            RenderedHash = ComputeHash(renderedMarkdown),
            GeneratedByUserId = generatedByUserId,
            GeneratedAt = DateTime.UtcNow
        };
    }

    private static string ComputeHash(string content)
        => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(content))).ToLowerInvariant();
}

/// <summary>
/// B4: param filler — domain pure. Placeholder dạng [P.x] hoặc [P.x — gợi ý]
/// được thay bằng giá trị điền. Validate đủ params trước khi render —
/// thiếu → liệt kê params thiếu, không render nửa vời.
/// </summary>
public static partial class TemplateParamFiller
{
    public sealed record ParamSpec(string Key, string Label, bool Required, string? Source = null);

    public static IReadOnlyList<ParamSpec> ParseSchema(string schemaJson)
    {
        if (string.IsNullOrWhiteSpace(schemaJson)) return Array.Empty<ParamSpec>();
        using var doc = JsonDocument.Parse(schemaJson);
        var list = new List<ParamSpec>();
        foreach (var el in doc.RootElement.EnumerateArray())
        {
            var key = el.GetProperty("key").GetString()!;
            var label = el.TryGetProperty("label", out var l) ? l.GetString() ?? key : key;
            var required = el.TryGetProperty("required", out var r) && r.GetBoolean();
            var source = el.TryGetProperty("source", out var s) ? s.GetString() : null;
            list.Add(new ParamSpec(key, label, required, source));
        }
        return list;
    }

    /// <summary>Trả danh sách key params bắt buộc còn thiếu/rỗng.</summary>
    public static IReadOnlyList<string> MissingParams(
        string schemaJson, IReadOnlyDictionary<string, string> values)
        => ParseSchema(schemaJson)
            .Where(p => p.Required && (!values.TryGetValue(p.Key, out var v) || string.IsNullOrWhiteSpace(v)))
            .Select(p => p.Key)
            .ToList();

    /// <summary>
    /// Render body: thay mọi placeholder [P.x] / [P.x — gợi ý] bằng value.
    /// Placeholder không có trong schema nhưng có trong body cũng được thay nếu có value.
    /// Placeholder còn sót lại sau render (không required nhưng không điền) → giữ nguyên.
    /// </summary>
    public static string Render(string bodyMarkdown, IReadOnlyDictionary<string, string> values)
        => PlaceholderRegex().Replace(bodyMarkdown, m =>
        {
            var key = $"P.{m.Groups[1].Value}";
            return values.TryGetValue(key, out var v) && !string.IsNullOrWhiteSpace(v) ? v : m.Value;
        });

    /// <summary>Merge sector annex vào cuối skeleton dưới heading Phụ lục.</summary>
    public static string MergeAnnex(string skeletonBody, string annexBody)
        => $"{skeletonBody}\n\n---\n\n# PHỤ LỤC — ĐẶC THÙ NGÀNH\n\n{annexBody}";

    // BR-12: key hỗ trợ cả alias chữ hoa (P.SDT, P.NGAYTHANG…) bên cạnh positional P.1..
    // Alias dùng cho khối văn bản chia sẻ giữa nhiều mẫu (BizRegTemplateCatalog shared blocks).
    [GeneratedRegex(@"\[P\.([A-Z0-9]+)(?:\s*[—\-][^\]]*)?\]")]
    private static partial Regex PlaceholderRegex();
}
