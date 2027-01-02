using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using VanAn.Core.Tests.Helpers;
using VanAn.CoreHub.Infrastructure;
using VanAn.CoreHub.Tests.TestInfrastructure;
using VanAn.CoreHub.Services;
using VanAn.CoreHub.Services.BusinessRegistration;
using VanAn.CoreHub.Services.Ocr;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Common;
using VanAn.Shared.Domain.Aggregates.BusinessRegistrationAggregate;
using VanAn.Shared.Domain.Aggregates.SystemSettingAggregate;
using Xunit;
using CaseStatus = VanAn.Shared.Domain.Aggregates.BusinessRegistrationAggregate.BusinessRegistrationCase.CaseStatus;
using LegalForm = VanAn.Shared.Domain.Aggregates.BusinessRegistrationAggregate.BusinessRegistrationCase.LegalForm;
using CaseKind = VanAn.Shared.Domain.Aggregates.BusinessRegistrationAggregate.BusinessRegistrationCase.CaseKind;
using SubmissionMode = VanAn.Shared.Domain.Aggregates.BusinessRegistrationAggregate.BusinessRegistrationCase.SubmissionMode;

namespace VanAn.Core.Tests.Services.BusinessRegistration;

/// <summary>
/// BR-2 TDD: RegistrationProcedureRegistry + 6 strategies ValidateProfile +
/// RegistrationCaseService (alias/docs/transition) + VsicCatalog + OCR Cccd parse.
/// </summary>
public class RegistrationIntakeTests
{
    // ── Helpers ────────────────────────────────────────────────────────────

    private static BusinessRegistrationCase NewCase(
        LegalForm form = LegalForm.TnhhOneMember,
        CaseKind kind = CaseKind.NewRegistration,
        Guid? linked = null)
        => BusinessRegistrationCase.Create(kind, form, SubmissionMode.Owner, linked);

    private static CaseMember Member(BusinessRegistrationCase c, string name,
        bool legalRep = false, bool beneficial = false,
        decimal? capital = null, decimal? pct = null)
    {
        var m = CaseMember.Create(c, name, legalRep, beneficial);
        m.Update(name, "012345678901", "HN", capital, pct, legalRep, beneficial);
        return m;
    }

    private static CaseDocument Doc(BusinessRegistrationCase c, string kind, bool verified = false)
    {
        var d = CaseDocument.Create(c, kind, $"bizreg/{Guid.NewGuid():N}.jpg");
        if (verified) d.MarkVerified(Guid.NewGuid());
        return d;
    }

    private static CaseProfileData ValidProfile(decimal? capital = 500_000_000m) => new()
    {
        ProposedNames = new List<string> { "Công ty ABC" },
        HeadquartersAddress = "123 Đường X, Hà Nội",
        CharterCapital = capital,
        VsicCodes = new List<string> { "4711" },
        LegalRepresentativeName = "Nguyen Van A",
        DeclaredNoBeneficialOwner = false
    };

    private static IRegistrationProcedureStrategy Strategy(string code)
    {
        var sp = new ServiceCollection().AddBusinessRegistrationModule().BuildServiceProvider();
        var registry = sp.GetRequiredService<RegistrationProcedureRegistry>();
        return registry.ResolveStrategy(code)!;
    }

    private static List<string> Validate(string code, CaseProfileData profile,
        List<CaseMember> members, List<CaseDocument>? docs = null)
        => Strategy(code).ValidateProfile(profile, members, docs ?? new List<CaseDocument>()).ToList();

    private static RegistrationCaseService NewService(VanAnDbContext db,
        RegistrationProcedureRegistry? registry = null, IOcrAssistService? ocr = null,
        IR2StorageService? r2 = null)
        => new(db,
            registry ?? new ServiceCollection().AddBusinessRegistrationModule()
                .BuildServiceProvider().GetRequiredService<RegistrationProcedureRegistry>(),
            ocr,
            NullLogger<RegistrationCaseService>.Instance,
            r2Storage: r2);

    // ══ 1. Registry ═════════════════════════════════════════════════════════

