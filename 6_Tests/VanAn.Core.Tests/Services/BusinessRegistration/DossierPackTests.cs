using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using VanAn.Core.Tests.Helpers;
using VanAn.CoreHub.Infrastructure;
using VanAn.CoreHub.Tests.TestInfrastructure;
using VanAn.CoreHub.Services.BusinessRegistration;
using VanAn.CoreHub.Services.Documents;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Common;
using VanAn.Shared.Domain.Aggregates.BusinessRegistrationAggregate;
using VanAn.Shared.Domain.Aggregates.DocumentAggregate;
using Xunit;
using CaseStatus = VanAn.Shared.Domain.Aggregates.BusinessRegistrationAggregate.BusinessRegistrationCase.CaseStatus;
using LegalForm = VanAn.Shared.Domain.Aggregates.BusinessRegistrationAggregate.BusinessRegistrationCase.LegalForm;
using CaseKind = VanAn.Shared.Domain.Aggregates.BusinessRegistrationAggregate.BusinessRegistrationCase.CaseKind;
using SubmissionMode = VanAn.Shared.Domain.Aggregates.BusinessRegistrationAggregate.BusinessRegistrationCase.SubmissionMode;

namespace VanAn.Core.Tests.Services.BusinessRegistration;

/// <summary>
/// BR-3 TDD: BizRegTemplateCatalog seed + DossierPackService (MissingParams guard,
/// append-only versions, Service→UYQUYEN, metering fire-and-forget) + MiniMarkdownRenderer.
/// </summary>
public class DossierPackTests
{
    // ── Helpers ────────────────────────────────────────────────────────────

    private static BusinessRegistrationCase NewCase(
        LegalForm form = LegalForm.TnhhOneMember,
        SubmissionMode mode = SubmissionMode.Owner)
    {
        var c = BusinessRegistrationCase.Create(CaseKind.NewRegistration, form, mode, null);
        c.SetMailAlias($"dkkd.vanan+brc{c.Id.ToString("N")[..8]}@gmail.com");
        return c;
    }

    private static CaseMember Member(BusinessRegistrationCase c, string name,
        bool legalRep = false, bool beneficial = false, decimal? capital = null, decimal? pct = null)
    {
        var m = CaseMember.Create(c, name, legalRep, beneficial);
        m.Update(name, "012345678901", "HN", capital, pct, legalRep, beneficial);
        return m;
    }

    private static CaseProfileData ValidProfile(decimal? capital = 500_000_000m) => new()
    {
        ProposedNames = new List<string> { "Công ty ABC", "Công ty XYZ" },
        HeadquartersAddress = "123 Đường X, Hà Nội",
        CharterCapital = capital,
        VsicCodes = new List<string> { "4711" },
        LegalRepresentativeName = "Nguyen Van A",
        ContactPhone = "0901234567",
        ContactEmail = "a@b.c"
    };

    private static IServiceProvider ModuleSp(VanAnDbContext? db = null)
    {
        var sc = new ServiceCollection().AddLogging().AddBusinessRegistrationModule();
        return sc.BuildServiceProvider();
    }

    private static async Task<BusinessRegistrationCase> SeedCaseWithMembersAsync(
        VanAnDbContext db, LegalForm form, int memberCount, SubmissionMode mode = SubmissionMode.Owner,
        string? profileJson = null)
    {
        var c = NewCase(form, mode);
        c.UpdateProfileJson(profileJson ?? System.Text.Json.JsonSerializer.Serialize(
            ValidProfile(memberCount * 100_000_000m)));
        for (var i = 0; i < memberCount; i++)
        {
            db.BusinessRegistrationCaseMembers.Add(Member(c, $"Member {i}",
                legalRep: i == 0, beneficial: i == 0,
                capital: 100_000_000m, pct: 100m / memberCount));
        }
        db.BusinessRegistrationCases.Add(c);
        await db.SaveChangesAsync();
        return c;
    }

    private static DossierPackService NewPackService(VanAnDbContext db, IMeteringClient? metering = null)
        => new(db,
            ModuleSp().GetRequiredService<RegistrationProcedureRegistry>(),
            new DocumentTemplateService(db, NullLogger<DocumentTemplateService>.Instance),
            ModuleSp().GetRequiredService<VsicCatalog>(),
            NullLogger<DossierPackService>.Instance,
            metering);

