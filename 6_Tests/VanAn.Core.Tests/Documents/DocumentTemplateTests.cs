using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using VanAn.CoreHub.Services.Documents;
using VanAn.CoreHub.Tests.TestInfrastructure;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Aggregates.DocumentAggregate;
using Xunit;

namespace VanAn.Core.Tests.Documents;

/// <summary>
/// B4 (task_ops_doc_templates): TDD render engine + lifecycle.
/// Validate đủ params trước khi render; generated append-only snapshot;
/// versioned template pick mới nhất ≤ asOf; annex merge vào skeleton.
/// </summary>
public class DocumentTemplateTests
{
    private static string Schema(params string[] requiredKeys) =>
        JsonSerializer.Serialize(requiredKeys.Select(k =>
            new { key = k, label = k, required = true }).ToArray());

    private static DocumentTemplate NewTemplate(TenantId tid, string code = "dieu-le",
        int version = 1, HtxSector sector = HtxSector.Common, string? parent = null,
        DateTime? effectiveFrom = null, string? body = null, string? schema = null) =>
        new(tid, code, $"Mẫu {code} v{version}", DocumentKind.DieuLe, version,
            effectiveFrom ?? new DateTime(2026, 1, 1), sector, parent,
            body ?? "Tên HTX: [P.1] · Vốn: [P.2]",
            schema ?? Schema("P.1", "P.2"), isPlatformDefault: true);

    // ══════════════ TemplateParamFiller — pure domain ══════════════

    [Fact]
    public void Filler_Replaces_Params_And_Hints()
    {
        var body = "Tên HTX: [P.1] · Điều kiện: [P.5 — mô tả đối tượng] · Vốn: [P.8]";
        var values = new Dictionary<string, string> { ["P.1"] = "HTX Vạn An", ["P.5"] = "hộ KD ≥3 tháng", ["P.8"] = "500tr" };

        var out_ = TemplateParamFiller.Render(body, values);

        Assert.Equal("Tên HTX: HTX Vạn An · Điều kiện: hộ KD ≥3 tháng · Vốn: 500tr", out_);
    }

    [Fact]
    public void Filler_Missing_Lists_Required_Keys()
    {
        var missing = TemplateParamFiller.MissingParams(
            Schema("P.1", "P.7", "P.10"),
            new Dictionary<string, string> { ["P.1"] = "x", ["P.7"] = "  " });

        Assert.Equal(new[] { "P.7", "P.10" }, missing);
    }

    [Fact]
    public void Filler_NonRequired_LeftInPlace_WhenEmpty()
    {
        var schema = JsonSerializer.Serialize(new[]
        {
            new { key = "P.1", label = "x", required = true },
            new { key = "P.16", label = "y", required = false }
        });
        var body = "A: [P.1] · B: [P.16]";

        var out_ = TemplateParamFiller.Render(body, new Dictionary<string, string> { ["P.1"] = "v" });

        Assert.Equal("A: v · B: [P.16]", out_);
        Assert.Empty(TemplateParamFiller.MissingParams(schema,
            new Dictionary<string, string> { ["P.1"] = "v" }));
    }

    [Fact]
    public void Filler_MergeAnnex_Appends_Section()
    {
        var merged = TemplateParamFiller.MergeAnnex("SKELETON", "ANNEX NN");

        Assert.Equal("SKELETON\n\n---\n\n# PHỤ LỤC — ĐẶC THÙ NGÀNH\n\nANNEX NN", merged);
    }

    // ══════════════ Service — resolve + render + persist ══════════════

    private static DocumentTemplateService NewSvc(TestContextScope scope) =>
        new(scope.Context, NullLogger<DocumentTemplateService>.Instance);

    [Fact]
    public async Task Resolve_Picks_Latest_Effective_Version()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var tid = new TenantId(Guid.NewGuid());
        scope.Context.DocumentTemplates.Add(NewTemplate(TenantId.Empty, "dieu-le", 1,
            effectiveFrom: new DateTime(2026, 1, 1)));
        scope.Context.DocumentTemplates.Add(NewTemplate(TenantId.Empty, "dieu-le", 2,
            effectiveFrom: new DateTime(2026, 6, 1)));
        scope.Context.DocumentTemplates.Add(NewTemplate(TenantId.Empty, "dieu-le", 3,
            effectiveFrom: new DateTime(2027, 1, 1)));
        await scope.Context.SaveChangesAsync();
        var svc = NewSvc(scope);

        var t = await svc.ResolveAsync("dieu-le", new DateTime(2026, 8, 1));

