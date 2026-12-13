using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using VanAn.CoreHub.Infrastructure;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Aggregates.DocumentAggregate;

namespace VanAn.CoreHub.Services.Documents;

/// <summary>
/// B4: render văn bản từ mẫu tham số. Quyền: mẫu platform (IsPlatformDefault, TenantId=Empty)
/// đọc được bởi mọi HTX; mẫu clone riêng chỉ đúng tenant đó dùng. Render trước khi validate
/// đủ required params — thiếu → throw liệt kê keys. Annex sector merge vào skeleton trước
/// khi fill (params annex cũng qua validate). Mọi query IgnoreQueryFilters — admin surface.
/// </summary>
public sealed class DocumentTemplateService
{
    private readonly IVanAnDbContext _db;
    private readonly ILogger<DocumentTemplateService> _logger;

    public DocumentTemplateService(IVanAnDbContext db, ILogger<DocumentTemplateService> logger)
    {
        _db = db;
        _logger = logger;
    }

    /// <summary>Mẫu platform mới nhất còn hiệu lực tại asOf theo Code.</summary>
    public async Task<DocumentTemplate?> ResolveAsync(string code, DateTime asOf, CancellationToken ct = default)
        => await _db.DocumentTemplates.IgnoreQueryFilters()
            .Where(t => t.Code == code && t.IsPlatformDefault && t.IsActive && t.EffectiveFrom <= asOf)
            .OrderByDescending(t => t.Version)
            .FirstOrDefaultAsync(ct);

    /// <summary>
    /// Danh sách mẫu platform active — CHỈ skeleton/độc lập (ParentCode == null; annex
    /// không bao giờ list vì chỉ merge qua RenderAsync). DOCLIB-D1: scope filter theo
    /// loại hình pháp lý (null = tất cả).
    /// </summary>
    public async Task<List<DocumentTemplate>> ListPlatformAsync(
        HtxSector? sector = null, LegalFormScope? scope = null, CancellationToken ct = default)
        => await _db.DocumentTemplates.IgnoreQueryFilters()
            .Where(t => t.IsPlatformDefault && t.IsActive && t.ParentCode == null
                && (sector == null || t.Sector == HtxSector.Common || t.Sector == sector)
                && (scope == null || (t.Scope & scope.Value) != 0))
            .OrderBy(t => t.Kind).ThenBy(t => t.Code).ThenByDescending(t => t.Version)
            .ToListAsync(ct);

    /// <summary>Mẫu clone riêng của tenant.</summary>
    public async Task<List<DocumentTemplate>> ListTenantClonesAsync(Guid tenantId, CancellationToken ct = default)
        => await _db.DocumentTemplates.IgnoreQueryFilters()
            .Where(t => !t.IsPlatformDefault && t.IsActive && t.TenantId == new TenantId(tenantId))
            .OrderBy(t => t.Code)
            .ToListAsync(ct);

    /// <summary>Clone mẫu platform thành bản riêng của HTX (Q1: clone được, không sửa gốc).</summary>
    public async Task<DocumentTemplate> CloneAsync(Guid tenantId, Guid templateId, string newName, CancellationToken ct = default)
    {
        var src = await _db.DocumentTemplates.IgnoreQueryFilters()
            .FirstOrDefaultAsync(t => t.Id == templateId, ct)
            ?? throw new InvalidOperationException($"Template {templateId} not found.");
        if (!src.IsPlatformDefault)
            throw new InvalidOperationException("Only platform-default templates can be cloned.");
        if (src.ParentCode is not null)
            throw new InvalidOperationException(
                $"Template {src.Code} is a sector annex — clone skeleton, không clone annex.");

        var clone = new DocumentTemplate(new TenantId(tenantId), src.Code,
            string.IsNullOrWhiteSpace(newName) ? $"{src.Name} (bản {tenantId:N[..8]})" : newName,
            src.Kind, src.Version, DateTime.UtcNow, src.Sector, src.ParentCode,
            src.BodyMarkdown, src.ParamSchemaJson, src.Scope, isPlatformDefault: false);
        _db.DocumentTemplates.Add(clone);
        await _db.SaveChangesAsync(ct);
        _logger.LogInformation("Template {Code} cloned for tenant {Tenant}", src.Code, tenantId);
        return clone;
    }

