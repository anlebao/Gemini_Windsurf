using FluentAssertions;
using VanAn.Shared.Domain.Aggregates.PartnerNetworkAggregate;
using VanAn.Shared.Domain.Aggregates.TenantAggregate;
using VanAn.Shared.Domain.Common;
using Xunit;

namespace VanAn.Core.Tests.PartnerNetworks;

/// <summary>
/// PR5B TDD T1–T5 — Domain unit tests for PartnerNetwork, PartnerNetworkTenant, and TenantRegistration partner fields.
/// </summary>
public class PartnerNetworkDomainTests
{
    private static readonly Guid ActorId = Guid.Parse("11111111-1111-1111-1111-111111111101");
    private static readonly Guid ReviewerId = Guid.Parse("11111111-1111-1111-1111-111111111102");
    private static readonly Guid TenantA = Guid.Parse("22222222-2222-2222-2222-222222222201");
    private static readonly Guid HtxTenant = Guid.Parse("22222222-2222-2222-2222-222222222209");

    [Fact(DisplayName = "T1: PartnerNetwork.Create normalizes/validates code slug, display/region length, status Draft")]
    public void T1_PartnerNetwork_Create_ValidatesAndNormalizes()
    {
        var network = PartnerNetwork.Create(
            "  HTX-An-Giang  ",
            "  Mạng lưới HTX An Giang  ",
            "  mekong-west  ",
            "  Tây Nam Bộ  ",
            ActorId);

        network.Id.Should().NotBeEmpty();
        network.TenantId.Value.Should().Be(PlatformIds.PlatformTenant);
        network.Code.Should().Be("htx-an-giang");
        network.DisplayName.Should().Be("Mạng lưới HTX An Giang");
        network.RegionCode.Should().Be("mekong-west");
        network.RegionName.Should().Be("Tây Nam Bộ");
        network.Status.Should().Be(PartnerNetworkStatus.Draft);
        network.CreatedByUserId.Should().Be(ActorId);

        // Invalid code slug (too short, spaces, special chars, too long)
        Action shortCode = () => PartnerNetwork.Create("ab", "Valid Name", "mw", "Mekong", ActorId);
        Action badSlug = () => PartnerNetwork.Create("htx_an giang!", "Valid Name", "mw", "Mekong", ActorId);
        Action longCode = () => PartnerNetwork.Create(new string('a', 65), "Valid Name", "mw", "Mekong", ActorId);
        shortCode.Should().Throw<ArgumentException>();
        badSlug.Should().Throw<ArgumentException>();
        longCode.Should().Throw<ArgumentException>();

        // Invalid displayName / regionCode / regionName lengths & empty actor
        Action shortDisplay = () => PartnerNetwork.Create("htx-ag", "AB", "mw", "Mekong", ActorId);
        Action longDisplay = () => PartnerNetwork.Create("htx-ag", new string('x', 121), "mw", "Mekong", ActorId);
        Action shortRegionCode = () => PartnerNetwork.Create("htx-ag", "Valid Name", "a", "Mekong", ActorId);
        Action longRegionCode = () => PartnerNetwork.Create("htx-ag", "Valid Name", new string('r', 33), "Mekong", ActorId);
        Action shortRegionName = () => PartnerNetwork.Create("htx-ag", "Valid Name", "mw", "X", ActorId);
        Action emptyActor = () => PartnerNetwork.Create("htx-ag", "Valid Name", "mw", "Mekong", Guid.Empty);

        shortDisplay.Should().Throw<ArgumentException>();
        longDisplay.Should().Throw<ArgumentException>();
        shortRegionCode.Should().Throw<ArgumentException>();
        longRegionCode.Should().Throw<ArgumentException>();
        shortRegionName.Should().Throw<ArgumentException>();
        emptyActor.Should().Throw<ArgumentException>();
    }

