using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using VanAn.CoreHub.Infrastructure;
using VanAn.CoreHub.Services.Documents;
using VanAn.Shared.Domain.Aggregates.BusinessRegistrationAggregate;
using VanAn.Shared.Domain.Aggregates.DocumentAggregate;
using VanAn.Shared.Domain.Common;

namespace VanAn.CoreHub.Services.BusinessRegistration;

/// <summary>
/// BR-3: sinh bộ hồ sơ in-sẵn — strategy → DossierTemplateCodes → DocumentTemplateService
/// .ResolveAsync/RenderAsync → GeneratedDocument append-only theo pack version
/// (SourceRef "BRC:{caseId}:{version}"). Guard MissingParams=0 trước khi render (FR-06);
/// SubmissionMode.Service auto thêm DKDN_UYQUYEN (FR-21). Metering feature.bizreg.dossier
/// MeterOnly fire-and-forget — throw cũng không chặn generate (G9).
/// </summary>
public sealed class DossierPackService
{
    private readonly IVanAnDbContext _db;
    private readonly RegistrationProcedureRegistry _registry;
    private readonly DocumentTemplateService _templates;
    private readonly VsicCatalog _vsic;
    private readonly ILogger<DossierPackService> _logger;
    private readonly IMeteringClient? _metering;

    public DossierPackService(IVanAnDbContext db, RegistrationProcedureRegistry registry,
        DocumentTemplateService templates, VsicCatalog vsic,
        ILogger<DossierPackService> logger, IMeteringClient? metering = null)
    {
        _db = db; _registry = registry; _templates = templates;
        _vsic = vsic; _logger = logger; _metering = metering;
    }

    /// <summary>
    /// Map param ngữ nghĩa → positional P.N: schema label = tên key trong named dict
    /// (quy ước BizRegTemplateCatalog). Param thiếu label → giữ nguyên để MissingParams bắt.
    /// </summary>
    /// <summary>BR-12: alias key → label nguồn trong named params (shared blocks biểu mẫu).</summary>
    private static readonly (string Alias, string Label)[] ParamAliases =
    {
        ("P.SDT", "sdt_lien_he"), ("P.EMAIL", "email_lien_he"),
        ("P.NGANHNGHE", "nganh_nghe_ds"), ("P.DDPL", "dai_dien_phap_luat"),
        ("P.NGAYTHANG", "ngay_thang"),
    };

