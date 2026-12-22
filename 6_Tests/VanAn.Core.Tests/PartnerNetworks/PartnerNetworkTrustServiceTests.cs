using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using VanAn.CoreHub.Services.PartnerNetworks;
using VanAn.CoreHub.Tests.TestInfrastructure;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Aggregates.PartnerNetworkAggregate;
using VanAn.Shared.Domain.Common;
using Xunit;
using TenantEntity = VanAn.Shared.Domain.Aggregates.TenantAggregate.Tenant;

namespace VanAn.Core.Tests.PartnerNetworks;

/// <summary>
/// PR5B TDD T13–T19 — PartnerNetworkTrustService acceptance resolution tests.
/// </summary>
public class PartnerNetworkTrustServiceTests
{
    private static readonly Guid AdminId = Guid.Parse("11111111-1111-1111-1111-111111111101");
    private static readonly Guid ReviewerId = Guid.Parse("11111111-1111-1111-1111-111111111102");
    private static readonly Guid VerifierTenant = Guid.Parse("22222222-2222-2222-2222-222222222201");
    private static readonly Guid HtxIssuerTenant = Guid.Parse("22222222-2222-2222-2222-222222222209");

    private static async Task<(TestContextScope Scope, PartnerNetworkService NetSvc, PartnerNetworkTrustService TrustSvc)> CreateFixtureAsync()
    {
        var scope = VanAnDbContextTestFactory.Create();
        var t1 = TenantEntity.CreateCompany(new TenantId(VerifierTenant), "Verifier Store");
        var tHtx = TenantEntity.CreateCompany(new TenantId(HtxIssuerTenant), "HTX Issuer");
        tHtx.MarkAsHtx();
        scope.Context.Tenants.AddRange(t1, tHtx);
        await scope.Context.SaveChangesAsync();

        var netSvc = new PartnerNetworkService(scope.Context, NullLogger<PartnerNetworkService>.Instance);
        var trustSvc = new PartnerNetworkTrustService(scope.Context, NullLogger<PartnerNetworkTrustService>.Instance);
        return (scope, netSvc, trustSvc);
    }

    [Fact(DisplayName = "T13: Platform Identity/Business credential + tenant not in any network -> accepted baseline true")]
    public async Task T13_PlatformCredentials_NoNetwork_AcceptedBaseline()
    {
        var (scope, _, trustSvc) = await CreateFixtureAsync();
        using var _ = scope;

        var idDecision = await trustSvc.ResolveAsync(
            VerifierTenant, CustomerCredentialType.IdentityVerified, PlatformIds.PlatformTenant, CancellationToken.None);
        var bizDecision = await trustSvc.ResolveAsync(
            VerifierTenant, CustomerCredentialType.BusinessLicenseVerified, PlatformIds.PlatformTenant, CancellationToken.None);

        idDecision.Accepted.Should().BeTrue();
        idDecision.Reason.Should().Be("platform_baseline");
        bizDecision.Accepted.Should().BeTrue();
        bizDecision.Reason.Should().Be("platform_baseline");
    }

    [Fact(DisplayName = "T14: Tenant in active network opting out of business -> BusinessLicense accepted=false reason network_opt_out")]
    public async Task T14_NetworkOptOutBusiness_RejectedWithNetworkOptOut()
    {
        var (scope, netSvc, trustSvc) = await CreateFixtureAsync();
        using var _ = scope;

        var netId = await netSvc.CreateNetworkAsync(
            new CreatePartnerNetworkRequest("net-a", "Network A", "r1", "Region 1"), AdminId, CancellationToken.None);
        await netSvc.ActivateNetworkAsync(netId, ReviewerId, CancellationToken.None);
        await netSvc.AddTenantAsync(netId, VerifierTenant, PartnerNetworkTenantRole.Member, AdminId, CancellationToken.None);
        await netSvc.ApproveTenantAsync(netId, VerifierTenant, ReviewerId, CancellationToken.None);
        await netSvc.UpdateTrustPolicyAsync(netId, VerifierTenant,
            new UpdateNetworkTrustPolicyRequest(true, false, false), AdminId, CancellationToken.None);

        var biz = await trustSvc.ResolveAsync(
            VerifierTenant, CustomerCredentialType.BusinessLicenseVerified, PlatformIds.PlatformTenant, CancellationToken.None);
        biz.Accepted.Should().BeFalse();
        biz.Reason.Should().Be("network_opt_out");

        var id = await trustSvc.ResolveAsync(
            VerifierTenant, CustomerCredentialType.IdentityVerified, PlatformIds.PlatformTenant, CancellationToken.None);
        id.Accepted.Should().BeTrue();
    }

