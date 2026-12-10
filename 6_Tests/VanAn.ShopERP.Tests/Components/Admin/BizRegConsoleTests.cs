using Bunit;
using Xunit;
using Moq;
using VanAn.CoreHub.Services.BusinessRegistration;
using VanAn.ShopERP.Services;
using VanAn.ShopERP.Components.Pages.Admin.BizReg;
using VanAn.Shared.Domain.Aggregates.BusinessRegistrationAggregate;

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
        m.Setup(a => a.GetPendingMailSummaryAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync((BizRegPendingMailSummaryDto?)null);
        Services.AddSingleton<IBizRegApiClient>(m.Object);
        return m;
    }

    private static BizRegCaseDto Case(string status = "CollectingDocs",
        string form = "TnhhOneMember", DateTime? submittedAt = null,
        string kind = "NewRegistration", Guid? linked = null) => new(
        Guid.NewGuid(), kind, form, status, "Owner",
        "dkkd.vanan+brc1234@gmail.com", null, linked,
        """{"proposedNames":["Công ty ABC"],"headquartersAddress":"HN","charterCapital":500000000,"vsicCodes":["4711"],"legalRepresentativeName":"A"}""",
        null, submittedAt, null, null, null, null, DateTime.UtcNow.AddDays(-3));

    private static BizRegCaseDetailDto Detail(BizRegCaseDto c) => new(c,
        new List<BizRegMemberDto> { new(Guid.NewGuid(), c.Id, "Nguyen Van A", "0123", "HN",
            500_000_000m, 100m, true, true) },
        new List<BizRegDocDto> { new(Guid.NewGuid(), c.Id, "cccd_front", "bizreg/x.jpg",
            """{"fullName":"NGUYEN VAN A","cccdNumber":"0123","dob":"01/01/1990","address":"HN"}""",
            false, null, null) },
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

    [Fact]
    public void List_PendingMails_ShowsBannerAndRowBadge()
    {
        var api = Api();
        var c = Case();
        api.Setup(a => a.ListCasesAsync(null, null, null, 1, 25, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<BizRegCaseDto> { c });
        api.Setup(a => a.GetPendingMailSummaryAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new BizRegPendingMailSummaryDto(3, 1,
                new Dictionary<Guid, int> { [c.Id] = 2 }));

        var cut = RenderComponent<BizRegCaseList>();

        cut.WaitForAssertion(() =>
        {
            cut.FindAll("[data-testid='mail-pending-banner']").Count.Should().Be(1);
            cut.Markup.Should().Contain("3").And.Contain("chưa gán case");
            cut.FindAll("[data-testid='mail-badge']").Count.Should().Be(1);
            cut.Find("[data-testid='mail-badge']").TextContent.Should().Contain("2");
        });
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
        // BR-8: procedures (required doc slots) + profile schema (structured form).
        api.Setup(a => a.GetProceduresAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<BizRegProcedureDto> { new("DN_PROC", "Thủ tục",
                theCase.Kind, theCase.Form,
                new[] { "cccd_front", "cccd_back" }, new[] { "T1" }, new[] { "khac_dau" }) });
        api.Setup(a => a.GetProfileSchemaAsync(theCase.Kind, theCase.Form, It.IsAny<CancellationToken>()))
            .ReturnsAsync(SchemaFor(theCase));
        return api;
    }

    /// <summary>Schema thật từ CoreHub BizRegProfileSchema — giữ test đồng bộ backend.</summary>
    private static List<BizRegProfileFieldDto> SchemaFor(BizRegCaseDto c)
        => BizRegProfileSchema.For(
                Enum.Parse<BusinessRegistrationCase.CaseKind>(c.Kind),
                Enum.Parse<BusinessRegistrationCase.LegalForm>(c.Form))
            .Select(f => new BizRegProfileFieldDto(f.Key, f.Label, f.Type, f.Required, f.Help))
            .ToList();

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

    // ── BR-8: stepper + copy chips + mail banner + deep-link tab ───────────

    [Fact]
    public void Detail_Stepper_HighlightsCurrent_AndShowsNextAction()
    {
        var c = Case("CollectingDocs");
        DetailSetup(c);
        var cut = RenderComponent<BizRegCaseDetail>(p => p.Add(x => x.Id, c.Id));

        cut.WaitForAssertion(() =>
        {
            cut.FindAll("[data-testid='stepper']").Count.Should().Be(1);
            cut.Find("[data-testid='step-CollectingDocs']")
                .GetAttribute("class").Should().Contain("step-current");
            cut.Find("[data-testid='step-Draft']")
                .GetAttribute("class").Should().Contain("step-done");
            cut.Find("[data-testid='next-action']").TextContent.Should().Contain("verify");
        });
    }

    [Fact]
    public void Detail_CopyAlias_InvokesClipboard()
    {
        var c = Case();
        DetailSetup(c);
        var cut = RenderComponent<BizRegCaseDetail>(p => p.Add(x => x.Id, c.Id));

        cut.WaitForAssertion(() =>
            cut.FindAll("[data-testid='copy-alias']").Count.Should().Be(1));
        cut.Find("[data-testid='copy-alias']").Click();

        var inv = JSInterop.VerifyInvoke("navigator.clipboard.writeText", 1)[0];
        inv.Arguments[0].Should().Be("dkkd.vanan+brc1234@gmail.com");
    }

    [Fact]
    public void Detail_PendingMail_ShowsBanner()
    {
        var c = Case();
        DetailSetup(c, mails: new List<BizRegMailDto> { Mail(c.Id) });
        var cut = RenderComponent<BizRegCaseDetail>(p => p.Add(x => x.Id, c.Id));

        cut.WaitForAssertion(() =>
            cut.FindAll("[data-testid='mail-banner']").Count.Should().Be(1));
    }

    [Fact]
    public void Detail_TabQueryParam_SelectsDocsTab()
    {
        var c = Case();
        DetailSetup(c);
        Services.GetRequiredService<Microsoft.AspNetCore.Components.NavigationManager>()
            .NavigateTo($"http://localhost/admin/business-registration/{c.Id}?tab=docs");
        var cut = RenderComponent<BizRegCaseDetail>(p => p.Add(x => x.Id, c.Id));

        cut.WaitForAssertion(() =>
            cut.FindAll("[data-testid='pane-docs']").Count.Should().Be(1));
    }

    [Fact]
    public void Detail_Issued_LinkedTenant_RendersDeepLink()
    {
        var tid = Guid.NewGuid();
        var c = Case(status: "Issued", linked: tid);
        DetailSetup(c);
        var cut = RenderComponent<BizRegCaseDetail>(p => p.Add(x => x.Id, c.Id));

        cut.WaitForAssertion(() =>
            cut.FindAll("[data-testid='tenant-link']").Count.Should().Be(1));
        cut.Find("[data-testid='tenant-link']").GetAttribute("href")
            .Should().Be($"/admin/tenants/{tid}");
    }

    // ── BR-8: structured profile form (schema-driven) ──────────────────────

    [Fact]
    public void Detail_Profile_RendersStructuredFields_FromJson()
    {
        var c = Case();
        DetailSetup(c);
        var cut = RenderComponent<BizRegCaseDetail>(p => p.Add(x => x.Id, c.Id));
        cut.Find("[data-testid='tab-profile']").Click();

        cut.WaitForAssertion(() =>
        {
            cut.Find("[data-testid='f-name-0']").GetAttribute("value").Should().Be("Công ty ABC");
            cut.Find("[data-testid='f-hq']").GetAttribute("value").Should().Be("HN");
            cut.FindAll("[data-testid='f-capital']").Count.Should().Be(1);
            cut.Find("[data-testid='f-legalrep']").GetAttribute("value").Should().Be("A");
            cut.FindAll("[data-testid='vsic-chip-4711']").Count.Should().Be(1);
            cut.FindAll("[data-testid='profile-json']").Count.Should().Be(1); // JSON thô vẫn còn trong details
        });
    }

    [Fact]
    public void Detail_Profile_Save_SerializesFormToJson()
    {
        var c = Case();
        var api = DetailSetup(c);
        // JSON serialize escape non-ASCII → assert qua CaseProfileData.TryParse.
        api.Setup(a => a.UpdateProfileAsync(c.Id,
                It.Is<string>(j => CaseProfileData.TryParse(j)!.ProposedNames.Contains("Công ty MỚI")
                    && CaseProfileData.TryParse(j)!.HeadquartersAddress == "HN"),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<string>());
        api.Setup(a => a.ValidateCaseAsync(c.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<string>());

        var cut = RenderComponent<BizRegCaseDetail>(p => p.Add(x => x.Id, c.Id));
        cut.Find("[data-testid='tab-profile']").Click();
        cut.WaitForAssertion(() =>
            cut.FindAll("[data-testid='f-name-0']").Count.Should().Be(1));

        cut.Find("[data-testid='f-name-0']").Change("Công ty MỚI");
        cut.FindAll("[data-testid='profile-dirty']").Count.Should().Be(1);
        cut.Find("[data-testid='profile-save']").Click();

        api.Verify(a => a.UpdateProfileAsync(c.Id,
            It.Is<string>(j => CaseProfileData.TryParse(j)!.ProposedNames.Contains("Công ty MỚI")),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public void Detail_Profile_ValidateButton_ShowsErrorsRealtime()
    {
        var c = Case();
        var api = DetailSetup(c);
        api.Setup(a => a.ValidateCaseAsync(c.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<string> { "Thiếu CCCD đại diện pháp luật" });

        var cut = RenderComponent<BizRegCaseDetail>(p => p.Add(x => x.Id, c.Id));
        cut.Find("[data-testid='tab-profile']").Click();
        cut.WaitForAssertion(() =>
            cut.FindAll("[data-testid='validate-btn']").Count.Should().Be(1));
        cut.Find("[data-testid='validate-btn']").Click();

        cut.WaitForAssertion(() => cut.Markup.Should().Contain("Thiếu CCCD đại diện pháp luật"));
    }

    [Fact]
    public void Detail_Profile_Hkd_HidesCapitalAndCshl()
    {
        var c = Case(form: "HouseholdBusiness");
        DetailSetup(c);
        var cut = RenderComponent<BizRegCaseDetail>(p => p.Add(x => x.Id, c.Id));
        cut.Find("[data-testid='tab-profile']").Click();

        cut.WaitForAssertion(() =>
        {
            cut.FindAll("[data-testid='f-name-0']").Count.Should().Be(1);
            cut.FindAll("[data-testid='f-capital']").Count.Should().Be(0);
            cut.FindAll("[data-testid='f-nobo']").Count.Should().Be(0);
        });
    }

    // ── BR-8: doc slots + upload + preview + print ─────────────────────────

    [Fact]
    public void Detail_Docs_RequiredSlots_ShowMissingAndPendingStatus()
    {
        var c = Case();
        DetailSetup(c);
        var cut = RenderComponent<BizRegCaseDetail>(p => p.Add(x => x.Id, c.Id));
        cut.Find("[data-testid='tab-docs']").Click();

        cut.WaitForAssertion(() =>
        {
            // cccd_front đã tải nhưng chưa verify; cccd_back thiếu
            cut.Find("[data-testid='slot-status-cccd_front']").TextContent.Should().Contain("chờ verify");
            cut.Find("[data-testid='slot-status-cccd_back']").TextContent.Should().Contain("Thiếu");
            cut.FindAll("[data-testid='upload-cccd_front']").Count.Should().Be(1);
        });
    }

    [Fact]
    public void Detail_Docs_Upload_UploadsThenAttaches_AndAutoOcrCccd()
    {
        var c = Case();
        var api = DetailSetup(c);
        api.Setup(a => a.UploadBizRegImageAsync(It.IsAny<Stream>(), "cccd.jpg", It.IsAny<string>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new BizRegImageUploadDto("https://r2/x", "bizreg/y.jpg"));
        var attached = new BizRegDocDto(Guid.NewGuid(), c.Id, "cccd_front", "bizreg/y.jpg",
            null, false, null, null, "https://r2/x");
        api.Setup(a => a.AttachDocAsync(c.Id, "cccd_front", "bizreg/y.jpg", It.IsAny<CancellationToken>()))
            .ReturnsAsync(attached);
        api.Setup(a => a.RunOcrAsync(c.Id, attached.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);

        var cut = RenderComponent<BizRegCaseDetail>(p => p.Add(x => x.Id, c.Id));
        cut.Find("[data-testid='tab-docs']").Click();
        cut.WaitForAssertion(() =>
            cut.FindAll("[data-testid='upload-cccd_front']").Count.Should().Be(1));

        cut.FindComponents<Microsoft.AspNetCore.Components.Forms.InputFile>()
            .Single(c => c.Markup.Contains("upload-cccd_front"))
            .UploadFiles(InputFileContent.CreateFromText("fakejpg", "cccd.jpg"));

        api.Verify(a => a.UploadBizRegImageAsync(It.IsAny<Stream>(), "cccd.jpg", It.IsAny<string>(),
            It.IsAny<CancellationToken>()), Times.Once);
        api.Verify(a => a.AttachDocAsync(c.Id, "cccd_front", "bizreg/y.jpg",
            It.IsAny<CancellationToken>()), Times.Once);
        api.Verify(a => a.RunOcrAsync(c.Id, attached.Id, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public void Detail_Docs_WithPresignedUrl_RendersImagePreview()
    {
        var c = Case();
        var api = Api();
        api.Setup(a => a.GetCaseAsync(c.Id, It.IsAny<CancellationToken>())).ReturnsAsync(
            new BizRegCaseDetailDto(c, new List<BizRegMemberDto>(),
                new List<BizRegDocDto> { new(Guid.NewGuid(), c.Id, "cccd_front", "bizreg/x.jpg",
                    null, false, null, null, "https://r2.example/presigned-x") },
                new List<BizRegHistoryDto>()));
        api.Setup(a => a.GetAllowedTransitionsAsync(c.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new BizRegAllowedTransitionsDto(c.Status, Array.Empty<string>()));
        api.Setup(a => a.ListPackAsync(c.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<BizRegPackDocDto>());
        api.Setup(a => a.GetGuideMarkdownAsync(c.Id, It.IsAny<CancellationToken>())).ReturnsAsync("");
        api.Setup(a => a.ListMailsAsync(c.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<BizRegMailDto>());
        api.Setup(a => a.GetChecklistAsync(c.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new BizRegChecklistDto(new List<string>(), new List<string>()));
        api.Setup(a => a.GetProceduresAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<BizRegProcedureDto>());
        api.Setup(a => a.GetProfileSchemaAsync(c.Kind, c.Form, It.IsAny<CancellationToken>()))
            .ReturnsAsync(SchemaFor(c));

        var cut = RenderComponent<BizRegCaseDetail>(p => p.Add(x => x.Id, c.Id));
        cut.Find("[data-testid='tab-docs']").Click();

        cut.WaitForAssertion(() =>
            cut.Find("[data-testid='doc-img']").GetAttribute("src")
                .Should().Be("https://r2.example/presigned-x"));
    }

    [Fact]
    public void Detail_Dossier_PrintButton_CallsApi_AndOpensWindow()
    {
        var c = Case("PackGenerated");
        var api = DetailSetup(c);
        var doc = new BizRegPackDocDto(Guid.NewGuid(), "GIẤY ĐỀ NGHỊ", "DKDN_GIAYDENNGHI",
            1, DateTime.UtcNow, $"BRC:{c.Id}:1", false);
        api.Setup(a => a.ListPackAsync(c.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<BizRegPackDocDto> { doc });
        api.Setup(a => a.GetPrintHtmlAsync(c.Id, doc.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync("<!doctype html><p>print</p>");

        var cut = RenderComponent<BizRegCaseDetail>(p => p.Add(x => x.Id, c.Id));
        cut.Find("[data-testid='tab-dossier']").Click();
        cut.WaitForAssertion(() =>
            cut.FindAll("[data-testid='pack-print']").Count.Should().Be(1));
        cut.Find("[data-testid='pack-print']").Click();

        api.Verify(a => a.GetPrintHtmlAsync(c.Id, doc.Id, It.IsAny<CancellationToken>()), Times.Once);
        JSInterop.VerifyInvoke("vananBizReg.openPrint", 1);
    }

    // ── BR-8 fix (manual RV fail): UI polish + member edit + OCR apply ──────

    [Fact]
    public void Detail_Tabs_RenderVietnameseLabels()
    {
        var c = Case();
        DetailSetup(c);
        var cut = RenderComponent<BizRegCaseDetail>(p => p.Add(x => x.Id, c.Id));

        cut.WaitForAssertion(() =>
        {
            cut.Find("[data-testid='tab-profile']").TextContent.Should().Be("Hồ sơ");
            cut.Find("[data-testid='tab-docs']").TextContent.Should().Be("Giấy tờ");
            cut.Find("[data-testid='tab-members']").TextContent.Should().Be("Thành viên");
            cut.Find("[data-testid='tab-mails']").TextContent.Should().Be("Mail");
        });
    }

    [Fact]
    public void Detail_Docs_NoManualR2KeyAttach()
    {
        var c = Case();
        DetailSetup(c);
        var cut = RenderComponent<BizRegCaseDetail>(p => p.Add(x => x.Id, c.Id));
        cut.Find("[data-testid='tab-docs']").Click();

        cut.WaitForAssertion(() =>
            cut.FindAll("[data-testid='attach-advanced'],[data-testid='attach-key'],[data-testid='attach-btn']")
                .Count.Should().Be(0));
    }

    [Fact]
    public void Detail_MemberForm_Labeled_WithAddressField()
    {
        var c = Case();
        DetailSetup(c);
        var cut = RenderComponent<BizRegCaseDetail>(p => p.Add(x => x.Id, c.Id));
        cut.Find("[data-testid='tab-members']").Click();

        cut.WaitForAssertion(() =>
        {
            cut.FindAll("[data-testid='member-form']").Count.Should().Be(1);
            cut.FindAll("[data-testid='member-address']").Count.Should().Be(1);
            cut.Markup.Should().Contain("Họ tên").And.Contain("Địa chỉ");
        });
    }

    [Fact]
    public void Detail_MemberEdit_Prefills_AndCallsUpdate()
    {
        var c = Case();
        var api = DetailSetup(c);
        api.Setup(a => a.UpdateMemberAsync(c.Id, It.IsAny<Guid>(),
                It.Is<BizRegMemberInput>(i => i.FullName == "Nguyen Van B"),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new BizRegMemberDto(Guid.NewGuid(), c.Id, "Nguyen Van B", "0123", "HN",
                500_000_000m, 100m, true, true));

        var cut = RenderComponent<BizRegCaseDetail>(p => p.Add(x => x.Id, c.Id));
        cut.Find("[data-testid='tab-members']").Click();
        cut.WaitForAssertion(() =>
            cut.FindAll("[data-testid='member-edit']").Count.Should().Be(1));
        cut.Find("[data-testid='member-edit']").Click();

        cut.WaitForAssertion(() =>
        {
            cut.Find("[data-testid='member-name']").GetAttribute("value").Should().Be("Nguyen Van A");
            cut.Markup.Should().Contain("Sửa thành viên");
        });
        cut.Find("[data-testid='member-name']").Change("Nguyen Van B");
        cut.Find("[data-testid='member-add']").Click();

        api.Verify(a => a.UpdateMemberAsync(c.Id, It.IsAny<Guid>(),
            It.Is<BizRegMemberInput>(i => i.FullName == "Nguyen Van B"),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public void Detail_OcrApply_ToMember_PrefillsMemberForm()
    {
        var c = Case();
        DetailSetup(c);
        var cut = RenderComponent<BizRegCaseDetail>(p => p.Add(x => x.Id, c.Id));
        cut.Find("[data-testid='tab-docs']").Click();

        cut.WaitForAssertion(() =>
            cut.FindAll("[data-testid='ocr-apply-member']").Count.Should().Be(1));
        cut.Find("[data-testid='ocr-apply-member']").Click();

        cut.WaitForAssertion(() =>
        {
            cut.FindAll("[data-testid='pane-members']").Count.Should().Be(1);
            cut.Find("[data-testid='member-name']").GetAttribute("value").Should().Be("NGUYEN VAN A");
            cut.Find("[data-testid='member-cccd']").GetAttribute("value").Should().Be("0123");
            cut.Find("[data-testid='member-address']").GetAttribute("value").Should().Be("HN");
        });
    }

    [Fact]
    public void Detail_OcrApply_ToLegalRep_PrefillsProfile_AndMarksDirty()
    {
        var c = Case();
        DetailSetup(c);
        var cut = RenderComponent<BizRegCaseDetail>(p => p.Add(x => x.Id, c.Id));
        cut.Find("[data-testid='tab-docs']").Click();

        cut.WaitForAssertion(() =>
            cut.FindAll("[data-testid='ocr-apply-legalrep']").Count.Should().Be(1));
        cut.Find("[data-testid='ocr-apply-legalrep']").Click();

        cut.WaitForAssertion(() =>
        {
            cut.FindAll("[data-testid='pane-profile']").Count.Should().Be(1);
            cut.Find("[data-testid='f-legalrep']").GetAttribute("value").Should().Be("NGUYEN VAN A");
            cut.FindAll("[data-testid='profile-dirty']").Count.Should().Be(1);
        });
    }

    [Fact]
    public void Detail_Guide_PrintButton_CallsGuidePrintApi()
    {
        var c = Case();
        var api = DetailSetup(c);
        api.Setup(a => a.GetGuidePrintHtmlAsync(c.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync("<!doctype html><p>guide</p>");

        var cut = RenderComponent<BizRegCaseDetail>(p => p.Add(x => x.Id, c.Id));
        cut.Find("[data-testid='tab-guide']").Click();
        cut.WaitForAssertion(() =>
            cut.FindAll("[data-testid='guide-print']").Count.Should().Be(1));
        cut.Find("[data-testid='guide-print']").Click();

        api.Verify(a => a.GetGuidePrintHtmlAsync(c.Id, It.IsAny<CancellationToken>()), Times.Once);
        JSInterop.VerifyInvoke("vananBizReg.openPrint", 1);
    }

    // ── BR-9: portal-export (autofill cổng ĐKKD) ────────────────────────────

    [Fact]
    public void Detail_Dossier_PortalExportButton_DownloadsJson()
    {
        var c = Case();
        var api = DetailSetup(c);
        api.Setup(a => a.GetPortalExportJsonAsync(c.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync("""{"portalForm":"dn","fields":{"nameVi":"CONG TY ABC"}}""");

        var cut = RenderComponent<BizRegCaseDetail>(p => p.Add(x => x.Id, c.Id));
        cut.Find("[data-testid='tab-dossier']").Click();
        cut.WaitForAssertion(() =>
        {
            cut.FindAll("[data-testid='portal-export']").Count.Should().Be(1);
            cut.FindAll("[data-testid='portal-fill-bookmarklet']").Count.Should().Be(1);
        });
        cut.Find("[data-testid='portal-export']").Click();

        api.Verify(a => a.GetPortalExportJsonAsync(c.Id, It.IsAny<CancellationToken>()), Times.Once);
        var inv = JSInterop.VerifyInvoke("vananBizReg.downloadJson", 1)[0];
        inv.Arguments[0].ToString().Should().Contain("portalForm");
        inv.Arguments[1].ToString().Should().StartWith("portal-").And.EndWith(".json");
    }
}