    private sealed class FakeMetering : IMeteringClient
    {
        public int Calls; public bool Throw;
        public Task<bool> RecordUsageAsync(MeteringUsageEvent e, MeteringTenantAttributes? a = null, CancellationToken ct = default)
        { Calls++; if (Throw) throw new InvalidOperationException("metering down"); return Task.FromResult(true); }
        public Task<bool> RecordUsageBatchAsync(IReadOnlyList<MeteringUsageEvent> e, MeteringTenantAttributes? a = null, CancellationToken ct = default)
        { Calls++; return Task.FromResult(true); }
        public Task<MeteringBalanceCheck?> CheckBalanceAsync(Guid t, string s, MeteringTenantAttributes? a = null, CancellationToken ct = default)
            => Task.FromResult<MeteringBalanceCheck?>(null);
        public Task<MeteringWalletInfo?> GetWalletAsync(Guid t, CancellationToken ct = default)
            => Task.FromResult<MeteringWalletInfo?>(null);
        public Task<IReadOnlyList<MeteringPackageInfo>> ListPackagesAsync(CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<MeteringPackageInfo>>(Array.Empty<MeteringPackageInfo>());
        public Task<MeteringTopupCreated?> CreateTopupAsync(Guid t, decimal? amount, string? pkg, string idem, CancellationToken ct = default)
            => Task.FromResult<MeteringTopupCreated?>(null);
        public Task<MeteringQrCreated?> CreateTopupQrAsync(Guid topupId, CancellationToken ct = default)
            => Task.FromResult<MeteringQrCreated?>(null);
    }

    // ── Catalog ────────────────────────────────────────────────────────────

    [Fact]
    public void Catalog_ContainsExpectedCodes()
    {
        var codes = BizRegTemplateCatalog.All.Select(t => t.Code).ToList();
        codes.Should().Contain(new[]
        {
            "DKDN_GIAYDENNGHI_TNHH1", "DKDN_GIAYDENNGHI_TNHH2", "DKDN_GIAYDENNGHI_CP", "DKDN_GIAYDENNGHI_DNTN", "DKDN_DIEULE_TNHH1", "DKDN_DIEULE_TNHH2", "DKDN_DIEULE_CP",
            "DKDN_DIEULE_DNTN", "DKDN_DS_THANHVIEN", "DKDN_DS_CODONG", "DKDN_DS_CSHL",
            "DKDN_UYQUYEN", "TBDK_THAYDOI", "TBDK_BIENBAN_HDT", "TBDK_BIENBAN_DHDCD",
            "HKD_GIAYDENNGHI", "HKD_BIENBAN_HOGIADINH", "HKD_UYQUYEN_CHUHO",
            "HTX_GIAYDENNGHI", "HTX_DIEULE", "HTX_DS_THANHVIEN", "HTX_BIENBAN_THANHLAP",
            "HTX_CHUONGTRINH_HD", "HD_NOP"
        });
        codes.Should().OnlyHaveUniqueItems();
    }

    [Fact]
    public void Catalog_AllTemplates_FlaggedPendingLegalReview_WithDraftWatermark()
    {
        foreach (var t in BizRegTemplateCatalog.All)
        {
            BizRegTemplateCatalog.IsPendingLegalReview(t.Code).Should().BeTrue($"{t.Code} mới seed phải chờ review pháp chế");
            t.BodyMarkdown.Should().Contain("CHƯA REVIEW PHÁP CHẾ");
        }
    }

    [Fact]
    public async Task EnsureSeeded_IsIdempotent()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var db = scope.Context;
        await BizRegTemplateCatalog.EnsureSeededAsync(db);
        var first = await db.DocumentTemplates.IgnoreQueryFilters().CountAsync();
        await BizRegTemplateCatalog.EnsureSeededAsync(db);
        (await db.DocumentTemplates.IgnoreQueryFilters().CountAsync()).Should().Be(first);
        first.Should().Be(BizRegTemplateCatalog.All.Count);
    }