    [Fact(DisplayName = "T15: HtxMemberActive verified by issuer HTX tenant itself -> accepted issuer_self")]
    public async Task T15_HtxMember_VerifierIsIssuerSelf_AcceptedIssuerSelf()
    {
        var (scope, _, trustSvc) = await CreateFixtureAsync();
        using var _ = scope;

        var decision = await trustSvc.ResolveAsync(
            HtxIssuerTenant, CustomerCredentialType.HtxMemberActive, HtxIssuerTenant, CancellationToken.None);

        decision.Accepted.Should().BeTrue();
        decision.Reason.Should().Be("issuer_self");
    }

    [Fact(DisplayName = "T16: HtxMemberActive verifier in active network with TrustHtxMemberCredentials=true -> accepted network_opt_in")]
    public async Task T16_HtxMember_ActiveNetworkTrustHtxTrue_AcceptedNetworkOptIn()
    {
        var (scope, netSvc, trustSvc) = await CreateFixtureAsync();
        using var _ = scope;

        var netId = await netSvc.CreateNetworkAsync(
            new CreatePartnerNetworkRequest("htx-ag", "HTX An Giang", "mekong-west", "Tây Nam Bộ"), AdminId, CancellationToken.None);
        await netSvc.ActivateNetworkAsync(netId, ReviewerId, CancellationToken.None);
        await netSvc.AddTenantAsync(netId, VerifierTenant, PartnerNetworkTenantRole.Member, AdminId, CancellationToken.None);
        await netSvc.ApproveTenantAsync(netId, VerifierTenant, ReviewerId, CancellationToken.None);
        await netSvc.UpdateTrustPolicyAsync(netId, VerifierTenant,
            new UpdateNetworkTrustPolicyRequest(true, true, true), AdminId, CancellationToken.None);

        var decision = await trustSvc.ResolveAsync(
            VerifierTenant, CustomerCredentialType.HtxMemberActive, HtxIssuerTenant, CancellationToken.None);

        decision.Accepted.Should().BeTrue();
        decision.Reason.Should().Be("network_opt_in");
        decision.NetworkCodes.Should().ContainSingle("htx-ag");
    }

    [Fact(DisplayName = "T17: Network suspended/archived or membership pending/suspended/removed -> not counted for trust")]
    public async Task T17_InactiveNetworkOrMembership_NotCountedForTrust()
    {
        var (scope, netSvc, trustSvc) = await CreateFixtureAsync();
        using var _ = scope;

        var netId = await netSvc.CreateNetworkAsync(
            new CreatePartnerNetworkRequest("htx-ag", "HTX An Giang", "mekong-west", "Tây Nam Bộ"), AdminId, CancellationToken.None);
        await netSvc.ActivateNetworkAsync(netId, ReviewerId, CancellationToken.None);
        await netSvc.AddTenantAsync(netId, VerifierTenant, PartnerNetworkTenantRole.Member, AdminId, CancellationToken.None);
        await netSvc.UpdateTrustPolicyAsync(netId, VerifierTenant,
            new UpdateNetworkTrustPolicyRequest(true, true, true), AdminId, CancellationToken.None);

        // Membership still PendingApproval -> false
        var pendingRes = await trustSvc.ResolveAsync(VerifierTenant, CustomerCredentialType.HtxMemberActive, HtxIssuerTenant, CancellationToken.None);
        pendingRes.Accepted.Should().BeFalse();

        // Approve then suspend network -> false
        await netSvc.ApproveTenantAsync(netId, VerifierTenant, ReviewerId, CancellationToken.None);
        await netSvc.SuspendNetworkAsync(netId, AdminId, "maintenance", CancellationToken.None);
        var suspendedNetRes = await trustSvc.ResolveAsync(VerifierTenant, CustomerCredentialType.HtxMemberActive, HtxIssuerTenant, CancellationToken.None);
        suspendedNetRes.Accepted.Should().BeFalse();

        // Archive network -> false
        await netSvc.ArchiveNetworkAsync(netId, AdminId, "closed", CancellationToken.None);
        var archivedNetRes = await trustSvc.ResolveAsync(VerifierTenant, CustomerCredentialType.HtxMemberActive, HtxIssuerTenant, CancellationToken.None);
        archivedNetRes.Accepted.Should().BeFalse();
    }