    [Fact(DisplayName = "Registry_ModuleRegistration_ResolvesAll6Strategies")]
    public void Registry_ModuleRegistration_ResolvesAll6Strategies()
    {
        var sp = new ServiceCollection().AddBusinessRegistrationModule().BuildServiceProvider();
        var registry = sp.GetRequiredService<RegistrationProcedureRegistry>();

        registry.All.Should().HaveCount(12); // 6 new-registration + 6 amendment (BR-6)
        foreach (var def in registry.All)
            registry.ResolveStrategy(def.Code).Should().NotBeNull($"strategy for {def.Code} phải đăng ký");
    }

    [Theory(DisplayName = "Registry_ResolveByCode")]
    [InlineData("DN_NEW_TNHH1", LegalForm.TnhhOneMember)]
    [InlineData("DN_NEW_TNHH2", LegalForm.TnhhMultiMember)]
    [InlineData("DN_NEW_CP", LegalForm.JointStock)]
    [InlineData("DN_NEW_DNTN", LegalForm.PrivateEnterprise)]
    [InlineData("HKD_NEW", LegalForm.HouseholdBusiness)]
    [InlineData("HTX_NEW", LegalForm.Cooperative)]
    public void Registry_ResolveByCode(string code, LegalForm form)
    {
        var sp = new ServiceCollection().AddBusinessRegistrationModule().BuildServiceProvider();
        var registry = sp.GetRequiredService<RegistrationProcedureRegistry>();

        var def = registry.ResolveByCode(code);

        def.Should().NotBeNull();
        def!.Form.Should().Be(form);
        def.Kind.Should().Be(CaseKind.NewRegistration);
    }

    [Fact(DisplayName = "Registry_UnknownCode_ReturnsNull")]
    public void Registry_UnknownCode_ReturnsNull()
    {
        var registry = new RegistrationProcedureRegistry();

        registry.ResolveByCode("NOSUCH").Should().BeNull();
        registry.ResolveStrategy("NOSUCH").Should().BeNull();
    }

    [Fact(DisplayName = "Registry_DuplicateCode_Throws")]
    public void Registry_DuplicateCode_Throws()
    {
        var registry = new RegistrationProcedureRegistry();
        registry.Register(new NewTnhh1Strategy(new VsicCatalog()));

        var act = () => registry.Register(new NewTnhh1Strategy(new VsicCatalog()));

        act.Should().Throw<InvalidOperationException>().WithMessage("*DN_NEW_TNHH1*");
    }

    // ══ 2. Strategy ValidateProfile — TNHH1 ════════════════════════════════

    [Fact(DisplayName = "Tnhh1_ValidProfile_SingleOwnerMember_NoErrors")]
    public void Tnhh1_Valid_NoErrors()
    {
        var c = NewCase(LegalForm.TnhhOneMember);
        var members = new List<CaseMember> { Member(c, "Nguyen Van A", legalRep: true, beneficial: true, capital: 500_000_000m, pct: 100m) };

        Validate("DN_NEW_TNHH1", ValidProfile(), members).Should().BeEmpty();
    }

    [Fact(DisplayName = "Tnhh1_ZeroOrTwoMembers_Errors")]
    public void Tnhh1_MemberCount_Errors()
    {
        var c = NewCase(LegalForm.TnhhOneMember);

        Validate("DN_NEW_TNHH1", ValidProfile(), new List<CaseMember>())
            .Should().Contain(e => e.Contains("member") || e.Contains("thành viên"));

        var two = new List<CaseMember>
        {
            Member(c, "A", legalRep: true, beneficial: true, capital: 300_000_000m, pct: 60m),
            Member(c, "B", capital: 200_000_000m, pct: 40m)
        };
        Validate("DN_NEW_TNHH1", ValidProfile(), two)
            .Should().Contain(e => e.Contains("1") || e.Contains("một"));
    }

    [Fact(DisplayName = "Tnhh1_SoleMember_NotLegalRep_Error")]
    public void Tnhh1_NotLegalRep_Error()
    {
        var c = NewCase(LegalForm.TnhhOneMember);
        var members = new List<CaseMember> { Member(c, "A", legalRep: false, beneficial: true, capital: 500_000_000m, pct: 100m) };

        Validate("DN_NEW_TNHH1", ValidProfile(), members)
            .Should().Contain(e => e.Contains("đại diện") || e.Contains("LegalRepresentative") || e.Contains("chủ sở hữu"));
    }

