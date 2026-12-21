using FluentAssertions;
using VanAn.Shared.Domain;
using Xunit;

namespace VanAn.Core.Tests.Credentials;

/// <summary>
/// PR5A TDD T1–T5 — Domain model invariants for CredentialIssuer, CustomerCredential,
/// CustomerCredentialEvent, CustomerCredentialEvidence, and CredentialPresentation.
/// </summary>
public class CredentialDomainTests
{
    private static readonly Guid ActorId = Guid.Parse("11111111-1111-1111-1111-111111111101");
    private static readonly Guid ReviewerId = Guid.Parse("11111111-1111-1111-1111-111111111102");
    private static readonly Guid TenantA = Guid.Parse("22222222-2222-2222-2222-222222222201");
    private static readonly Guid CustomerA = Guid.Parse("33333333-3333-3333-3333-333333333301");
    private static readonly Guid IssuerA = Guid.Parse("44444444-4444-4444-4444-444444444401");
    private static readonly Guid MemberA = Guid.Parse("55555555-5555-5555-5555-555555555501");

    [Fact(DisplayName = "T1: CredentialIssuer.Create validates Platform/Htx/TenantPartner tenant + trust level + display name length")]
    public void T1_CredentialIssuer_Create_ValidatesInvariants()
    {
        var platform = CredentialIssuer.Create(
            CredentialIssuerType.Platform,
            tenantIdValue: null,
            displayName: "Vạn An Platform",
            legalName: "Công ty TNHH Vạn An",
            createdByUserId: ActorId);

        platform.Id.Should().Be(platform.CredentialIssuerId.Value);
        platform.IssuerType.Should().Be(CredentialIssuerType.Platform);
        platform.TrustLevel.Should().Be(CredentialIssuerTrustLevel.Official);
        platform.TenantIdValue.Should().BeNull();
        platform.Status.Should().Be(CredentialIssuerStatus.PendingReview);

        var htx = CredentialIssuer.Create(
            CredentialIssuerType.Htx,
            tenantIdValue: TenantA,
            displayName: "HTX Nông Nghiệp A",
            legalName: null,
            createdByUserId: ActorId);

        htx.TrustLevel.Should().Be(CredentialIssuerTrustLevel.Tenant);
        htx.TenantIdValue.Should().Be(TenantA);

        var partner = CredentialIssuer.Create(
            CredentialIssuerType.TenantPartner,
            tenantIdValue: TenantA,
            displayName: "Đối tác B",
            legalName: null,
            createdByUserId: ActorId);

        partner.TrustLevel.Should().Be(CredentialIssuerTrustLevel.Partner);
        partner.TenantIdValue.Should().Be(TenantA);

        // Platform must NOT have a tenant
        FluentActions.Invoking(() => CredentialIssuer.Create(
            CredentialIssuerType.Platform, TenantA, "Vạn An", null, ActorId))
            .Should().Throw<ArgumentException>();

        // Htx & TenantPartner MUST have a non-empty tenant
        FluentActions.Invoking(() => CredentialIssuer.Create(
            CredentialIssuerType.Htx, null, "HTX A", null, ActorId))
            .Should().Throw<ArgumentException>();
        FluentActions.Invoking(() => CredentialIssuer.Create(
            CredentialIssuerType.TenantPartner, Guid.Empty, "Partner A", null, ActorId))
            .Should().Throw<ArgumentException>();

        // Self trust level is reserved and rejected in v1
        FluentActions.Invoking(() => CredentialIssuer.Create(
            CredentialIssuerType.Platform, null, "Vạn An", null, ActorId, CredentialIssuerTrustLevel.Self))
            .Should().Throw<ArgumentException>();

        // Mismatched trust level rejected
        FluentActions.Invoking(() => CredentialIssuer.Create(
            CredentialIssuerType.Htx, TenantA, "HTX A", null, ActorId, CredentialIssuerTrustLevel.Official))
            .Should().Throw<ArgumentException>();

        // Display name length 3..120
        FluentActions.Invoking(() => CredentialIssuer.Create(
            CredentialIssuerType.Platform, null, "AB", null, ActorId))
            .Should().Throw<ArgumentException>();
        FluentActions.Invoking(() => CredentialIssuer.Create(
            CredentialIssuerType.Platform, null, new string('X', 121), null, ActorId))
            .Should().Throw<ArgumentException>();

        // Legal name max 200
        FluentActions.Invoking(() => CredentialIssuer.Create(
            CredentialIssuerType.Platform, null, "Valid Name", new string('L', 201), ActorId))
            .Should().Throw<ArgumentException>();
    }