    [Fact(DisplayName = "T18: HtxMemberActive with no network or TrustHtxMemberCredentials=false -> accepted=false no_network_trust")]
    public async Task T18_HtxMember_NoNetworkOrTrustFalse_RejectedNoNetworkTrust()
    {
        var (scope, netSvc, trustSvc) = await CreateFixtureAsync();
        using var _ = scope;

        var noNet = await trustSvc.ResolveAsync(VerifierTenant, CustomerCredentialType.HtxMemberActive, HtxIssuerTenant, CancellationToken.None);
        noNet.Accepted.Should().BeFalse();
        noNet.Reason.Should().Be("no_network_trust");

        // Join active network with default TrustHtxMemberCredentials = false
        var netId = await netSvc.CreateNetworkAsync(
            new CreatePartnerNetworkRequest("net-default", "Net Default", "r1", "Region 1"), AdminId, CancellationToken.None);
        await netSvc.ActivateNetworkAsync(netId, ReviewerId, CancellationToken.None);
        await netSvc.AddTenantAsync(netId, VerifierTenant, PartnerNetworkTenantRole.Member, AdminId, CancellationToken.None);
        await netSvc.ApproveTenantAsync(netId, VerifierTenant, ReviewerId, CancellationToken.None);

        var defaultFalse = await trustSvc.ResolveAsync(VerifierTenant, CustomerCredentialType.HtxMemberActive, HtxIssuerTenant, CancellationToken.None);
        defaultFalse.Accepted.Should().BeFalse();
        defaultFalse.Reason.Should().Be("no_network_trust");
    }

    [Fact(DisplayName = "T19: Multiple networks union logic -> one true gives accepted=true and deterministic ordered network codes")]
    public async Task T19_MultipleNetworks_UnionTrue_DeterministicOrder()
    {
        var (scope, netSvc, trustSvc) = await CreateFixtureAsync();
        using var _ = scope;

        var netZ = await netSvc.CreateNetworkAsync(new CreatePartnerNetworkRequest("zeta-net", "Zeta", "r1", "R1"), AdminId, CancellationToken.None);
        var netA = await netSvc.CreateNetworkAsync(new CreatePartnerNetworkRequest("alpha-net", "Alpha", "r1", "R1"), AdminId, CancellationToken.None);
        var netM = await netSvc.CreateNetworkAsync(new CreatePartnerNetworkRequest("mid-net", "Mid", "r1", "R1"), AdminId, CancellationToken.None);

        foreach (var id in new[] { netZ, netA, netM })
        {
            await netSvc.ActivateNetworkAsync(id, ReviewerId, CancellationToken.None);
            await netSvc.AddTenantAsync(id, VerifierTenant, PartnerNetworkTenantRole.Member, AdminId, CancellationToken.None);
            await netSvc.ApproveTenantAsync(id, VerifierTenant, ReviewerId, CancellationToken.None);
        }

        // zeta-net and alpha-net opt in to HTX; mid-net stays false
        await netSvc.UpdateTrustPolicyAsync(netZ, VerifierTenant, new UpdateNetworkTrustPolicyRequest(true, true, true), AdminId, CancellationToken.None);
        await netSvc.UpdateTrustPolicyAsync(netA, VerifierTenant, new UpdateNetworkTrustPolicyRequest(true, true, true), AdminId, CancellationToken.None);
        await netSvc.UpdateTrustPolicyAsync(netM, VerifierTenant, new UpdateNetworkTrustPolicyRequest(true, false, false), AdminId, CancellationToken.None);

        var htxDecision = await trustSvc.ResolveAsync(VerifierTenant, CustomerCredentialType.HtxMemberActive, HtxIssuerTenant, CancellationToken.None);
        htxDecision.Accepted.Should().BeTrue();
        htxDecision.Reason.Should().Be("network_opt_in");
        htxDecision.NetworkCodes.Should().Equal("alpha-net", "zeta-net");
    }
}
