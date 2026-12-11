using FluentAssertions;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Aggregates.IdentityDocumentAggregate;
using Xunit;

namespace VanAn.Core.Tests.Domain;

/// <summary>
/// DV-1 (2026-12-10): CustomerIdentityDocument domain tests — Create guards,
/// platform pseudo-tenant, transition matrix Pending→Verified/Rejected/Superseded.
/// </summary>
public class CustomerIdentityDocumentTests
{
    private static readonly Guid CustomerId = Guid.NewGuid();
    private static readonly Guid ReviewerId = Guid.NewGuid();

    private static CustomerIdentityDocument NewDoc()
        => CustomerIdentityDocument.Create(
            CustomerId, IdentityDocumentType.IdCardFront, "identity/k.jpg", "sha",
            "membership", consentVersion: "v1");

    // ── Create guards ──────────────────────────────────────────────────────

    [Fact]
    public void Create_Valid_Pending_AndPlatformTenant()
    {
        var doc = NewDoc();

        doc.Status.Should().Be(IdentityDocumentStatus.Pending);
        doc.TenantId.Value.Should().Be(VanAn.Shared.Domain.Common.PlatformIds.PlatformTenant);
        doc.CustomerId.Should().Be(CustomerId);
        doc.IsUsable().Should().BeTrue();
    }

    [Fact]
    public void Create_EmptyCustomer_Throws()
    {
        var act = () => CustomerIdentityDocument.Create(
            Guid.Empty, IdentityDocumentType.IdCardFront, "k.jpg", null, "manual");
        act.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void Create_EmptyR2Key_Throws()
    {
        var act = () => CustomerIdentityDocument.Create(
            CustomerId, IdentityDocumentType.IdCardFront, "", null, "manual");
        act.Should().Throw<ArgumentException>();
    }

    // ── Transitions ────────────────────────────────────────────────────────

    [Fact]
    public void MarkVerified_Pending_SetsFields()
    {
        var doc = NewDoc();

        doc.MarkVerified(ReviewerId);

        doc.Status.Should().Be(IdentityDocumentStatus.Verified);
        doc.VerifiedByUserId.Should().Be(ReviewerId);
        doc.VerifiedAt.Should().NotBeNull();
        doc.IsUsable().Should().BeTrue();
    }

    [Fact]
    public void MarkRejected_Pending_RequiresReason()
    {
        var doc = NewDoc();
        var act = () => doc.MarkRejected(ReviewerId, "  ");
        act.Should().Throw<ArgumentException>();

        doc.MarkRejected(ReviewerId, "Ảnh mờ");
        doc.Status.Should().Be(IdentityDocumentStatus.Rejected);
        doc.ReviewNote.Should().Be("Ảnh mờ");
        doc.IsUsable().Should().BeFalse();
    }

    [Fact]
    public void MarkVerified_OnRejected_Throws()   // terminal guard
    {
        var doc = NewDoc();
        doc.MarkRejected(ReviewerId, "bad");

        var act = () => doc.MarkVerified(ReviewerId);
        act.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void MarkSuperseded_FromPendingOrVerified()
    {
        var doc = NewDoc();
        doc.MarkSuperseded();
        doc.Status.Should().Be(IdentityDocumentStatus.Superseded);
        doc.IsUsable().Should().BeFalse();
    }

    [Fact]
    public void MarkSuperseded_OnRejected_Throws()
    {
        var doc = NewDoc();
        doc.MarkRejected(ReviewerId, "bad");

        var act = () => doc.MarkSuperseded();
        act.Should().Throw<InvalidOperationException>();
    }
}