    [Fact(DisplayName = "T2: Issuer transitions PendingReview->Active/Suspended/Revoked guard properly; terminal Revoked cannot reactivate")]
    public void T2_CredentialIssuer_LifecycleTransitions()
    {
        var issuer = CredentialIssuer.Create(
            CredentialIssuerType.Htx, TenantA, "HTX A", null, ActorId);

        issuer.Activate(ReviewerId, "Verified license");
        issuer.Status.Should().Be(CredentialIssuerStatus.Active);
        issuer.ReviewedByUserId.Should().Be(ReviewerId);
        issuer.ReviewedAt.Should().NotBeNull();
        issuer.ReviewNote.Should().Be("Verified license");

        // Active -> Active invalid
        FluentActions.Invoking(() => issuer.Activate(ReviewerId, "again"))
            .Should().Throw<InvalidOperationException>();

        // Active -> Suspended
        issuer.Suspend(ReviewerId, "Compliance review");
        issuer.Status.Should().Be(CredentialIssuerStatus.Suspended);

        // Suspended -> Active allowed
        issuer.Activate(ReviewerId, "Cleared");
        issuer.Status.Should().Be(CredentialIssuerStatus.Active);

        // Active -> Revoked (terminal)
        issuer.Revoke(ReviewerId, "Terminated");
        issuer.Status.Should().Be(CredentialIssuerStatus.Revoked);

        // Terminal Revoked cannot Activate, Suspend, or Revoke again
        FluentActions.Invoking(() => issuer.Activate(ReviewerId, "try"))
            .Should().Throw<InvalidOperationException>();
        FluentActions.Invoking(() => issuer.Suspend(ReviewerId, "try"))
            .Should().Throw<InvalidOperationException>();
        FluentActions.Invoking(() => issuer.Revoke(ReviewerId, "try"))
            .Should().Throw<InvalidOperationException>();
    }

    [Fact(DisplayName = "T3: CustomerCredential.Issue validates customer/issuer/type/expires; initial status Active")]
    public void T3_CustomerCredential_Issue_Validates()
    {
        var now = DateTime.UtcNow;
        var cred = CustomerCredential.Issue(
            CustomerA, IssuerA, CustomerCredentialType.IdentityVerified,
            now, now.AddYears(1), sourceMemberId: null, metadataJson: "{\"level\":\"verified\"}");

        cred.Id.Should().Be(cred.CustomerCredentialId.Value);
        cred.CustomerId.Should().Be(CustomerA);
        cred.IssuerId.Should().Be(IssuerA);
        cred.CredentialType.Should().Be(CustomerCredentialType.IdentityVerified);
        cred.Status.Should().Be(CustomerCredentialStatus.Active);
        cred.IsActiveAt(now).Should().BeTrue();
        cred.IsActiveAt(now.AddYears(2)).Should().BeFalse();

        // HtxMemberActive requires SourceMemberId
        var htxCred = CustomerCredential.Issue(
            CustomerA, IssuerA, CustomerCredentialType.HtxMemberActive,
            now, expiresAtUtc: null, sourceMemberId: MemberA);
        htxCred.SourceMemberId.Should().Be(MemberA);

        FluentActions.Invoking(() => CustomerCredential.Issue(
            CustomerA, IssuerA, CustomerCredentialType.HtxMemberActive, now, sourceMemberId: null))
            .Should().Throw<ArgumentException>();

        // Empty customer or issuer
        FluentActions.Invoking(() => CustomerCredential.Issue(
            Guid.Empty, IssuerA, CustomerCredentialType.IdentityVerified, now))
            .Should().Throw<ArgumentException>();
        FluentActions.Invoking(() => CustomerCredential.Issue(
            CustomerA, Guid.Empty, CustomerCredentialType.IdentityVerified, now))
            .Should().Throw<ArgumentException>();

        // ExpiresAt <= IssuedAt rejected
        FluentActions.Invoking(() => CustomerCredential.Issue(
            CustomerA, IssuerA, CustomerCredentialType.IdentityVerified, now, expiresAtUtc: now.AddMinutes(-1)))
            .Should().Throw<ArgumentException>();

        // MetadataJson > 1000 rejected
        FluentActions.Invoking(() => CustomerCredential.Issue(
            CustomerA, IssuerA, CustomerCredentialType.IdentityVerified, now, metadataJson: new string('a', 1001)))
            .Should().Throw<ArgumentException>();
    }

