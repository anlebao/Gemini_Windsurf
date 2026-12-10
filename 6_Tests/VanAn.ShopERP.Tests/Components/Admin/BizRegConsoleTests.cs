using Bunit;
using Xunit;
using Moq;
using VanAn.ShopERP.Services;
using VanAn.ShopERP.Components.Pages.Admin.BizReg;

namespace VanAn.ShopERP.Tests.Components.Admin;

/// <summary>
/// BR-4 TDD: sysadmin console — case list filter/paging/stale-badge, wizard create flow,
/// detail tabs (members/docs/dossier/status/guide), transition matrix buttons,
/// generate-pack success + MissingParams error surface, verify/OCR toggles.
/// </summary>
public class BizRegConsoleTests : ComponentTestBase
{
    private Mock<IBizRegApiClient> Api()
    {
        var m = new Mock<IBizRegApiClient>(MockBehavior.Strict);
        Services.AddSingleton<IBizRegApiClient>(m.Object);
        return m;
    }

    private static BizRegCaseDto Case(string status = "CollectingDocs",
        string form = "TnhhOneMember", DateTime? submittedAt = null,
        string kind = "NewRegistration") => new(
        Guid.NewGuid(), kind, form, status, "Owner",
        "dkkd.vanan+brc1234@gmail.com", null, null,
        """{"proposedNames":["Công ty ABC"],"headquartersAddress":"HN","charterCapital":500000000,"vsicCodes":["4711"],"legalRepresentativeName":"A"}""",
        null, submittedAt, null, null, null, null, DateTime.UtcNow.AddDays(-3));

    private static BizRegCaseDetailDto Detail(BizRegCaseDto c) => new(c,
        new List<BizRegMemberDto> { new(Guid.NewGuid(), c.Id, "Nguyen Van A", "0123", "HN",
            500_000_000m, 100m, true, true) },
        new List<BizRegDocDto> { new(Guid.NewGuid(), c.Id, "cccd_front", "bizreg/x.jpg",
            """{"hoTen":"NGUYEN VAN A"}""", false, null, null) },
        new List<BizRegHistoryDto> { new("Draft", "CollectingDocs", null, DateTime.UtcNow, "t", "manual") });

    // ── List page ─────────────────────────────────────────────────────────