    /// <summary>
    /// Render template → GeneratedDocument snapshot append-only.
    /// annexSector: khi set, merge annex (ParentCode=template.Code, sector khớp, effective ≤ now).
    /// </summary>
    public async Task<GeneratedDocument> RenderAsync(
        Guid tenantId, Guid templateId,
        IReadOnlyDictionary<string, string> values,
        string? sourceRef, Guid? generatedByUserId,
        HtxSector? annexSector = null, CancellationToken ct = default)
    {
        var tpl = await _db.DocumentTemplates.IgnoreQueryFilters()
            .FirstOrDefaultAsync(t => t.Id == templateId, ct)
            ?? throw new InvalidOperationException($"Template {templateId} not found.");

        var tid = new TenantId(tenantId);
        if (!tpl.IsPlatformDefault && tpl.TenantId != tid)
            throw new InvalidOperationException($"Template {templateId} is private to another tenant.");
        if (tpl.ParentCode is not null)
            throw new InvalidOperationException(
                $"Template {tpl.Code} is a sector annex — chỉ merge vào skeleton qua annexSector, không render độc lập.");

        var body = tpl.BodyMarkdown;
        var schema = tpl.ParamSchemaJson;
        if (annexSector is { } sector && sector != HtxSector.Common && tpl.ParentCode == null)
        {
            var annex = await _db.DocumentTemplates.IgnoreQueryFilters()
                .Where(t => t.IsPlatformDefault && t.IsActive
                    && t.ParentCode == tpl.Code && t.Sector == sector && t.EffectiveFrom <= DateTime.UtcNow)
                .OrderByDescending(t => t.Version)
                .FirstOrDefaultAsync(ct);
            if (annex != null)
            {
                body = TemplateParamFiller.MergeAnnex(body, annex.BodyMarkdown);
                schema = MergeSchemas(schema, annex.ParamSchemaJson);
            }
        }

        var missing = TemplateParamFiller.MissingParams(schema, values);
        if (missing.Count > 0)
            throw new InvalidOperationException($"Missing required params: {string.Join(", ", missing)}");

        var rendered = TemplateParamFiller.Render(body, values);
        var doc = GeneratedDocument.Create(tid, tpl, tpl.Name,
            JsonSerializer.Serialize(values), sourceRef, rendered, generatedByUserId);
        _db.GeneratedDocuments.Add(doc);
        await _db.SaveChangesAsync(ct);
        _logger.LogInformation("Rendered template {Code} v{Ver} → doc {DocId} tenant {Tenant}",
            tpl.Code, tpl.Version, doc.Id, tenantId);
        return doc;
    }

    /// <summary>Danh sách văn bản đã sinh của tenant (mới nhất trước).</summary>
    public async Task<List<GeneratedDocument>> ListGeneratedAsync(Guid tenantId, CancellationToken ct = default)
        => await _db.GeneratedDocuments.IgnoreQueryFilters()
            .Where(g => g.TenantId == new TenantId(tenantId))
            .OrderByDescending(g => g.GeneratedAt)
            .ToListAsync(ct);

    /// <summary>Lấy 1 văn bản đã sinh — kiểm ownership tenant.</summary>
    public async Task<GeneratedDocument?> GetGeneratedAsync(Guid tenantId, Guid docId, CancellationToken ct = default)
        => await _db.GeneratedDocuments.IgnoreQueryFilters()
            .FirstOrDefaultAsync(g => g.Id == docId && g.TenantId == new TenantId(tenantId), ct);

    private static string MergeSchemas(string a, string b)
    {
        var specs = TemplateParamFiller.ParseSchema(a)
            .Concat(TemplateParamFiller.ParseSchema(b))
            .GroupBy(p => p.Key)
            .Select(g => new
            {
                key = g.Key,
                label = g.First().Label,
                required = g.Any(p => p.Required),
                source = g.Select(p => p.Source).FirstOrDefault(s => s != null)
            })
            .ToList();
        return JsonSerializer.Serialize(specs);
    }
}