    // BUG-B4-1 (QC): profile thiếu legalRepresentativeName → validation phải bắt,
    // không để generate-pack fail ngầm "Thiếu params P.1".
    [Fact(DisplayName = "Profile_MissingLegalRepName_Error")]
    public void MissingLegalRepName_Error()
    {
        var profile = ValidProfile(capital: null) with { LegalRepresentativeName = null };
        var c = NewCase(LegalForm.HouseholdBusiness);
        var members = new List<CaseMember> { Member(c, "Chu Ho", legalRep: true) };

        Validate("HKD_NEW", profile, members,
                new List<CaseDocument> { Doc(c, "quyen_dia_diem", verified: true) })
            .Should().Contain(e => e.Contains("legalRepresentativeName") || e.Contains("đại diện"));
    }

    // ══ 3. TNHH2+ / CP / DNTN ══════════════════════════════════════════════

    [Fact(DisplayName = "Tnhh2_Valid_TwoMembers_CapitalMatches")]
    public void Tnhh2_Valid()
    {
        var c = NewCase(LegalForm.TnhhMultiMember);
        var members = new List<CaseMember>
        {
            Member(c, "A", legalRep: true, beneficial: true, capital: 300_000_000m, pct: 60m),
            Member(c, "B", beneficial: true, capital: 200_000_000m, pct: 40m)
        };

        Validate("DN_NEW_TNHH2", ValidProfile(500_000_000m), members).Should().BeEmpty();
    }

    [Fact(DisplayName = "Tnhh2_OneMember_Error")]
    public void Tnhh2_OneMember_Error()
    {
        var c = NewCase(LegalForm.TnhhMultiMember);
        var members = new List<CaseMember> { Member(c, "A", legalRep: true, beneficial: true) };

        Validate("DN_NEW_TNHH2", ValidProfile(), members)
            .Should().Contain(e => e.Contains("2") || e.Contains("thành viên"));
    }

    [Fact(DisplayName = "Tnhh2_CapitalMismatch_Error")]
    public void Tnhh2_CapitalMismatch_Error()
    {
        var c = NewCase(LegalForm.TnhhMultiMember);
        var members = new List<CaseMember>
        {
            Member(c, "A", legalRep: true, beneficial: true, capital: 300_000_000m, pct: 60m),
            Member(c, "B", beneficial: true, capital: 100_000_000m, pct: 40m)
        };

        Validate("DN_NEW_TNHH2", ValidProfile(500_000_000m), members)
            .Should().Contain(e => e.Contains("vốn") || e.Contains("Capital"));
    }

    [Fact(DisplayName = "Tnhh2_SharePercentOver100_Error")]
    public void Tnhh2_PercentOver100_Error()
    {
        var c = NewCase(LegalForm.TnhhMultiMember);
        var members = new List<CaseMember>
        {
            Member(c, "A", legalRep: true, beneficial: true, capital: 300_000_000m, pct: 80m),
            Member(c, "B", beneficial: true, capital: 200_000_000m, pct: 60m)
        };

        Validate("DN_NEW_TNHH2", ValidProfile(500_000_000m), members)
            .Should().Contain(e => e.Contains("100") || e.Contains("%") || e.Contains("tỷ lệ"));
    }

    [Fact(DisplayName = "Tnhh2_NoBeneficialOwner_NotDeclared_Error")]
    public void Tnhh2_NoCshl_Error()
    {
        var c = NewCase(LegalForm.TnhhMultiMember);
        var members = new List<CaseMember>
        {
            Member(c, "A", legalRep: true, capital: 300_000_000m, pct: 60m),
            Member(c, "B", capital: 200_000_000m, pct: 40m)
        };

        Validate("DN_NEW_TNHH2", ValidProfile(500_000_000m), members)
            .Should().Contain(e => e.Contains("hưởng lợi") || e.Contains("CSHL") || e.Contains("Beneficial"));
    }