    [Fact]
    public async Task EnsureSeeded_AllCodesResolveable()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var db = scope.Context;
        await BizRegTemplateCatalog.EnsureSeededAsync(db);
        var svc = new DocumentTemplateService(db, NullLogger<DocumentTemplateService>.Instance);
        foreach (var spec in BizRegTemplateCatalog.All)
        {
            var tpl = await svc.ResolveAsync(spec.Code, DateTime.UtcNow);
            tpl.Should().NotBeNull(spec.Code);
            tpl!.IsPlatformDefault.Should().BeTrue();
            tpl.Sector.Should().Be(HtxSector.Common);
        }
    }

    // ── Param coverage: schema label ↔ BuildTemplateParams ─────────────────

    [Theory]
    [InlineData("DN_NEW_TNHH1", LegalForm.TnhhOneMember, 1)]
    [InlineData("DN_NEW_TNHH2", LegalForm.TnhhMultiMember, 2)]
    [InlineData("DN_NEW_CP", LegalForm.JointStock, 3)]
    [InlineData("DN_NEW_DNTN", LegalForm.PrivateEnterprise, 1)]
    [InlineData("HKD_NEW", LegalForm.HouseholdBusiness, 2)]
    [InlineData("HTX_NEW", LegalForm.Cooperative, 7)]
    public void StrategyParams_CoverEveryRequiredSchemaLabel(string code, LegalForm form, int memberCount)
    {
        var strategy = ModuleSp().GetRequiredService<RegistrationProcedureRegistry>().ResolveStrategy(code)!;
        var c = NewCase(form);
        var members = Enumerable.Range(0, memberCount)
            .Select(i => Member(c, $"M{i}", legalRep: i == 0, beneficial: i == 0,
                capital: 100_000_000m, pct: 100m / memberCount))
            .ToList();
        c.UpdateProfileJson(System.Text.Json.JsonSerializer.Serialize(
            ValidProfile(memberCount * 100_000_000m)));

        var named = strategy.BuildTemplateParams(c, members);
        var templateCodes = strategy.Definition.DossierTemplateCodes
            .Concat(new[] { "DKDN_UYQUYEN" }).Distinct();

        foreach (var tplCode in templateCodes)
        {
            var spec = BizRegTemplateCatalog.All.FirstOrDefault(t => t.Code == tplCode);
            if (spec == null) continue; // code chưa có mẫu — generate sẽ báo riêng
            var mapped = DossierPackService.MapParams(spec.ParamSchemaJson, named);
            var missing = TemplateParamFiller.MissingParams(spec.ParamSchemaJson, mapped);
            missing.Should().BeEmpty($"{code}/{tplCode} thiếu params: {string.Join(",", missing)}");
        }
    }

    // ── GeneratePackAsync ─────────────────────────────────────────────────

    [Fact]
    public async Task GeneratePack_RendersEveryTemplate_WithSourceRef()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var db = scope.Context;
        var c = await SeedCaseWithMembersAsync(db, LegalForm.TnhhOneMember, 1);
        var svc = NewPackService(db);

        var docs = await svc.GeneratePackAsync(c.Id, Guid.NewGuid());

        docs.Count.Should().Be(5); // TNHH1: GIAYDENNGHI + DIEULE_TNHH1 + DS_CSHL + UYQUYEN + HD_NOP
        docs.Should().OnlyContain(d => d.SourceRef == $"BRC:{c.Id}:1");
        docs.Should().OnlyContain(d => !string.IsNullOrWhiteSpace(d.RenderedMarkdown));
        docs.First().RenderedMarkdown.Should().Contain("Công ty ABC");
    }

    [Fact]
    public async Task Regenerate_IncrementsVersion_OldPackUntouched()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var db = scope.Context;
        var c = await SeedCaseWithMembersAsync(db, LegalForm.TnhhOneMember, 1);
        var svc = NewPackService(db);

        var v1 = await svc.GeneratePackAsync(c.Id, null);
        var v2 = await svc.GeneratePackAsync(c.Id, null);

        v2.Should().OnlyContain(d => d.SourceRef == $"BRC:{c.Id}:2");
        var all = await db.GeneratedDocuments.IgnoreQueryFilters().ToListAsync();
        all.Count.Should().Be(v1.Count + v2.Count); // append-only — pack v1 giữ nguyên
    }

    [Fact]
    public async Task GeneratePack_TransitionsToPackGenerated()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var db = scope.Context;
        var c = await SeedCaseWithMembersAsync(db, LegalForm.TnhhOneMember, 1, profileJson: null);
        // đưa case tới DocsReady trước (DocsReady→PackGenerated hợp lệ)
        var doc = CaseDocument.Create(c, "cccd_front", "bizreg/x.jpg"); doc.MarkVerified(Guid.NewGuid());
        db.BusinessRegistrationCaseDocuments.Add(doc);
        c.TransitionTo(CaseStatus.CollectingDocs, note: "t");
        c.TransitionTo(CaseStatus.DocsReady, note: "t");
        await db.SaveChangesAsync();

        await NewPackService(db).GeneratePackAsync(c.Id, null);

        var reloaded = await db.BusinessRegistrationCases.IgnoreQueryFilters().FirstAsync(x => x.Id == c.Id);
        reloaded.Status.Should().Be(CaseStatus.PackGenerated);
        reloaded.DossierVersionNote.Should().Be("v1");
        (await db.BusinessRegistrationCaseStatusHistories.IgnoreQueryFilters().CountAsync(h => h.CaseId == c.Id))
            .Should().BeGreaterThan(0);
    }

    [Fact]
    public async Task GeneratePack_InvalidProfile_ThrowsWithErrors()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var db = scope.Context;
        // thiếu members → TNHH1 invalid
        var c = BusinessRegistrationCase.Create(CaseKind.NewRegistration, LegalForm.TnhhOneMember, SubmissionMode.Owner, null);
        c.UpdateProfileJson(System.Text.Json.JsonSerializer.Serialize(ValidProfile()));
        db.BusinessRegistrationCases.Add(c);
        await db.SaveChangesAsync();

        var act = () => NewPackService(db).GeneratePackAsync(c.Id, null);
        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("*thành viên*");
    }

    [Fact]
    public async Task GeneratePack_ServiceMode_StillDedupsUyQuyen()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var db = scope.Context;
        var c = await SeedCaseWithMembersAsync(db, LegalForm.TnhhOneMember, 1, SubmissionMode.Service);
        var docs = await NewPackService(db).GeneratePackAsync(c.Id, null);
        // DKDN_UYQUYEN đã có trong TNHH1 list — Service không tạo bản thứ 2
        docs.Count(d => d.Title.Contains("ỦY QUYỀN", StringComparison.OrdinalIgnoreCase)
                     || d.RenderedMarkdown.Contains("ỦY QUYỀN")).Should().BeLessThanOrEqualTo(2);
        docs.Count.Should().Be(5);
    }

    [Fact]
    public async Task GeneratePack_Hkd_RendersHkdTemplates()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var db = scope.Context;
        var c = await SeedCaseWithMembersAsync(db, LegalForm.HouseholdBusiness, 2,
            profileJson: System.Text.Json.JsonSerializer.Serialize(ValidProfile(null)));
        db.BusinessRegistrationCaseDocuments.Add(CaseDocument.Create(c, "quyen_dia_diem", "bizreg/qdd.pdf"));
        db.BusinessRegistrationCaseDocuments.Add(CaseDocument.Create(c, "minutes", "bizreg/min.pdf"));
        await db.SaveChangesAsync();
        var docs = await NewPackService(db).GeneratePackAsync(c.Id, null);
        docs.Count.Should().BeGreaterThanOrEqualTo(4); // HKD_GIAYDENNGHI + BIENBAN_HOGIADINH + UYQUYEN_CHUHO + HD_NOP
    }

    [Fact]
    public async Task GeneratePack_MeteringRecordedOnce_AndFailSafe()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var db = scope.Context;
        var c = await SeedCaseWithMembersAsync(db, LegalForm.TnhhOneMember, 1);
        var m = new FakeMetering();
        await NewPackService(db, m).GeneratePackAsync(c.Id, null);
        m.Calls.Should().Be(1);

        var db2 = scope.Context;
        var c2 = await SeedCaseWithMembersAsync(db2, LegalForm.TnhhOneMember, 1);
        var throwing = new FakeMetering { Throw = true };
        var docs = await NewPackService(db2, throwing).GeneratePackAsync(c2.Id, null);
        docs.Should().NotBeEmpty(); // metering throw → pack vẫn thành công
    }

    // ── MiniMarkdownRenderer ──────────────────────────────────────────────

    [Fact]
    public void Renderer_EscapesHtmlInjection()
    {
        var html = MiniMarkdownRenderer.RenderBody("<script>alert(1)</script> **bold**");
        html.Should().Contain("&lt;script&gt;");
        html.Should().NotContain("<script>");
        html.Should().Contain("<strong>bold</strong>");
    }

    [Fact]
    public void Renderer_Headings_And_Hr()
    {
        var html = MiniMarkdownRenderer.RenderBody("# H1\n\n## H2\n\n---\n\npara");
        html.Should().Contain("<h1>H1</h1>").And.Contain("<h2>H2</h2>").And.Contain("<hr");
    }

    [Fact]
    public void Renderer_Table()
    {
        var html = MiniMarkdownRenderer.RenderBody("| A | B |\n|---|---|\n| 1 | 2 |");
        html.Should().Contain("<table>").And.Contain("<th>A</th>").And.Contain("<td>2</td>");
    }

    [Fact]
    public void Renderer_Blockquote_And_List()
    {
        var html = MiniMarkdownRenderer.RenderBody("> note\n\n- a\n- b\n\n1. x");
        html.Should().Contain("<blockquote>").And.Contain("<li>a</li>").And.Contain("<li>x</li>");
    }

    [Fact]
    public void Renderer_FullPage_A4_And_Watermark()
    {
        var html = MiniMarkdownRenderer.RenderPrintPage("TITLE", "body **x**", watermark: "CHƯA REVIEW PHÁP CHẾ");
        html.Should().Contain("<!doctype html>").And.Contain("CHƯA REVIEW PH") // Á is HTML-encoded
            .And.Contain("@page").And.Contain("A4");
    }
}
