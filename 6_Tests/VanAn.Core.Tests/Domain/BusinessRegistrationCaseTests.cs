using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Aggregates.BusinessRegistrationAggregate;
using VanAn.Shared.Domain.Common;
using VanAn.CoreHub.Tests.TestInfrastructure;
using Xunit;
using CaseStatus = VanAn.Shared.Domain.Aggregates.BusinessRegistrationAggregate.BusinessRegistrationCase.CaseStatus;

namespace VanAn.Core.Tests.Domain;

/// <summary>
/// BR-1: domain tests cho BusinessRegistrationAggregate — state machine 11 trạng thái,
/// terminal guards, CloseReason bắt buộc, CaseStatusHistory luôn-ghi, pseudo-tenant fallback.
/// </summary>
public class BusinessRegistrationCaseTests
{
    private static BusinessRegistrationCase NewCase(
        BusinessRegistrationCase.CaseKind kind = BusinessRegistrationCase.CaseKind.NewRegistration,
        BusinessRegistrationCase.LegalForm form = BusinessRegistrationCase.LegalForm.TnhhOneMember,
        Guid? linked = null)
        => BusinessRegistrationCase.Create(kind, form,
            BusinessRegistrationCase.SubmissionMode.Owner, linked);

    // ── Create factory ─────────────────────────────────────────────────────

    [Fact(DisplayName = "Create_NewReg_NoLinked_UsesPlatformPseudoTenant")]
    public void Create_NewReg_NoLinked_UsesPlatformPseudoTenant()
    {
        var c = NewCase();

        c.TenantId.Value.Should().Be(PlatformIds.PlatformTenant);
        c.Status.Should().Be(CaseStatus.Draft);
        c.LinkedTenantId.Should().BeNull();
    }

    [Fact(DisplayName = "Create_Amendment_RequiresLinkedTenant")]
    public void Create_Amendment_RequiresLinkedTenant()
    {
        var act = () => BusinessRegistrationCase.Create(
            BusinessRegistrationCase.CaseKind.Amendment,
            BusinessRegistrationCase.LegalForm.JointStock,
            BusinessRegistrationCase.SubmissionMode.Service);

        act.Should().Throw<ArgumentException>().WithMessage("*LinkedTenantId*");
    }

    [Fact(DisplayName = "Create_Linked_UsesRealTenant")]
    public void Create_Linked_UsesRealTenant()
    {
        var tid = Guid.NewGuid();
        var c = NewCase(BusinessRegistrationCase.CaseKind.Amendment,
            BusinessRegistrationCase.LegalForm.HouseholdBusiness, tid);

        c.TenantId.Value.Should().Be(tid);
        c.LinkedTenantId.Should().Be(tid);
    }

    // ── Transition matrix ──────────────────────────────────────────────────

    [Fact(DisplayName = "Transition_HappyPath_DraftToCompleted")]
    public void Transition_HappyPath_DraftToCompleted()
    {
        var c = NewCase();

        foreach (var next in new[]
        {
            CaseStatus.CollectingDocs, CaseStatus.DocsReady, CaseStatus.PackGenerated,
            CaseStatus.ReadyToSubmit, CaseStatus.OwnerSubmitted, CaseStatus.Issued,
            CaseStatus.Completed
        })
        {
            var h = c.TransitionTo(next);
            c.Status.Should().Be(next);
            h.FromStatus.Should().NotBe(next);
            h.ToStatus.Should().Be(next);
            h.Source.Should().Be("manual");
        }

        c.IsTerminal().Should().BeTrue();
    }

    [Theory(DisplayName = "Transition_Invalid_Throws")]
    [InlineData(CaseStatus.DocsReady)]        // skip CollectingDocs
    [InlineData(CaseStatus.PackGenerated)]
    [InlineData(CaseStatus.Issued)]
    [InlineData(CaseStatus.Completed)]
    [InlineData(CaseStatus.Rejected)]         // Rejected chỉ từ OwnerSubmitted/Supplement
    public void Transition_FromDraft_Invalid_Throws(CaseStatus next)
    {
        var c = NewCase();

        var act = () => c.TransitionTo(next);

        act.Should().Throw<InvalidOperationException>().WithMessage("*Invalid transition*");
    }

    [Fact(DisplayName = "Transition_Terminal_BlocksFurther")]
    public void Transition_Terminal_BlocksFurther()
    {
        var c = NewCase();
        c.TransitionTo(CaseStatus.Withdrawn, closeReason: "khách hủy");

        var act = () => c.TransitionTo(CaseStatus.CollectingDocs);

        act.Should().Throw<InvalidOperationException>().WithMessage("*terminal*");
    }

    [Fact(DisplayName = "Transition_Withdrawn_RequiresCloseReason")]
    public void Transition_Withdrawn_RequiresCloseReason()
    {
        var c = NewCase();

        var act = () => c.TransitionTo(CaseStatus.Withdrawn);

        act.Should().Throw<ArgumentException>();
        c.Status.Should().Be(CaseStatus.Draft); // không đổi khi fail
    }

    [Fact(DisplayName = "Transition_Rejected_OnlyFromSubmittedOrSupplement")]
    public void Transition_Rejected_OnlyFromSubmittedOrSupplement()
    {
        var c = NewCase();
        c.TransitionTo(CaseStatus.CollectingDocs);

        var act = () => c.TransitionTo(CaseStatus.Rejected, closeReason: "từ chối");

        act.Should().Throw<InvalidOperationException>();
    }