    [Fact(DisplayName = "Tnhh2_NoBeneficialOwner_Declared_Ok")]
    public void Tnhh2_NoCshl_Declared_Ok()
    {
        var c = NewCase(LegalForm.TnhhMultiMember);
        var members = new List<CaseMember>
        {
            Member(c, "A", legalRep: true, capital: 300_000_000m, pct: 60m),
            Member(c, "B", capital: 200_000_000m, pct: 40m)
        };
        var profile = ValidProfile(500_000_000m) with { DeclaredNoBeneficialOwner = true };

        Validate("DN_NEW_TNHH2", profile, members).Should().BeEmpty();
    }

    [Fact(DisplayName = "Cp_Requires3FoundingShareholders")]
    public void Cp_Requires3()
    {
        var c = NewCase(LegalForm.JointStock);
        var two = new List<CaseMember>
        {
            Member(c, "A", legalRep: true, beneficial: true, capital: 300_000_000m, pct: 60m),
            Member(c, "B", beneficial: true, capital: 200_000_000m, pct: 40m)
        };
        Validate("DN_NEW_CP", ValidProfile(), two)
            .Should().Contain(e => e.Contains("3") || e.Contains("cổ đông"));

        var three = new List<CaseMember>
        {
            Member(c, "A", legalRep: true, beneficial: true, capital: 200_000_000m, pct: 40m),
            Member(c, "B", beneficial: true, capital: 150_000_000m, pct: 30m),
            Member(c, "C", beneficial: true, capital: 150_000_000m, pct: 30m)
        };
        Validate("DN_NEW_CP", ValidProfile(), three).Should().BeEmpty();
    }

    [Fact(DisplayName = "Dntn_ExactlyOneMember")]
    public void Dntn_ExactlyOne()
    {
        var c = NewCase(LegalForm.PrivateEnterprise);
        var one = new List<CaseMember> { Member(c, "A", legalRep: true, beneficial: true) };
        Validate("DN_NEW_DNTN", ValidProfile(), one).Should().BeEmpty();

        var two = new List<CaseMember> { Member(c, "A", legalRep: true, beneficial: true), Member(c, "B") };
        Validate("DN_NEW_DNTN", ValidProfile(), two).Should().NotBeEmpty();
    }

    // ══ 4. HKD / HTX ═══════════════════════════════════════════════════════

    [Fact(DisplayName = "Hkd_Valid_OwnerOnly_WithQuyenDiaDiem")]
    public void Hkd_Valid()
    {
        var c = NewCase(LegalForm.HouseholdBusiness);
        var members = new List<CaseMember> { Member(c, "A", legalRep: true) };
        var docs = new List<CaseDocument> { Doc(c, "quyen_dia_diem", verified: true) };

        Validate("HKD_NEW", ValidProfile(capital: null), members, docs).Should().BeEmpty();
    }

    [Fact(DisplayName = "Hkd_MissingQuyenDiaDiem_Error")]
    public void Hkd_MissingQuyenDiaDiem_Error()
    {
        var c = NewCase(LegalForm.HouseholdBusiness);
        var members = new List<CaseMember> { Member(c, "A", legalRep: true) };

        Validate("HKD_NEW", ValidProfile(capital: null), members, new List<CaseDocument>())
            .Should().Contain(e => e.Contains("quyen_dia_diem") || e.Contains("địa điểm"));
    }

    [Fact(DisplayName = "Hkd_CharterCapitalSet_Error")]
    public void Hkd_CharterCapital_Error()
    {
        var c = NewCase(LegalForm.HouseholdBusiness);
        var members = new List<CaseMember> { Member(c, "A", legalRep: true) };
        var docs = new List<CaseDocument> { Doc(c, "quyen_dia_diem", true) };

        Validate("HKD_NEW", ValidProfile(capital: 100_000_000m), members, docs)
            .Should().Contain(e => e.Contains("vốn điều lệ") || e.Contains("CharterCapital") || e.Contains("không có vốn"));
    }