    [Fact(DisplayName = "T2: PartnerNetwork transitions Draft->Active->Suspended->Active; Archived terminal; invalid transitions throw")]
    public void T2_PartnerNetwork_LifecycleTransitions()
    {
        var net = PartnerNetwork.Create("htx-ag", "HTX An Giang", "mekong-west", "Tây Nam Bộ", ActorId);

        // Cannot suspend from Draft
        Action suspendDraft = () => net.Suspend(ActorId, "not active yet");
        suspendDraft.Should().Throw<InvalidOperationException>();

        // Draft -> Active
        net.Activate(ReviewerId);
        net.Status.Should().Be(PartnerNetworkStatus.Active);
        net.ReviewedByUserId.Should().Be(ReviewerId);
        net.ActivatedAt.Should().NotBeNull();

        // Active -> Active invalid
        Action doubleActivate = () => net.Activate(ReviewerId);
        doubleActivate.Should().Throw<InvalidOperationException>();

        // Active -> Suspended
        net.Suspend(ActorId, "compliance review");
        net.Status.Should().Be(PartnerNetworkStatus.Suspended);
        net.StatusReason.Should().Be("compliance review");

        // Suspended -> Active
        net.Activate(ReviewerId);
        net.Status.Should().Be(PartnerNetworkStatus.Active);

        // Assign managing HTX allowed while not archived
        net.AssignManagingHtx(HtxTenant, ActorId);
        net.ManagingHtxTenantId.Should().Be(HtxTenant);

        // Active -> Archived (terminal)
        net.Archive(ActorId, "pilot ended");
        net.Status.Should().Be(PartnerNetworkStatus.Archived);
        net.StatusReason.Should().Be("pilot ended");

        // Archived is terminal: Activate / Suspend / Archive / AssignManagingHtx all throw
        Action activateArchived = () => net.Activate(ReviewerId);
        Action suspendArchived = () => net.Suspend(ActorId, "reason");
        Action archiveAgain = () => net.Archive(ActorId, "reason");
        Action assignArchived = () => net.AssignManagingHtx(null, ActorId);

        activateArchived.Should().Throw<InvalidOperationException>();
        suspendArchived.Should().Throw<InvalidOperationException>();
        archiveAgain.Should().Throw<InvalidOperationException>();
        assignArchived.Should().Throw<InvalidOperationException>();
    }

    [Fact(DisplayName = "T3: PartnerNetworkTenant.Join defaults PendingApproval and trust flags platform=true, business=true, htx=false")]
    public void T3_PartnerNetworkTenant_Join_Defaults()
    {
        var networkId = Guid.NewGuid();
        var membership = PartnerNetworkTenant.Join(networkId, TenantA, PartnerNetworkTenantRole.Member, ActorId);

        membership.Id.Should().NotBeEmpty();
        membership.TenantId.Value.Should().Be(PlatformIds.PlatformTenant);
        membership.NetworkId.Should().Be(networkId);
        membership.TenantIdValue.Should().Be(TenantA);
        membership.Role.Should().Be(PartnerNetworkTenantRole.Member);
        membership.Status.Should().Be(PartnerNetworkTenantStatus.PendingApproval);
        membership.TrustPlatformCredentials.Should().BeTrue();
        membership.TrustBusinessLicenseCredentials.Should().BeTrue();
        membership.TrustHtxMemberCredentials.Should().BeFalse();
        membership.ApprovedAt.Should().BeNull();
        membership.RemovedAt.Should().BeNull();

        Action emptyNet = () => PartnerNetworkTenant.Join(Guid.Empty, TenantA, PartnerNetworkTenantRole.Member, ActorId);
        Action emptyTenant = () => PartnerNetworkTenant.Join(networkId, Guid.Empty, PartnerNetworkTenantRole.Member, ActorId);
        Action emptyActor = () => PartnerNetworkTenant.Join(networkId, TenantA, PartnerNetworkTenantRole.Member, Guid.Empty);
        emptyNet.Should().Throw<ArgumentException>();
        emptyTenant.Should().Throw<ArgumentException>();
        emptyActor.Should().Throw<ArgumentException>();
    }