    [Fact]
    public void List_RendersCases_WithStatusAndAlias()
    {
        var api = Api();
        api.Setup(a => a.ListCasesAsync(null, null, null, 1, 25, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<BizRegCaseDto> { Case() });

        var cut = RenderComponent<BizRegCaseList>();

        cut.WaitForAssertion(() =>
            cut.Markup.Should().Contain("Công ty ABC").And.Contain("CollectingDocs"));
    }

    [Fact]
    public void List_StatusFilter_CallsApiWithFilter()
    {
        var api = Api();
        api.Setup(a => a.ListCasesAsync(null, null, null, 1, 25, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<BizRegCaseDto>());
        api.Setup(a => a.ListCasesAsync("DocsReady", null, null, 1, 25, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<BizRegCaseDto> { Case("DocsReady") });

        var cut = RenderComponent<BizRegCaseList>();
        cut.Find("[data-testid='filter-status']").Change("DocsReady");

        api.Verify(a => a.ListCasesAsync("DocsReady", null, null, 1, 25, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public void List_OwnerSubmitted_OlderThan7Days_ShowsStaleBadge()
    {
        var api = Api();
        api.Setup(a => a.ListCasesAsync(null, null, null, 1, 25, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<BizRegCaseDto>
                { Case("OwnerSubmitted", submittedAt: DateTime.UtcNow.AddDays(-8)) });

        var cut = RenderComponent<BizRegCaseList>();

        cut.WaitForAssertion(() => cut.FindAll("[data-testid='stale-badge']").Count.Should().Be(1));
    }

    [Fact]
    public void List_NextPage_RequestsPage2()
    {
        var api = Api();
        var full = Enumerable.Range(0, 25).Select(_ => Case()).ToList();
        api.Setup(a => a.ListCasesAsync(null, null, null, 1, 25, It.IsAny<CancellationToken>()))
            .ReturnsAsync(full);
        api.Setup(a => a.ListCasesAsync(null, null, null, 2, 25, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<BizRegCaseDto>());

        var cut = RenderComponent<BizRegCaseList>();
        cut.Find("[data-testid='pager-next']").Click();

        api.Verify(a => a.ListCasesAsync(null, null, null, 2, 25, It.IsAny<CancellationToken>()), Times.Once);
    }

    // ── New-case wizard ───────────────────────────────────────────────────

    [Fact]
    public void Wizard_SelectForm_ShowsRequiredDocs_AndCreates()
    {
        var api = Api();
        api.Setup(a => a.GetProceduresAsync(It.IsAny<CancellationToken>())).ReturnsAsync(
            new List<BizRegProcedureDto> { new("DN_NEW_TNHH1", "Thành lập TNHH 1TV",
                "NewRegistration", "TnhhOneMember",
                new[] { "cccd_front" }, new[] { "DKDN_GIAYDENNGHI" }, new[] { "khac_dau" }) });
        var created = Case();
        api.Setup(a => a.CreateCaseAsync("NewRegistration", "TnhhOneMember", "Owner", null,
            It.IsAny<CancellationToken>())).ReturnsAsync(created);

        var cut = RenderComponent<BizRegNewCase>();
        cut.Find("[data-testid='wiz-form']").Change("TnhhOneMember");

        cut.WaitForAssertion(() => cut.Markup.Should().Contain("cccd_front").And.Contain("DKDN_GIAYDENNGHI"));

        cut.Find("[data-testid='wiz-create']").Click();
        api.Verify(a => a.CreateCaseAsync("NewRegistration", "TnhhOneMember", "Owner", null,
            It.IsAny<CancellationToken>()), Times.Once);
        cut.Services.GetRequiredService<Microsoft.AspNetCore.Components.NavigationManager>()
            .Uri.Should().Contain($"/admin/business-registration/{created.Id}");
    }

    [Fact]
    public void Wizard_Amendment_BlocksCreate_UntilTenantPicked()
    {
        var api = Api();
        api.Setup(a => a.GetProceduresAsync(It.IsAny<CancellationToken>())).ReturnsAsync(
            new List<BizRegProcedureDto> { new("DN_AMEND_TNHH1", "Thay đổi TNHH1",
                "Amendment", "TnhhOneMember",
                new[] { "cccd_front" }, new[] { "TBDK_THAYDOI" }, new[] { "thong_bao_thue" }) });

        var cut = RenderComponent<BizRegNewCase>();
        cut.Find("[data-testid='wiz-kind']").Change("Amendment");

        cut.WaitForAssertion(() =>
        {
            cut.FindAll("[data-testid='wiz-tenant-q']").Count.Should().Be(1);
            cut.Find("[data-testid='wiz-create']").HasAttribute("disabled").Should().BeTrue();
        });
    }

    [Fact]
    public void Wizard_Amendment_PickTenant_CreatesWithLinkedId()
    {
        var api = Api();
        var tid = Guid.NewGuid();
        api.Setup(a => a.GetProceduresAsync(It.IsAny<CancellationToken>())).ReturnsAsync(
            new List<BizRegProcedureDto> { new("DN_AMEND_TNHH1", "Thay đổi TNHH1",
                "Amendment", "TnhhOneMember",
                new[] { "cccd_front" }, new[] { "TBDK_THAYDOI" }, new[] { "thong_bao_thue" }) });
        api.Setup(a => a.SearchTenantsAsync("abc", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<BizRegTenantHitDto> { new(tid, "Công ty ABC", "HN") });
        var created = Case("CollectingDocs", "TnhhOneMember", kind: "Amendment");
        api.Setup(a => a.CreateCaseAsync("Amendment", "TnhhOneMember", "Owner", tid,
            It.IsAny<CancellationToken>())).ReturnsAsync(created);

        var cut = RenderComponent<BizRegNewCase>();
        cut.Find("[data-testid='wiz-kind']").Change("Amendment");
        cut.Find("[data-testid='wiz-tenant-q']").Change("abc");
        cut.Find("[data-testid='wiz-tenant-search']").Click();
        cut.WaitForAssertion(() => cut.Markup.Should().Contain("Công ty ABC"));
        cut.Find("[data-testid='wiz-tenant-pick']").Click();

        cut.Find("[data-testid='wiz-create']").HasAttribute("disabled").Should().BeFalse();
        cut.Find("[data-testid='wiz-create']").Click();
        api.Verify(a => a.CreateCaseAsync("Amendment", "TnhhOneMember", "Owner", tid,
            It.IsAny<CancellationToken>()), Times.Once);
    }

    // ── Detail page ───────────────────────────────────────────────────────

    private Mock<IBizRegApiClient> DetailSetup(BizRegCaseDto? c = null,
        BizRegAllowedTransitionsDto? allowed = null, List<BizRegMailDto>? mails = null,
        BizRegChecklistDto? checklist = null)
    {
        var api = Api();
        var theCase = c ?? Case();
        api.Setup(a => a.GetCaseAsync(theCase.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Detail(theCase));
        api.Setup(a => a.GetAllowedTransitionsAsync(theCase.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(allowed ?? new BizRegAllowedTransitionsDto(theCase.Status,
                new[] { "DocsReady", "Withdrawn" }));
        api.Setup(a => a.ListPackAsync(theCase.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<BizRegPackDocDto>());
        api.Setup(a => a.GetGuideMarkdownAsync(theCase.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync("## Hướng dẫn nộp\n\n**Cơ quan:** Sở Tài chính");
        api.Setup(a => a.ListMailsAsync(theCase.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(mails ?? new List<BizRegMailDto>());
        api.Setup(a => a.GetChecklistAsync(theCase.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(checklist ?? new BizRegChecklistDto(
                new List<string> { "thong_bao_thue", "khac_dau" }, new List<string>()));
        return api;
    }

    private static BizRegMailDto Mail(Guid caseId, string subject = "Thông báo sửa đổi, bổ sung hồ sơ",
        string classification = "supplement", string? suggested = "SupplementRequested",
        string suggestion = "Pending") => new(
        Guid.NewGuid(), "<m@portal>", caseId, "brc1234@hs.local",
        "noreply@dangkykinhdoanh.gov.vn", subject, classification, suggested,
        0.9, null, "bizreg/mail/x.eml", null, false, "gmail",
        DateTime.UtcNow.AddHours(-2), suggestion);

    [Fact]
    public void Detail_RendersMembersDocs_AndHistory()
    {
        var c = Case();
        DetailSetup(c);
        var cut = RenderComponent<BizRegCaseDetail>(p => p.Add(x => x.Id, c.Id));

        cut.WaitForAssertion(() => cut.Markup.Should().Contain("CollectingDocs"));
        cut.Find("[data-testid='tab-members']").Click();
        cut.Markup.Should().Contain("Nguyen Van A");
        cut.Find("[data-testid='tab-docs']").Click();
        cut.Markup.Should().Contain("cccd_front");
        cut.Find("[data-testid='tab-status']").Click();
        cut.Markup.Should().Contain("manual");
    }

    [Fact]
    public void Detail_TransitionButtons_FollowAllowedMatrix()
    {
        var c = Case("DocsReady");
        DetailSetup(c, new BizRegAllowedTransitionsDto("DocsReady", new[] { "PackGenerated" }));
        var cut = RenderComponent<BizRegCaseDetail>(p => p.Add(x => x.Id, c.Id));

        cut.WaitForAssertion(() =>
        {
            cut.FindAll("[data-testid='transition-PackGenerated']").Count.Should().Be(1);
            cut.FindAll("[data-testid='transition-Issued']").Count.Should().Be(0);
        });
    }

    [Fact]
    public void Detail_GeneratePack_ListsDocs()
    {
        var c = Case("DocsReady");
        var api = DetailSetup(c);
        var doc = new BizRegPackDocDto(Guid.NewGuid(), "GIẤY ĐỀ NGHỊ", "DKDN_GIAYDENNGHI",
            1, DateTime.UtcNow, $"BRC:{c.Id}:1", true);
        api.Setup(a => a.GeneratePackAsync(c.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<BizRegPackDocDto> { doc });
        api.Setup(a => a.ListPackAsync(c.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<BizRegPackDocDto> { doc });

        var cut = RenderComponent<BizRegCaseDetail>(p => p.Add(x => x.Id, c.Id));
        cut.Find("[data-testid='tab-dossier']").Click();
        cut.Find("[data-testid='generate-pack']").Click();

        cut.WaitForAssertion(() => cut.Markup.Should().Contain("GIẤY ĐỀ NGHỊ")
            .And.Contain("CHƯA REVIEW"));
    }

    [Fact]
    public void Detail_GeneratePack_MissingParams_ShowsError()
    {
        var c = Case("DocsReady");
        var api = DetailSetup(c);
        api.Setup(a => a.GeneratePackAsync(c.Id, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("Thiếu params cho mẫu DKDN_GIAYDENNGHI: P.6"));

        var cut = RenderComponent<BizRegCaseDetail>(p => p.Add(x => x.Id, c.Id));
        cut.Find("[data-testid='tab-dossier']").Click();
        cut.Find("[data-testid='generate-pack']").Click();

        cut.WaitForAssertion(() => cut.Markup.Should().Contain("P.6"));
    }

    [Fact]
    public void Detail_VerifyDoc_CallsApi()
    {
        var c = Case();
        var api = DetailSetup(c);
        api.Setup(a => a.VerifyDocAsync(c.Id, It.IsAny<Guid>(), true, It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        var cut = RenderComponent<BizRegCaseDetail>(p => p.Add(x => x.Id, c.Id));
        cut.Find("[data-testid='tab-docs']").Click();
        cut.Find("[data-testid='doc-verify']").Click();

        api.Verify(a => a.VerifyDocAsync(c.Id, It.IsAny<Guid>(), true, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public void Detail_RunOcr_CallsApi()
    {
        var c = Case();
        var api = DetailSetup(c);
        api.Setup(a => a.RunOcrAsync(c.Id, It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);

        var cut = RenderComponent<BizRegCaseDetail>(p => p.Add(x => x.Id, c.Id));
        cut.Find("[data-testid='tab-docs']").Click();
        cut.Find("[data-testid='doc-ocr']").Click();

        api.Verify(a => a.RunOcrAsync(c.Id, It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public void Detail_GuideTab_RendersSubmissionGuide()
    {
        var c = Case();
        DetailSetup(c);
        var cut = RenderComponent<BizRegCaseDetail>(p => p.Add(x => x.Id, c.Id));
        cut.Find("[data-testid='tab-guide']").Click();

        cut.WaitForAssertion(() => cut.Markup.Should().Contain("<h2>Hướng dẫn nộp</h2>"));
    }

    [Fact]
    public void Detail_MailsTab_Empty_ShowsAlias_AndEmptyHint()
    {
        var c = Case();
        DetailSetup(c);
        var cut = RenderComponent<BizRegCaseDetail>(p => p.Add(x => x.Id, c.Id));
        cut.Find("[data-testid='tab-mails']").Click();

        cut.WaitForAssertion(() => cut.Markup.Should().Contain("gmail")
            .And.Contain("dkkd.vanan+brc1234@gmail.com")
            .And.Contain("Chưa có mail"));
    }

    [Fact]
    public void Detail_MailsTab_RendersMail_WithClassificationBadge()
    {
        var c = Case();
        DetailSetup(c, mails: new List<BizRegMailDto> { Mail(c.Id) });
        var cut = RenderComponent<BizRegCaseDetail>(p => p.Add(x => x.Id, c.Id));
        cut.Find("[data-testid='tab-mails']").Click();

        cut.WaitForAssertion(() => cut.Markup.Should()
            .Contain("Thông báo sửa đổi, bổ sung hồ sơ")
            .And.Contain("supplement")
            .And.Contain("noreply@dangkykinhdoanh.gov.vn")
            .And.Contain("Pending"));
    }

    [Fact]
    public void Detail_MailsTab_Apply_CallsApiWithStatus()
    {
        var c = Case();
        var m = Mail(c.Id);
        var api = DetailSetup(c, mails: new List<BizRegMailDto> { m });
        api.Setup(a => a.ApplyMailAsync(m.Id, "SupplementRequested", It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        var cut = RenderComponent<BizRegCaseDetail>(p => p.Add(x => x.Id, c.Id));
        cut.Find("[data-testid='tab-mails']").Click();
        cut.WaitForAssertion(() =>
            cut.FindAll($"[data-testid='apply-btn-{m.Id}']").Count.Should().Be(1));
        cut.Find($"[data-testid='apply-btn-{m.Id}']").Click();

        api.Verify(a => a.ApplyMailAsync(m.Id, "SupplementRequested",
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public void Detail_MailsTab_Dismiss_CallsApi()
    {
        var c = Case();
        var m = Mail(c.Id);
        var api = DetailSetup(c, mails: new List<BizRegMailDto> { m });
        api.Setup(a => a.DismissMailAsync(m.Id, It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        var cut = RenderComponent<BizRegCaseDetail>(p => p.Add(x => x.Id, c.Id));
        cut.Find("[data-testid='tab-mails']").Click();
        cut.WaitForAssertion(() =>
            cut.FindAll($"[data-testid='dismiss-btn-{m.Id}']").Count.Should().Be(1));
        cut.Find($"[data-testid='dismiss-btn-{m.Id}']").Click();

        api.Verify(a => a.DismissMailAsync(m.Id, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public void Detail_MailsTab_AppliedMail_HidesActions()
    {
        var c = Case();
        DetailSetup(c, mails: new List<BizRegMailDto> { Mail(c.Id, suggestion: "Applied") });
        var cut = RenderComponent<BizRegCaseDetail>(p => p.Add(x => x.Id, c.Id));
        cut.Find("[data-testid='tab-mails']").Click();

        cut.WaitForAssertion(() => cut.Markup.Should().Contain("Applied"));
        cut.FindAll("[data-testid^='apply-btn-']").Count.Should().Be(0);
    }

    // ── BR-6: amendment profile + post-issuance tab ───────────────────────

    [Fact]
    public void Detail_ProfileTab_Amendment_ShowsTypeCheckboxes_AndSaves()
    {
        var c = Case(kind: "Amendment");
        var api = DetailSetup(c);
        api.Setup(a => a.UpdateProfileAsync(c.Id,
                It.Is<string>(j => j.Contains("amendmentTypes") && j.Contains("capital")),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<string>());
        api.Setup(a => a.ValidateCaseAsync(c.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<string>());

        var cut = RenderComponent<BizRegCaseDetail>(p => p.Add(x => x.Id, c.Id));
        cut.Find("[data-testid='tab-profile']").Click();
        cut.WaitForAssertion(() =>
            cut.FindAll("[data-testid='amend-capital']").Count.Should().Be(1));

        cut.Find("[data-testid='amend-capital']").Change(true);
        cut.Find("[data-testid='profile-save']").Click();

        api.Verify(a => a.UpdateProfileAsync(c.Id,
            It.Is<string>(j => j.Contains("amendmentTypes") && j.Contains("capital")),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public void Detail_ProfileTab_Prefill_FillsProfileJson()
    {
        var c = Case(kind: "Amendment");
        var api = DetailSetup(c);
        api.Setup(a => a.PrefillProfileAsync(c.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync("""{"proposedNames":["Cty XYZ"],"existingTaxCode":"0101234567"}""");

        var cut = RenderComponent<BizRegCaseDetail>(p => p.Add(x => x.Id, c.Id));
        cut.Find("[data-testid='tab-profile']").Click();
        cut.Find("[data-testid='profile-prefill']").Click();

        cut.WaitForAssertion(() =>
            (cut.Markup.Contains("Cty XYZ") || cut.Markup.Contains("0101234567"))
                .Should().BeTrue());
    }

    [Fact]
    public void Detail_PostIssueTab_OwnerSubmitted_RecordIssuedCallsApi()
    {
        var c = Case(status: "OwnerSubmitted", submittedAt: DateTime.UtcNow.AddDays(-1));
        var api = DetailSetup(c);
        api.Setup(a => a.RecordIssuedAsync(c.Id, "0101234567", null, It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        var cut = RenderComponent<BizRegCaseDetail>(p => p.Add(x => x.Id, c.Id));
        cut.Find("[data-testid='tab-postissue']").Click();
        cut.WaitForAssertion(() =>
            cut.FindAll("[data-testid='issued-taxcode']").Count.Should().Be(1));
        cut.Find("[data-testid='issued-taxcode']").Change("0101234567");
        cut.Find("[data-testid='issued-record']").Click();

        api.Verify(a => a.RecordIssuedAsync(c.Id, "0101234567", null,
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public void Detail_PostIssueTab_Issued_ChecklistTick_AndComplete()
    {
        var c = Case(status: "Issued");
        var api = DetailSetup(c, checklist: new BizRegChecklistDto(
            new List<string> { "thong_bao_thue", "khac_dau" },
            new List<string> { "khac_dau" }));
        api.Setup(a => a.ChecklistDoneAsync(c.Id, "thong_bao_thue", It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        api.Setup(a => a.CompleteCaseAsync(c.Id, It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        var cut = RenderComponent<BizRegCaseDetail>(p => p.Add(x => x.Id, c.Id));
        cut.Find("[data-testid='tab-postissue']").Click();
        cut.WaitForAssertion(() =>
        {
            cut.Markup.Should().Contain("thong_bao_thue");
            cut.FindAll("[data-testid='check-done-thong_bao_thue']").Count.Should().Be(1);
        });
        cut.Find("[data-testid='check-done-thong_bao_thue']").Click();
        api.Verify(a => a.ChecklistDoneAsync(c.Id, "thong_bao_thue",
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public void Detail_PostIssueTab_Issued_ProvisionSyncLink_CallApis()
    {
        var c = Case(status: "Issued", kind: "Amendment");
        var api = DetailSetup(c);
        var tid = Guid.NewGuid();
        api.Setup(a => a.ProvisionTenantAsync(c.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(tid);
        api.Setup(a => a.SyncTenantAsync(c.Id, null, It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        api.Setup(a => a.LinkTenantAsync(c.Id, tid, It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        var cut = RenderComponent<BizRegCaseDetail>(p => p.Add(x => x.Id, c.Id));
        cut.Find("[data-testid='tab-postissue']").Click();
        cut.WaitForAssertion(() =>
            cut.FindAll("[data-testid='postissue-provision']").Count.Should().Be(1));

        cut.Find("[data-testid='postissue-provision']").Click();
        api.Verify(a => a.ProvisionTenantAsync(c.Id, It.IsAny<CancellationToken>()), Times.Once);

        cut.Find("[data-testid='postissue-sync']").Click();
        api.Verify(a => a.SyncTenantAsync(c.Id, null, It.IsAny<CancellationToken>()), Times.Once);

        cut.Find("[data-testid='link-tenant-id']").Change(tid.ToString());
        cut.Find("[data-testid='postissue-link']").Click();
        api.Verify(a => a.LinkTenantAsync(c.Id, tid, It.IsAny<CancellationToken>()), Times.Once);
    }
}