    [Fact(DisplayName = "Hkd_MultiMember_NoLegalRepOrMinutes_Error")]
    public void Hkd_MultiMember_Errors()
    {
        var c = NewCase(LegalForm.HouseholdBusiness);
        var members = new List<CaseMember> { Member(c, "A"), Member(c, "B") }; // không ai là chủ hộ
        var docs = new List<CaseDocument> { Doc(c, "quyen_dia_diem", true) };

        var errors = Validate("HKD_NEW", ValidProfile(capital: null), members, docs);
        errors.Should().Contain(e => e.Contains("chủ hộ") || e.Contains("đại diện"));
        errors.Should().Contain(e => e.Contains("minutes") || e.Contains("biên bản") || e.Contains("hộ gia đình"));
    }

    [Fact(DisplayName = "Htx_Under5Members_Error — BR-10: ngưỡng 5 theo Luật HTX 2023")]
    public void Htx_Under5_Error()
    {
        var c = NewCase(LegalForm.Cooperative);
        var members = Enumerable.Range(1, 4)
            .Select(i => Member(c, $"TV{i}", legalRep: i == 1)).ToList();
        var docs = new List<CaseDocument> { Doc(c, "chuong_trinh_hd", true) };

        Validate("HTX_NEW", ValidProfile(capital: null), members, docs)
            .Should().Contain(e => e.Contains("5"));
    }

    [Fact(DisplayName = "Htx_Valid_5Members_WithChuongTrinhHd — BR-10: 5 thành viên đủ điều kiện")]
    public void Htx_Valid()
    {
        var c = NewCase(LegalForm.Cooperative);
        var members = Enumerable.Range(1, 5)
            .Select(i => Member(c, $"TV{i}", legalRep: i == 1)).ToList();
        var docs = new List<CaseDocument> { Doc(c, "chuong_trinh_hd", true) };

        Validate("HTX_NEW", ValidProfile(capital: null), members, docs).Should().BeEmpty();
    }

    [Fact(DisplayName = "Htx_MissingChuongTrinhHd_Error")]
    public void Htx_MissingChuongTrinhHd_Error()
    {
        var c = NewCase(LegalForm.Cooperative);
        var members = Enumerable.Range(1, 7)
            .Select(i => Member(c, $"TV{i}", legalRep: i == 1)).ToList();

        Validate("HTX_NEW", ValidProfile(capital: null), members, new List<CaseDocument>())
            .Should().Contain(e => e.Contains("chuong_trinh_hd") || e.Contains("chương trình"));
    }

    // ══ 5. RegistrationCaseService (EF) ════════════════════════════════════

    [Fact(DisplayName = "CaseService_Create_GeneratesGmailAlias_Default")]
    public async Task Create_GmailAlias_Default()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var svc = NewService(scope.Context);

        var c = await svc.CreateCaseAsync(CaseKind.NewRegistration, LegalForm.TnhhOneMember,
            SubmissionMode.Owner, null, "admin", CancellationToken.None);