    [Fact(DisplayName = "T4: PartnerNetworkTenant Approve/Suspend/Remove guards; Removed cannot re-approve; trust update validates actor")]
    public void T4_PartnerNetworkTenant_GuardsAndTrustPolicy()
    {
        var membership = PartnerNetworkTenant.Join(Guid.NewGuid(), TenantA, PartnerNetworkTenantRole.Member, ActorId);

        // Cannot suspend while PendingApproval
        Action suspendPending = () => membership.Suspend(ActorId, "reason");
        suspendPending.Should().Throw<InvalidOperationException>();

        // PendingApproval -> Active
        membership.Approve(ReviewerId);
        membership.Status.Should().Be(PartnerNetworkTenantStatus.Active);
        membership.ApprovedByUserId.Should().Be(ReviewerId);
        membership.ApprovedAt.Should().NotBeNull();

        // Update trust policy validates non-empty actor
        Action emptyActorPolicy = () => membership.UpdateTrustPolicy(true, true, false, Guid.Empty);
        emptyActorPolicy.Should().Throw<ArgumentException>();

        membership.UpdateTrustPolicy(platform: true, htxMember: true, businessLicense: false, ActorId);
        membership.TrustPlatformCredentials.Should().BeTrue();
        membership.TrustHtxMemberCredentials.Should().BeTrue();
        membership.TrustBusinessLicenseCredentials.Should().BeFalse();

        // Active -> Suspended -> Active
        membership.Suspend(ActorId, "temp hold");
        membership.Status.Should().Be(PartnerNetworkTenantStatus.Suspended);
        membership.Approve(ReviewerId);
        membership.Status.Should().Be(PartnerNetworkTenantStatus.Active);

        // Remove is terminal
        membership.Remove(ActorId, "left network");
        membership.Status.Should().Be(PartnerNetworkTenantStatus.Removed);
        membership.RemovedAt.Should().NotBeNull();
        membership.StatusReason.Should().Be("left network");

        Action approveRemoved = () => membership.Approve(ReviewerId);
        Action suspendRemoved = () => membership.Suspend(ActorId, "x");
        Action removeAgain = () => membership.Remove(ActorId, "x");
        Action policyRemoved = () => membership.UpdateTrustPolicy(true, true, true, ActorId);

        approveRemoved.Should().Throw<InvalidOperationException>();
        suspendRemoved.Should().Throw<InvalidOperationException>();
        removeAgain.Should().Throw<InvalidOperationException>();
        policyRemoved.Should().Throw<InvalidOperationException>();
    }

    [Fact(DisplayName = "T5: TenantRegistration.Create optional partner fields backward compatible; NetworkPartner without DesiredNetworkCode throws")]
    public void T5_TenantRegistration_OptionalPartnerFields()
    {
        // Existing caller signature — defaults to StandardMerchant, null region/network
        var legacy = TenantRegistration.Create(
            "Tiệm Phở A", "Nguyễn Văn A", "0901234567", "direct", turnstileVerified: true);
        legacy.PartnerType.Should().Be(RegistrationPartnerType.StandardMerchant);
        legacy.RegionCode.Should().BeNull();
        legacy.DesiredNetworkCode.Should().BeNull();

        // CooperativeHtx with optional desired network (null allowed)
        var htx = TenantRegistration.Create(
            "HTX Nông Sản", "Trần B", "0909999999", "direct", turnstileVerified: true,
            partnerType: RegistrationPartnerType.CooperativeHtx,
            regionCode: "  mekong-west ",
            desiredNetworkCode: null);
        htx.PartnerType.Should().Be(RegistrationPartnerType.CooperativeHtx);
        htx.RegionCode.Should().Be("mekong-west");
        htx.DesiredNetworkCode.Should().BeNull();

        // NetworkPartner normalizes DesiredNetworkCode lowercase
        var partner = TenantRegistration.Create(
            "Cửa hàng Đối tác", "Lê C", "0908888888", "direct", turnstileVerified: true,
            partnerType: RegistrationPartnerType.NetworkPartner,
            regionCode: "mekong-west",
            desiredNetworkCode: "  HTX-An-Giang  ");
        partner.PartnerType.Should().Be(RegistrationPartnerType.NetworkPartner);
        partner.DesiredNetworkCode.Should().Be("htx-an-giang");

        // NetworkPartner without DesiredNetworkCode -> invalid
        Action missingNetwork = () => TenantRegistration.Create(
            "Cửa hàng Đối tác", "Lê C", "0908888888", "direct", turnstileVerified: true,
            partnerType: RegistrationPartnerType.NetworkPartner,
            regionCode: "mekong-west",
            desiredNetworkCode: null);
        missingNetwork.Should().Throw<ArgumentException>();

        // Invalid slug or regionCode > 32
        Action badNetworkCode = () => TenantRegistration.Create(
            "Cửa hàng", "Lê C", "0908888888", "direct", turnstileVerified: true,
            partnerType: RegistrationPartnerType.NetworkPartner,
            desiredNetworkCode: "bad slug!!");
        Action longRegion = () => TenantRegistration.Create(
            "Cửa hàng", "Lê C", "0908888888", "direct", turnstileVerified: true,
            regionCode: new string('a', 33));
        badNetworkCode.Should().Throw<ArgumentException>();
        longRegion.Should().Throw<ArgumentException>();
    }