    public static IReadOnlyDictionary<string, string> MapParams(
        string paramSchemaJson, IReadOnlyDictionary<string, string> namedParams)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var spec in TemplateParamFiller.ParseSchema(paramSchemaJson))
            if (namedParams.TryGetValue(spec.Label, out var v))
                map[spec.Key] = v;
        return map;
    }

    /// <summary>Sinh pack mới — fail-fast khi profile invalid hoặc thiếu required params.</summary>
    public async Task<IReadOnlyList<GeneratedDocument>> GeneratePackAsync(
        Guid caseId, Guid? generatedByUserId, CancellationToken ct = default)
    {
        await BizRegTemplateCatalog.EnsureSeededAsync(_db, ct);

        var @case = await _db.BusinessRegistrationCases.IgnoreQueryFilters()
            .FirstOrDefaultAsync(c => c.Id == caseId, ct)
            ?? throw new InvalidOperationException($"Case {caseId} not found.");
        var members = await _db.BusinessRegistrationCaseMembers.IgnoreQueryFilters()
            .Where(m => m.CaseId == caseId && !m.IsDeleted).ToListAsync(ct);
        var docs = await _db.BusinessRegistrationCaseDocuments.IgnoreQueryFilters()
            .Where(d => d.CaseId == caseId && !d.IsDeleted).ToListAsync(ct);

        var strategy = _registry.ResolveForCase(@case)
            ?? throw new InvalidOperationException($"No strategy for ({@case.Kind},{@case.Form}).");
        var profile = CaseProfileData.TryParse(@case.ProfileJson) ?? new CaseProfileData();

        var errors = strategy.ValidateProfile(profile, members, docs);
        if (errors.Count > 0)
            throw new InvalidOperationException(
                $"Hồ sơ chưa hợp lệ — không thể sinh pack: {string.Join("; ", errors)}");

        var templateCodes = strategy.Definition.DossierTemplateCodes.ToList();
        if (@case.SubMode == BusinessRegistrationCase.SubmissionMode.Service
            && !templateCodes.Contains("DKDN_UYQUYEN", StringComparer.OrdinalIgnoreCase))
            templateCodes.Add("DKDN_UYQUYEN");

        var named = strategy.BuildTemplateParams(@case, members);

        // Pre-validate: resolve + MissingParams cho TẤT CẢ mẫu trước khi render bất kỳ cái nào.
        var resolved = new List<(DocumentTemplate Tpl, IReadOnlyDictionary<string, string> Values)>();
        foreach (var code in templateCodes.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var tpl = await _templates.ResolveAsync(code, DateTime.UtcNow, ct)
                ?? throw new InvalidOperationException($"Template platform '{code}' chưa được seed.");
            var mapped = new Dictionary<string, string>(MapParams(tpl.ParamSchemaJson, named), StringComparer.OrdinalIgnoreCase);
            // BR-12: alias keys cho shared blocks trong mẫu biểu chính thức
            // ([P.SDT], [P.EMAIL], [P.NGANHNGHE], [P.DDPL], [P.NGAYTHANG], [P.NAM]).
            foreach (var (alias, label) in ParamAliases)
                if (named.TryGetValue(label, out var av) && !string.IsNullOrWhiteSpace(av))
                    mapped[alias] = av;
            mapped["P.NAM"] = DateTime.UtcNow.Year.ToString();
            var missing = TemplateParamFiller.MissingParams(tpl.ParamSchemaJson, mapped);
            if (missing.Count > 0)
                throw new InvalidOperationException(
                    $"Thiếu params cho mẫu {code}: {string.Join(", ", missing)}");
            resolved.Add((tpl, mapped));
        }

        var version = await NextPackVersionAsync(caseId, ct);
        var sourceRef = $"BRC:{caseId}:{version}";
        var result = new List<GeneratedDocument>(resolved.Count);
        foreach (var (tpl, values) in resolved)
            result.Add(await _templates.RenderAsync(
                PlatformIds.PlatformTenant, tpl.Id, values, sourceRef, generatedByUserId, ct: ct));

        // Transition → PackGenerated khi state machine cho phép (Draft vẫn preview được).
        if (@case.CanTransitionTo(BusinessRegistrationCase.CaseStatus.PackGenerated))
        {
            var history = @case.TransitionTo(BusinessRegistrationCase.CaseStatus.PackGenerated,
                note: $"Sinh pack v{version}", byUserId: generatedByUserId, source: "dossier-pack");
            @case.MarkDossierVersion($"v{version}");
            _db.BusinessRegistrationCaseStatusHistories.Add(history);
            await _db.SaveChangesAsync(ct);
        }

        MeterPack(@case.Id, version, generatedByUserId);
        _logger.LogInformation("Dossier pack v{V} generated for case {Case}: {N} docs",
            version, caseId, result.Count);
        return result;
    }

    /// <summary>Danh sách văn bản đã sinh của case (mọi version, mới nhất trước).</summary>
    public async Task<IReadOnlyList<GeneratedDocument>> ListPackAsync(Guid caseId, CancellationToken ct = default)
        => await _db.GeneratedDocuments.IgnoreQueryFilters()
            .Where(g => g.SourceRef != null && g.SourceRef.StartsWith($"BRC:{caseId}:"))
            .OrderByDescending(g => g.GeneratedAt)
            .ToListAsync(ct);

    public async Task<GeneratedDocument?> GetPackDocumentAsync(Guid caseId, Guid docId, CancellationToken ct = default)
        => await _db.GeneratedDocuments.IgnoreQueryFilters()
            .FirstOrDefaultAsync(g => g.Id == docId
                && g.SourceRef != null && g.SourceRef.StartsWith($"BRC:{caseId}:"), ct);

    /// <summary>Code mẫu của doc → tra flag pendingLegalReview để in watermark.</summary>
    public async Task<string?> TemplateCodeOfAsync(Guid docId, CancellationToken ct = default)
    {
        var doc = await _db.GeneratedDocuments.IgnoreQueryFilters()
            .FirstOrDefaultAsync(g => g.Id == docId, ct);
        if (doc == null) return null;
        var tpl = await _db.DocumentTemplates.IgnoreQueryFilters()
            .FirstOrDefaultAsync(t => t.Id == doc.TemplateId, ct);
        return tpl?.Code;
    }

    private async Task<int> NextPackVersionAsync(Guid caseId, CancellationToken ct)
    {
        var refs = await _db.GeneratedDocuments.IgnoreQueryFilters()
            .Where(g => g.SourceRef != null && g.SourceRef.StartsWith($"BRC:{caseId}:"))
            .Select(g => g.SourceRef!).ToListAsync(ct);
        var max = refs
            .Select(r => int.TryParse(r.Split(':').LastOrDefault(), out var v) ? v : 0)
            .DefaultIfEmpty(0).Max();
        return max + 1;
    }

    private void MeterPack(Guid caseId, int version, Guid? userId)
    {
        if (_metering is null) return;
        try
        {
            _ = _metering.RecordUsageAsync(new MeteringUsageEvent(
                PlatformIds.PlatformTenant, "feature.bizreg.dossier", 1, "module-month",
                DateTime.UtcNow, $"bizreg-pack:{caseId}:v{version}",
                RequestedBy: userId?.ToString(),
                TaskRef: caseId.ToString(),
                MetadataJson: $"{{\"packVersion\":{version}}}"),
                ct: CancellationToken.None);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "bizreg.dossier metering failed for case {Case} — skipped (fail-safe)", caseId);
        }
    }
}