        c.CaseMailAlias.Should().Be($"dkkd.vanan+brc{c.Id.ToString("N")[..8]}@gmail.com");
    }

    [Fact(DisplayName = "CaseService_Create_GeneratesBrevoAlias_WhenProviderBrevo")]
    public async Task Create_BrevoAlias_WhenConfigured()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var db = scope.Context;
        var tenant = new TenantId(PlatformIds.PlatformTenant);
        db.SystemSettings.Add(new SystemSetting(tenant, "BizReg.MailIngest.Provider", "brevo"));
        db.SystemSettings.Add(new SystemSetting(tenant, "BizReg.MailIngest.Brevo.Domain", "hs.test.vn"));
        await db.SaveChangesAsync();
        var svc = NewService(db);

        var c = await svc.CreateCaseAsync(CaseKind.NewRegistration, LegalForm.TnhhOneMember,
            SubmissionMode.Owner, null, "admin", CancellationToken.None);

        c.CaseMailAlias.Should().Be($"brc-{c.Id.ToString("N")[..8]}@hs.test.vn");
    }

    [Fact(DisplayName = "CaseService_Transition_AppendsPersistedHistory")]
    public async Task Transition_AppendsHistory()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var db = scope.Context;
        var svc = NewService(db);
        var c = await svc.CreateCaseAsync(CaseKind.NewRegistration, LegalForm.TnhhOneMember,
            SubmissionMode.Owner, null, null, CancellationToken.None);

        await svc.TransitionAsync(c.Id, CaseStatus.CollectingDocs, note: "bắt đầu", byUserId: null,
            closeReason: null, source: "manual", CancellationToken.None);

        var count = await db.BusinessRegistrationCaseStatusHistories.IgnoreQueryFilters()
            .CountAsync(h => h.CaseId == c.Id && h.ToStatus == CaseStatus.CollectingDocs);
        count.Should().Be(1);
        (await db.BusinessRegistrationCases.IgnoreQueryFilters().SingleAsync(x => x.Id == c.Id))
            .Status.Should().Be(CaseStatus.CollectingDocs);
    }

    [Fact(DisplayName = "CaseService_DocsReadyGate_BlockedUntilRequiredDocsVerified")]
    public async Task DocsReady_Gate()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var db = scope.Context;
        var svc = NewService(db);
        var c = await svc.CreateCaseAsync(CaseKind.NewRegistration, LegalForm.HouseholdBusiness,
            SubmissionMode.Owner, null, null, CancellationToken.None);

        await svc.TransitionAsync(c.Id, CaseStatus.CollectingDocs, null, null, null, "manual", CancellationToken.None);

        // Thiếu doc bắt buộc → không cho sang DocsReady
        var blocked = () => svc.TransitionAsync(c.Id, CaseStatus.DocsReady, null, null, null, "manual", CancellationToken.None);
        await blocked.Should().ThrowAsync<InvalidOperationException>();

        // Attach đủ nhưng chưa verify → vẫn chặn
        var d1 = await svc.AttachDocumentAsync(c.Id, "cccd_front", "bizreg/a.jpg", CancellationToken.None);
        var d2 = await svc.AttachDocumentAsync(c.Id, "quyen_dia_diem", "bizreg/b.jpg", CancellationToken.None);
        await blocked.Should().ThrowAsync<InvalidOperationException>();

        // Verify xong → cho qua
        await svc.VerifyDocumentAsync(d1.Id, Guid.NewGuid(), CancellationToken.None);
        await svc.VerifyDocumentAsync(d2.Id, Guid.NewGuid(), CancellationToken.None);
        await svc.TransitionAsync(c.Id, CaseStatus.DocsReady, null, null, null, "manual", CancellationToken.None);

        (await db.BusinessRegistrationCases.IgnoreQueryFilters().SingleAsync(x => x.Id == c.Id))
            .Status.Should().Be(CaseStatus.DocsReady);
    }

    [Fact(DisplayName = "CaseService_InvalidTransition_ThrowsDomainError")]
    public async Task InvalidTransition_Throws()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var svc = NewService(scope.Context);
        var c = await svc.CreateCaseAsync(CaseKind.NewRegistration, LegalForm.TnhhOneMember,
            SubmissionMode.Owner, null, null, CancellationToken.None);

        var act = () => svc.TransitionAsync(c.Id, CaseStatus.Issued, null, null, null, "manual", CancellationToken.None);
        await act.Should().ThrowAsync<InvalidOperationException>();
    }

    [Fact(DisplayName = "CaseService_UpdateProfile_InvalidJson_ReturnsErrors")]
    public async Task UpdateProfile_InvalidJson_Errors()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var svc = NewService(scope.Context);
        var c = await svc.CreateCaseAsync(CaseKind.NewRegistration, LegalForm.TnhhOneMember,
            SubmissionMode.Owner, null, null, CancellationToken.None);

        var errors = await svc.UpdateProfileAsync(c.Id, "{not-json", CancellationToken.None);
        errors.Should().NotBeEmpty();
    }

    [Fact(DisplayName = "CaseService_UpdateProfile_ValidJson_Persists")]
    public async Task UpdateProfile_Valid_Persists()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var db = scope.Context;
        var svc = NewService(db);
        var c = await svc.CreateCaseAsync(CaseKind.NewRegistration, LegalForm.TnhhOneMember,
            SubmissionMode.Owner, null, null, CancellationToken.None);

        var errors = await svc.UpdateProfileAsync(c.Id,
            """{"proposedNames":["ABC"],"headquartersAddress":"HN","charterCapital":100,"vsicCodes":["4711"]}""",
            CancellationToken.None);

        errors.Should().BeEmpty();
        (await db.BusinessRegistrationCases.IgnoreQueryFilters().SingleAsync(x => x.Id == c.Id))
            .ProfileJson.Should().Contain("proposedNames");
    }

    [Fact(DisplayName = "CaseService_RunCccdOcr_WritesExtraction_NotVerified")]
    public async Task OcrCccd_WritesExtraction_NotVerified()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var db = scope.Context;
        var ocr = new FakeOcrAssist(new OcrAssistResponse("gemini", OcrAssistKind.Cccd,
            Name: "NGUYEN VAN A", Address: "Ha Noi",
            CccdNumber: "001234567890", DateOfBirth: "01/01/1990",
            IssueDate: "01/01/2021", IssuePlace: "CCSQLL"));
        var svc = NewService(db, ocr: ocr, r2: new FakeR2());
        var c = await svc.CreateCaseAsync(CaseKind.NewRegistration, LegalForm.TnhhOneMember,
            SubmissionMode.Owner, null, null, CancellationToken.None);
        var doc = await svc.AttachDocumentAsync(c.Id, "cccd_front", "bizreg/x.jpg", CancellationToken.None);

        var ok = await svc.RunCccdOcrAsync(doc.Id, CancellationToken.None);

        ok.Should().BeTrue();
        ocr.LastRequest!.ImageBase64.Should().NotBeNullOrEmpty(); // BR-8 fix: base64 channel (R2Key ≠ URL)
        var loaded = await db.BusinessRegistrationCaseDocuments.IgnoreQueryFilters()
            .SingleAsync(d => d.Id == doc.Id);
        loaded.ExtractedJson.Should().Contain("001234567890");
        loaded.VerifiedByAdmin.Should().BeFalse(); // FR-03: human-review bắt buộc
    }

    [Fact(DisplayName = "CaseService_RunCccdOcr_NoR2_ReturnsFalse")]
    public async Task OcrCccd_NoR2_ReturnsFalse()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var db = scope.Context;
        var svc = NewService(db, ocr: new FakeOcrAssist(new OcrAssistResponse("gemini", OcrAssistKind.Cccd)));
        var c = await svc.CreateCaseAsync(CaseKind.NewRegistration, LegalForm.TnhhOneMember,
            SubmissionMode.Owner, null, null, CancellationToken.None);
        var doc = await svc.AttachDocumentAsync(c.Id, "cccd_front", "bizreg/x.jpg", CancellationToken.None);

        (await svc.RunCccdOcrAsync(doc.Id, CancellationToken.None)).Should().BeFalse();
    }

    [Fact(DisplayName = "CaseService_UpdateMember_PersistsFields")]
    public async Task UpdateMember_Persists()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var db = scope.Context;
        var svc = NewService(db);
        var c = await svc.CreateCaseAsync(CaseKind.NewRegistration, LegalForm.TnhhOneMember,
            SubmissionMode.Owner, null, null, CancellationToken.None);
        var m = await svc.AddMemberAsync(c.Id,
            new CaseMemberInput("A", null, null, null, null, false, false),
            CancellationToken.None);

        var dob = new DateTime(1990, 5, 15);
        var upd = await svc.UpdateMemberAsync(c.Id, m.Id,
            new CaseMemberInput("B", "0123", "HN", 100m, 50m, true, true,
                dob, "M", "0901234567", "b@x.vn", "Phường Test", "Hà Nội"),
            CancellationToken.None);

        upd.FullName.Should().Be("B");
        upd.CccdNumber.Should().Be("0123");
        upd.Address.Should().Be("HN");
        upd.IsLegalRepresentative.Should().BeTrue();
        upd.DateOfBirth.Should().Be(dob);
        upd.Gender.Should().Be("M");
        upd.Ward.Should().Be("Phường Test");
        var loaded = await db.BusinessRegistrationCaseMembers.IgnoreQueryFilters()
            .SingleAsync(x => x.Id == m.Id);
        loaded.FullName.Should().Be("B");
    }

    private sealed class FakeOcrAssist(OcrAssistResponse response) : IOcrAssistService
    {
        public OcrAssistRequest? LastRequest { get; private set; }
        public Task<OcrAssistResponse> AssistAsync(OcrAssistRequest request, CancellationToken ct)
        {
            LastRequest = request;
            return Task.FromResult(response);
        }
    }

    private sealed class FakeR2 : IR2StorageService
    {
        public Task<byte[]?> GetObjectBytesAsync(string key, CancellationToken ct = default)
            => Task.FromResult<byte[]?>(new byte[] { 1, 2, 3 });
        public string GetPresignedUploadUrl(string key, string contentType, int ttlMinutes = 15) => "";
        public string GetPresignedDownloadUrl(string key, int ttlMinutes = 60) => "";
        public string GenerateKey(string prefix, Guid tenantId) => "";
        public Task<bool> UploadObjectAsync(string key, string base64Data, string contentType)
            => Task.FromResult(true);
        public Task<List<S3ObjectInfo>> ListObjectsByPrefixAsync(string prefix, CancellationToken ct = default)
            => Task.FromResult(new List<S3ObjectInfo>());
        public Task<int> DeleteObjectsAsync(IEnumerable<string> keys, CancellationToken ct = default)
            => Task.FromResult(0);
    }

    // ══ 6. VSIC catalog ════════════════════════════════════════════════════

    [Fact(DisplayName = "Vsic_Search_NoDiacritics_MatchesName")]
    public void Vsic_Search_NoDiacritics()
    {
        var catalog = new VsicCatalog();

        var results = catalog.Search("nha hang");

        results.Should().NotBeEmpty();
        results.Should().Contain(v => v.Code.StartsWith("56"));
    }

    [Fact(DisplayName = "Vsic_Search_ByCodePrefix")]
    public void Vsic_Search_ByCode()
    {
        var catalog = new VsicCatalog();

        var results = catalog.Search("4711");

        results.Should().Contain(v => v.Code == "4711");
    }

    [Fact(DisplayName = "Vsic_Find_ConditionalFlag")]
    public void Vsic_Conditional()
    {
        var catalog = new VsicCatalog();

        // 4711 bán lẻ tổng hợp — không có điều kiện
        catalog.Find("4711")!.IsConditional.Should().BeFalse();
        // 8520 giáo dục tiểu học — ngành có điều kiện
        catalog.Find("8520")!.IsConditional.Should().BeTrue();
        catalog.Find("8520")!.ConditionNote.Should().NotBeNullOrWhiteSpace();
    }

    [Fact(DisplayName = "Vsic_Find_Missing_ReturnsNull")]
    public void Vsic_Missing()
    {
        new VsicCatalog().Find("9999").Should().BeNull();
    }

    // ══ 7. OCR Cccd parse (Gemini provider internal) ═══════════════════════

    [Fact(DisplayName = "Gemini_ParseCccd_ExtractsAllFields")]
    public void Gemini_ParseCccd()
    {
        var provider = new GeminiOcrProvider(new HttpClient(), NullLogger<GeminiOcrProvider>.Instance);
        var json = """{"fullName":"NGUYEN VAN A","cccdNumber":"001234567890","dob":"01/01/1990","issueDate":"15/06/2021","issuePlace":"Cục Cảnh sát QLHC","address":"Số 1, Hà Nội"}""";

        var r = provider.ParseResponse(OcrAssistKind.Cccd, json);

        r.Should().NotBeNull();
        r!.Name.Should().Be("NGUYEN VAN A");
        r.CccdNumber.Should().Be("001234567890");
        r.DateOfBirth.Should().Be("01/01/1990");
        r.IssueDate.Should().Be("15/06/2021");
        r.IssuePlace.Should().Be("Cục Cảnh sát QLHC");
        r.Address.Should().Be("Số 1, Hà Nội");
    }

    [Fact(DisplayName = "Gemini_ParseCccd_PartialFields_Nulls")]
    public void Gemini_ParseCccd_Partial()
    {
        var provider = new GeminiOcrProvider(new HttpClient(), NullLogger<GeminiOcrProvider>.Instance);
        var json = """{"fullName":"TRAN B"}""";

        var r = provider.ParseResponse(OcrAssistKind.Cccd, json);

        r.Should().NotBeNull();
        r!.Name.Should().Be("TRAN B");
        r.CccdNumber.Should().BeNull();
        r.DateOfBirth.Should().BeNull();
    }
}