    [Fact(DisplayName = "B7: PartnerNetwork Suspend/Archive reject >500-char trimmed reason before mutating status; 500 chars with padding succeeds")]
    public void B7_PartnerNetwork_ReasonLengthValidation_RejectsOver500WithoutMutatingStatus()
    {
        var net = PartnerNetwork.Create("htx-ag", "HTX An Giang", "mekong-west", "Tây Nam Bộ", ActorId);
        net.Activate(ReviewerId);

        var tooLong = new string('x', 501);
        Action suspendTooLong = () => net.Suspend(ActorId, tooLong);
        suspendTooLong.Should().Throw<ArgumentException>();
        net.Status.Should().Be(PartnerNetworkStatus.Active);
        net.StatusReason.Should().BeNull();

        Action archiveTooLong = () => net.Archive(ActorId, "  " + tooLong + "  ");
        archiveTooLong.Should().Throw<ArgumentException>();
        net.Status.Should().Be(PartnerNetworkStatus.Active);
        net.StatusReason.Should().BeNull();

        // Exactly 500 chars after trimming succeeds
        var exact500 = "  " + new string('a', 500) + "  ";
        net.Suspend(ActorId, exact500);
        net.Status.Should().Be(PartnerNetworkStatus.Suspended);
        net.StatusReason.Should().HaveLength(500);

        net.Archive(ActorId, exact500);
        net.Status.Should().Be(PartnerNetworkStatus.Archived);
        net.StatusReason.Should().HaveLength(500);
    }

    [Fact(DisplayName = "B7: PartnerNetworkTenant Suspend/Remove reject >500-char trimmed reason before mutating status; 500 chars with padding succeeds")]
    public void B7_PartnerNetworkTenant_ReasonLengthValidation_RejectsOver500WithoutMutatingStatus()
    {
        var membership = PartnerNetworkTenant.Join(Guid.NewGuid(), TenantA, PartnerNetworkTenantRole.Member, ActorId);
        membership.Approve(ReviewerId);

        var tooLong = new string('y', 501);
        Action suspendTooLong = () => membership.Suspend(ActorId, tooLong);
        suspendTooLong.Should().Throw<ArgumentException>();
        membership.Status.Should().Be(PartnerNetworkTenantStatus.Active);
        membership.StatusReason.Should().BeNull();

        Action removeTooLong = () => membership.Remove(ActorId, " " + tooLong + " ");
        removeTooLong.Should().Throw<ArgumentException>();
        membership.Status.Should().Be(PartnerNetworkTenantStatus.Active);
        membership.RemovedAt.Should().BeNull();
        membership.StatusReason.Should().BeNull();

        // Exactly 500 chars after trimming succeeds
        var exact500 = "  " + new string('b', 500) + "  ";
        membership.Suspend(ActorId, exact500);
        membership.Status.Should().Be(PartnerNetworkTenantStatus.Suspended);
        membership.StatusReason.Should().HaveLength(500);

        membership.Remove(ActorId, exact500);
        membership.Status.Should().Be(PartnerNetworkTenantStatus.Removed);
        membership.StatusReason.Should().HaveLength(500);
    }
}