    [Fact(DisplayName = "Transition_Supplement_LoopsBackToCollectingDocs")]
    public void Transition_Supplement_LoopsBackToCollectingDocs()
    {
        var c = NewCase();
        foreach (var s in new[] { CaseStatus.CollectingDocs, CaseStatus.DocsReady,
            CaseStatus.PackGenerated, CaseStatus.ReadyToSubmit, CaseStatus.OwnerSubmitted })
            c.TransitionTo(s);

        c.TransitionTo(CaseStatus.SupplementRequested, note: "thiếu biên bản họp");
        c.DossierVersionNote.Should().Be("thiếu biên bản họp");

        c.TransitionTo(CaseStatus.CollectingDocs);
        c.Status.Should().Be(CaseStatus.CollectingDocs);
    }

    [Fact(DisplayName = "Transition_OwnerSubmitted_StampsSubmittedAt")]
    public void Transition_OwnerSubmitted_StampsSubmittedAt()
    {
        var c = NewCase();
        foreach (var s in new[] { CaseStatus.CollectingDocs, CaseStatus.DocsReady,
            CaseStatus.PackGenerated, CaseStatus.ReadyToSubmit })
            c.TransitionTo(s);

        c.TransitionTo(CaseStatus.OwnerSubmitted);

        c.SubmittedAt.Should().NotBeNull();
    }

    // ── Members / docs / history tenant sync ───────────────────────────────

    [Fact(DisplayName = "Children_InheritCaseTenantId")]
    public void Children_InheritCaseTenantId()
    {
        var c = NewCase();

        var member = CaseMember.Create(c, "Nguyen Van A", isLegalRepresentative: true, isBeneficialOwner: true);
        var doc = CaseDocument.Create(c, "cccd_front", "bizreg/abc.jpg");
        var hist = c.TransitionTo(CaseStatus.CollectingDocs, source: "mail:123");

        member.TenantId.Value.Should().Be(PlatformIds.PlatformTenant);
        doc.TenantId.Value.Should().Be(PlatformIds.PlatformTenant);
        hist.TenantId.Value.Should().Be(PlatformIds.PlatformTenant);
        hist.Source.Should().Be("mail:123");
        member.CaseId.Should().Be(c.Id);
        doc.CaseId.Should().Be(c.Id);
        hist.CaseId.Should().Be(c.Id);
    }

    [Fact(DisplayName = "LinkTenant_SwitchesTenantScope")]
    public void LinkTenant_SwitchesTenantScope()
    {
        var c = NewCase();
        var realTenant = Guid.NewGuid();

        c.LinkTenant(realTenant);

        c.LinkedTenantId.Should().Be(realTenant);
        c.TenantId.Value.Should().Be(realTenant);
    }

    [Fact(DisplayName = "RecordIssuance_RequiresTaxCode")]
    public void RecordIssuance_RequiresTaxCode()
    {
        var c = NewCase();

        var act = () => c.RecordIssuance(" ");

        act.Should().Throw<ArgumentException>();
    }

    [Fact(DisplayName = "Doc_Verify_RequiresAdminUser")]
    public void Doc_Verify_RequiresAdminUser()
    {
        var c = NewCase();
        var doc = CaseDocument.Create(c, "cccd_front", "bizreg/x.jpg");
        doc.SetExtraction("{\"fullName\":\"Nguyen Van A\"}");

        doc.VerifiedByAdmin.Should().BeFalse();
        var act = () => doc.MarkVerified(Guid.Empty);
        act.Should().Throw<ArgumentException>();

        doc.MarkVerified(Guid.NewGuid());
        doc.VerifiedByAdmin.Should().BeTrue();
    }

    // ── EF round-trip ──────────────────────────────────────────────────────

    [Fact(DisplayName = "EF_RoundTrip_CaseWithChildren")]
    public async Task EF_RoundTrip_CaseWithChildren()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var db = scope.Context;

        var c = NewCase();
        var member = CaseMember.Create(c, "Nguyen Van A", true, true);
        var doc = CaseDocument.Create(c, "cccd_front", "bizreg/x.jpg");
        var hist = c.TransitionTo(CaseStatus.CollectingDocs, note: "bắt đầu thu giấy tờ");

        db.BusinessRegistrationCases.Add(c);
        db.BusinessRegistrationCaseMembers.Add(member);
        db.BusinessRegistrationCaseDocuments.Add(doc);
        db.BusinessRegistrationCaseStatusHistories.Add(hist);
        await db.SaveChangesAsync();

        var loaded = await db.BusinessRegistrationCases.FindAsync(c.Id);
        loaded.Should().NotBeNull();
        loaded!.Status.Should().Be(CaseStatus.CollectingDocs);
        // Case dùng pseudo-tenant → global tenant filter ẩn rows khỏi TestTenantProvider;
        // admin surface prod query với IgnoreQueryFilters (precedent DocumentTemplateService).
        (await db.BusinessRegistrationCaseMembers.IgnoreQueryFilters()
            .CountAsync(m => m.CaseId == c.Id)).Should().Be(1);
        (await db.BusinessRegistrationCaseStatusHistories.IgnoreQueryFilters()
            .CountAsync(h => h.CaseId == c.Id && h.ToStatus == CaseStatus.CollectingDocs)).Should().Be(1);
    }
}