    [Fact(DisplayName = "T4: Credential invalid transitions throw; each valid transition emits matching event type")]
    public void T4_CustomerCredential_TransitionsAndEvents()
    {
        var now = DateTime.UtcNow;
        var cred = CustomerCredential.Issue(
            CustomerA, IssuerA, CustomerCredentialType.IdentityVerified, now);

        var suspendedEvt = cred.Suspend(ActorId, "review");
        cred.Status.Should().Be(CustomerCredentialStatus.Suspended);
        suspendedEvt.EventType.Should().Be(CredentialEventType.Suspended);
        suspendedEvt.CredentialId.Should().Be(cred.Id);

        var reactivatedEvt = cred.Reactivate(ActorId, "cleared");
        cred.Status.Should().Be(CustomerCredentialStatus.Active);
        reactivatedEvt.EventType.Should().Be(CredentialEventType.Reactivated);

        // Reactivate from Active invalid
        FluentActions.Invoking(() => cred.Reactivate(ActorId, "again"))
            .Should().Throw<InvalidOperationException>();

        var revokedEvt = cred.Revoke(ActorId, "evidence_invalid");
        cred.Status.Should().Be(CustomerCredentialStatus.Revoked);
        revokedEvt.EventType.Should().Be(CredentialEventType.Revoked);

        // Terminal Revoked cannot transition further
        FluentActions.Invoking(() => cred.Suspend(ActorId, "x")).Should().Throw<InvalidOperationException>();
        FluentActions.Invoking(() => cred.Reactivate(ActorId, "x")).Should().Throw<InvalidOperationException>();
        FluentActions.Invoking(() => cred.Revoke(ActorId, "x")).Should().Throw<InvalidOperationException>();
        FluentActions.Invoking(() => cred.Expire(ActorId, "x")).Should().Throw<InvalidOperationException>();
        FluentActions.Invoking(() => cred.Supersede(ActorId, "x")).Should().Throw<InvalidOperationException>();

        // Expire & Supersede from Active
        var c2 = CustomerCredential.Issue(CustomerA, IssuerA, CustomerCredentialType.BusinessLicenseVerified, now);
        var expEvt = c2.Expire(null, "expired");
        c2.Status.Should().Be(CustomerCredentialStatus.Expired);
        expEvt.EventType.Should().Be(CredentialEventType.Expired);

        var c3 = CustomerCredential.Issue(CustomerA, IssuerA, CustomerCredentialType.BusinessLicenseVerified, now);
        var supEvt = c3.Supersede(ActorId, "replaced");
        c3.Status.Should().Be(CustomerCredentialStatus.Superseded);
        supEvt.EventType.Should().Be(CredentialEventType.Superseded);
    }

    [Fact(DisplayName = "T5: CredentialPresentation validates non-empty ids, max 20, TTL bounds, and never stores raw VPC code")]
    public void T5_CredentialPresentation_Invariants()
    {
        var now = DateTime.UtcNow;
        var presId = Guid.NewGuid();
        var hash = new string('a', 64);
        var credIds = new[] { Guid.NewGuid(), Guid.NewGuid() };

        var pres = CredentialPresentation.Create(
            presId, CustomerA, TenantA, hash, credIds, now, ttlMinutes: 10, consentEvidenceReference: Guid.NewGuid().ToString());

        pres.Id.Should().Be(presId);
        pres.CredentialPresentationId.Value.Should().Be(presId);
        pres.Status.Should().Be(CredentialPresentationStatus.Active);
        pres.ExpiresAt.Should().BeCloseTo(now.AddMinutes(10), TimeSpan.FromSeconds(1));
        pres.CodeHash.Should().Be(hash);
        pres.GetCredentialIds().Should().BeEquivalentTo(credIds);

        // Empty credential ids rejected
        FluentActions.Invoking(() => CredentialPresentation.Create(
            Guid.NewGuid(), CustomerA, TenantA, hash, Array.Empty<Guid>(), now, 10, "consent-1"))
            .Should().Throw<ArgumentException>();

        // > 20 credential ids rejected
        var tooMany = Enumerable.Range(0, 21).Select(_ => Guid.NewGuid()).ToArray();
        FluentActions.Invoking(() => CredentialPresentation.Create(
            Guid.NewGuid(), CustomerA, TenantA, hash, tooMany, now, 10, "consent-1"))
            .Should().Throw<ArgumentException>();

        // TTL bounds [2, 30]
        FluentActions.Invoking(() => CredentialPresentation.Create(
            Guid.NewGuid(), CustomerA, TenantA, hash, credIds, now, ttlMinutes: 1, "consent-1"))
            .Should().Throw<ArgumentOutOfRangeException>();
        FluentActions.Invoking(() => CredentialPresentation.Create(
            Guid.NewGuid(), CustomerA, TenantA, hash, credIds, now, ttlMinutes: 31, "consent-1"))
            .Should().Throw<ArgumentOutOfRangeException>();

        // Raw VPC code rejected in CodeHash
        FluentActions.Invoking(() => CredentialPresentation.Create(
            Guid.NewGuid(), CustomerA, TenantA, "VPC-rawtoken123456", credIds, now, 10, "consent-1"))
            .Should().Throw<ArgumentException>();

        // TargetTenantId required
        FluentActions.Invoking(() => CredentialPresentation.Create(
            Guid.NewGuid(), CustomerA, Guid.Empty, hash, credIds, now, 10, "consent-1"))
            .Should().Throw<ArgumentException>();
    }
}