        Assert.Equal(2, t!.Version);
    }

    [Fact]
    public async Task Render_MissingParams_Throws_Listing_Keys()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var htx = new TenantId(Guid.NewGuid());
        var tpl = NewTemplate(TenantId.Empty);
        scope.Context.DocumentTemplates.Add(tpl);
        await scope.Context.SaveChangesAsync();
        var svc = NewSvc(scope);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            svc.RenderAsync(htx.Value, tpl.Id,
                new Dictionary<string, string> { ["P.1"] = "HTX A" }, null, null));

        Assert.Contains("P.2", ex.Message);
    }

    [Fact]
    public async Task Render_Saves_Generated_Snapshot_AppendOnly()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var htx = new TenantId(Guid.NewGuid());
        var tpl = NewTemplate(TenantId.Empty);
        scope.Context.DocumentTemplates.Add(tpl);
        await scope.Context.SaveChangesAsync();
        var svc = NewSvc(scope);
        var userId = Guid.NewGuid();

        var doc = await svc.RenderAsync(htx.Value, tpl.Id,
            new Dictionary<string, string> { ["P.1"] = "HTX A", ["P.2"] = "200tr" },
            sourceRef: "RES:abc", generatedByUserId: userId);

        Assert.Equal(tpl.Version, doc.TemplateVersion);
        Assert.Equal("RES:abc", doc.SourceRef);
        Assert.Equal(userId, doc.GeneratedByUserId);
        Assert.Equal("Tên HTX: HTX A · Vốn: 200tr", doc.RenderedMarkdown);
        Assert.Equal(64, doc.RenderedHash.Length); // sha256 hex
        var saved = await scope.Context.GeneratedDocuments.IgnoreQueryFilters().SingleAsync();
        Assert.Equal(doc.Id, saved.Id);
        Assert.Equal(htx, saved.TenantId);
    }

    [Fact]
    public async Task Render_WithSector_Merges_Annex()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var htx = new TenantId(Guid.NewGuid());
        var skeleton = NewTemplate(TenantId.Empty, "dieu-le", schema: Schema("P.1"));
        var annex = NewTemplate(TenantId.Empty, "dieu-le-nn", sector: HtxSector.Agriculture,
            parent: "dieu-le", body: "Góp vốn bằng quyền sử dụng đất: [P.6]", schema: Schema("P.6"));
        scope.Context.DocumentTemplates.AddRange(skeleton, annex);
        await scope.Context.SaveChangesAsync();
        var svc = NewSvc(scope);

        var doc = await svc.RenderAsync(htx.Value, skeleton.Id,
            new Dictionary<string, string> { ["P.1"] = "HTX A", ["P.6"] = "5000m2" },
            sourceRef: null, generatedByUserId: null, annexSector: HtxSector.Agriculture);

        Assert.Contains("PHỤ LỤC — ĐẶC THÙ NGÀNH", doc.RenderedMarkdown);
        Assert.Contains("Góp vốn bằng quyền sử dụng đất: 5000m2", doc.RenderedMarkdown);
    }

    [Fact]
    public async Task Render_Rejects_NonPlatform_Template_Of_OtherTenant()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var other = new TenantId(Guid.NewGuid());
        var htx = new TenantId(Guid.NewGuid());
        var tpl = new DocumentTemplate(other, "priv", "Mẫu riêng", DocumentKind.HopDong, 1,
            new DateTime(2026, 1, 1), HtxSector.Common, null, "body [P.1]",
            Schema("P.1"), isPlatformDefault: false);
        scope.Context.DocumentTemplates.Add(tpl);
        await scope.Context.SaveChangesAsync();
        var svc = NewSvc(scope);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            svc.RenderAsync(htx.Value, tpl.Id,
                new Dictionary<string, string> { ["P.1"] = "x" }, null, null));
    }

    [Fact]
    public async Task Clone_Creates_Tenant_Owned_Copy()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var htx = new TenantId(Guid.NewGuid());
        var tpl = NewTemplate(TenantId.Empty);
        scope.Context.DocumentTemplates.Add(tpl);
        await scope.Context.SaveChangesAsync();
        var svc = NewSvc(scope);

        var clone = await svc.CloneAsync(htx.Value, tpl.Id, "Mẫu HTX A tùy chỉnh");

        Assert.Equal(htx, clone.TenantId);
        Assert.False(clone.IsPlatformDefault);
        Assert.Equal(tpl.BodyMarkdown, clone.BodyMarkdown);
        Assert.Equal(tpl.Code, clone.Code);
    }
}
