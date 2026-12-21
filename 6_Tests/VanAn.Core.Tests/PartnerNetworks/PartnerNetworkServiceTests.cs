using FluentAssertions;
using Microsoft.EntityFrameworkCore;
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
/// PR5B TDD T6–T12 — PartnerNetworkService lifecycle, membership, and trust policy tests on SQLite in-memory.
/// </summary>
public class PartnerNetworkServiceTests
{
    private static readonly Guid AdminId = Guid.Parse("11111111-1111-1111-1111-111111111101");
    private static readonly Guid ReviewerId = Guid.Parse("11111111-1111-1111-1111-111111111102");
    private static readonly Guid TenantMerchant = Guid.Parse("22222222-2222-2222-2222-222222222201");
    private static readonly Guid TenantHtx = Guid.Parse("22222222-2222-2222-2222-222222222202");
    private static readonly Guid TenantSuspended = Guid.Parse("22222222-2222-2222-2222-222222222203");

    private static async Task<(TestContextScope Scope, PartnerNetworkService Service, PartnerNetworkTrustService Trust)> CreateFixtureAsync()
    {
        var scope = VanAnDbContextTestFactory.Create();
        var merchant = TenantEntity.CreateCompany(new TenantId(TenantMerchant), "Merchant Store");
        var htx = TenantEntity.CreateCompany(new TenantId(TenantHtx), "HTX An Giang");
        htx.MarkAsHtx();
        var suspended = TenantEntity.CreateCompany(new TenantId(TenantSuspended), "Suspended Store");
        suspended.Suspend("test");
        scope.Context.Tenants.AddRange(merchant, htx, suspended);
        await scope.Context.SaveChangesAsync();

        var service = new PartnerNetworkService(scope.Context, NullLogger<PartnerNetworkService>.Instance);
        var trust = new PartnerNetworkTrustService(scope.Context, NullLogger<PartnerNetworkTrustService>.Instance);
        return (scope, service, trust);
    }

    [Fact(DisplayName = "T6: Create duplicate network code with different case throws deterministic conflict and creates no duplicate row")]
    public async Task T6_CreateDuplicateNetworkCode_CaseInsensitiveConflict()
    {
        var (scope, svc, _) = await CreateFixtureAsync();
        using var _ = scope;

        var id1 = await svc.CreateNetworkAsync(
            new CreatePartnerNetworkRequest("HTX-An-Giang", "Mạng lưới AG", "mekong-west", "Tây Nam Bộ"),
            AdminId, CancellationToken.None);
        id1.Should().NotBeEmpty();

        Func<Task> act = () => svc.CreateNetworkAsync(
            new CreatePartnerNetworkRequest("htx-an-giang", "Mạng lưới AG 2", "mekong-west", "Tây Nam Bộ"),
            AdminId, CancellationToken.None);

        await act.Should().ThrowAsync<InvalidOperationException>();
        var count = await scope.Context.PartnerNetworks.IgnoreQueryFilters().CountAsync();
        count.Should().Be(1);
    }

    [Fact(DisplayName = "T7: AssignManagingHtx succeeds for active HTX tenant; rejects non-HTX or nonexistent tenant")]
    public async Task T7_AssignManagingHtx_ValidatesHtxAndActive()
    {
        var (scope, svc, _) = await CreateFixtureAsync();
        using var _ = scope;

        var netId = await svc.CreateNetworkAsync(
            new CreatePartnerNetworkRequest("htx-ag", "Mạng lưới AG", "mekong-west", "Tây Nam Bộ"),
            AdminId, CancellationToken.None);

        // Non-HTX tenant -> reject
        Func<Task> assignMerchant = () => svc.AssignManagingHtxAsync(netId, TenantMerchant, AdminId, CancellationToken.None);
        await assignMerchant.Should().ThrowAsync<InvalidOperationException>();

        // Nonexistent tenant -> reject
        Func<Task> assignMissing = () => svc.AssignManagingHtxAsync(netId, Guid.NewGuid(), AdminId, CancellationToken.None);
        await assignMissing.Should().ThrowAsync<KeyNotFoundException>();

        // Valid active HTX tenant -> success
        await svc.AssignManagingHtxAsync(netId, TenantHtx, AdminId, CancellationToken.None);
        var detail = await svc.GetNetworkAsync(netId, CancellationToken.None);
        detail!.ManagingHtxTenantId.Should().Be(TenantHtx);
    }

    [Fact(DisplayName = "T8: AddTenant validates tenant exists and Hub role is restricted to HTX tenants")]
    public async Task T8_AddTenant_ValidatesExistenceAndHubRole()
    {
        var (scope, svc, _) = await CreateFixtureAsync();
        using var _ = scope;

        var netId = await svc.CreateNetworkAsync(
            new CreatePartnerNetworkRequest("htx-ag", "Mạng lưới AG", "mekong-west", "Tây Nam Bộ"),
            AdminId, CancellationToken.None);

        // Missing tenant -> KeyNotFoundException
        Func<Task> addMissing = () => svc.AddTenantAsync(netId, Guid.NewGuid(), PartnerNetworkTenantRole.Member, AdminId, CancellationToken.None);
        await addMissing.Should().ThrowAsync<KeyNotFoundException>();

        // Non-HTX tenant as Hub -> reject
        Func<Task> addMerchantAsHub = () => svc.AddTenantAsync(netId, TenantMerchant, PartnerNetworkTenantRole.Hub, AdminId, CancellationToken.None);
        await addMerchantAsHub.Should().ThrowAsync<InvalidOperationException>();

        // HTX as Hub & Merchant as Member -> succeed in PendingApproval
        var hubId = await svc.AddTenantAsync(netId, TenantHtx, PartnerNetworkTenantRole.Hub, AdminId, CancellationToken.None);
        var memId = await svc.AddTenantAsync(netId, TenantMerchant, PartnerNetworkTenantRole.Member, AdminId, CancellationToken.None);
        hubId.Should().NotBeEmpty();
        memId.Should().NotBeEmpty();

        var detail = await svc.GetNetworkAsync(netId, CancellationToken.None);
        detail!.Tenants.Should().HaveCount(2);
        detail.Tenants.Should().OnlyContain(t => t.Status == PartnerNetworkTenantStatus.PendingApproval);
    }

    [Fact(DisplayName = "T9: Duplicate pending/active membership is idempotent (no duplicate); Removed tenant rejoins as new row")]
    public async Task T9_DuplicateMembership_Idempotent_AndRemovedRejoinsNewRow()
    {
        var (scope, svc, _) = await CreateFixtureAsync();
        using var _ = scope;

        var netId = await svc.CreateNetworkAsync(
            new CreatePartnerNetworkRequest("htx-ag", "Mạng lưới AG", "mekong-west", "Tây Nam Bộ"),
            AdminId, CancellationToken.None);
        await svc.ActivateNetworkAsync(netId, ReviewerId, CancellationToken.None);

        var firstId = await svc.AddTenantAsync(netId, TenantMerchant, PartnerNetworkTenantRole.Member, AdminId, CancellationToken.None);
        var dupId = await svc.AddTenantAsync(netId, TenantMerchant, PartnerNetworkTenantRole.Member, AdminId, CancellationToken.None);
        dupId.Should().Be(firstId);

        await svc.ApproveTenantAsync(netId, TenantMerchant, ReviewerId, CancellationToken.None);
        var dupActiveId = await svc.AddTenantAsync(netId, TenantMerchant, PartnerNetworkTenantRole.Member, AdminId, CancellationToken.None);
        dupActiveId.Should().Be(firstId);

        // Remove -> keeps row history, rejoin creates NEW row in PendingApproval
        await svc.RemoveTenantAsync(netId, TenantMerchant, AdminId, "ended pilot", CancellationToken.None);
        var rejoinId = await svc.AddTenantAsync(netId, TenantMerchant, PartnerNetworkTenantRole.Member, AdminId, CancellationToken.None);
        rejoinId.Should().NotBe(firstId);

        var rows = await scope.Context.PartnerNetworkTenants
            .IgnoreQueryFilters()
            .Where(t => t.NetworkId == netId && t.TenantIdValue == TenantMerchant)
            .OrderBy(t => t.JoinedAt)
            .ToListAsync();
        rows.Should().HaveCount(2);
        rows[0].Status.Should().Be(PartnerNetworkTenantStatus.Removed);
        rows[1].Status.Should().Be(PartnerNetworkTenantStatus.PendingApproval);
    }

    [Fact(DisplayName = "T10: ApproveTenant allowed only when network is Active and tenant is Active platform-wide")]
    public async Task T10_ApproveTenant_RequiresActiveNetworkAndActiveTenant()
    {
        var (scope, svc, _) = await CreateFixtureAsync();
        using var _ = scope;

        var netId = await svc.CreateNetworkAsync(
            new CreatePartnerNetworkRequest("htx-ag", "Mạng lưới AG", "mekong-west", "Tây Nam Bộ"),
            AdminId, CancellationToken.None);
        await svc.AddTenantAsync(netId, TenantMerchant, PartnerNetworkTenantRole.Member, AdminId, CancellationToken.None);

        // Network still Draft -> cannot approve
        Func<Task> approveOnDraft = () => svc.ApproveTenantAsync(netId, TenantMerchant, ReviewerId, CancellationToken.None);
        await approveOnDraft.Should().ThrowAsync<InvalidOperationException>();

        // Activate network -> Merchant approves OK
        await svc.ActivateNetworkAsync(netId, ReviewerId, CancellationToken.None);
        await svc.ApproveTenantAsync(netId, TenantMerchant, ReviewerId, CancellationToken.None);

        // Suspended tenant platform-wide -> cannot approve (or add active)
        // Even if added or seeded as PendingApproval, ApproveTenantAsync must reject suspended tenant
        var suspendedRow = PartnerNetworkTenant.Join(netId, TenantSuspended, PartnerNetworkTenantRole.Member, AdminId);
        scope.Context.PartnerNetworkTenants.Add(suspendedRow);
        await scope.Context.SaveChangesAsync();

        Func<Task> approveSuspended = () => svc.ApproveTenantAsync(netId, TenantSuspended, ReviewerId, CancellationToken.None);
        await approveSuspended.Should().ThrowAsync<InvalidOperationException>();
    }

    [Fact(DisplayName = "T11: Suspend or remove membership immediately excludes tenant from trust resolution")]
    public async Task T11_SuspendOrRemoveMembership_ExcludesFromTrustImmediately()
    {
        var (scope, svc, trust) = await CreateFixtureAsync();
        using var _ = scope;

        var netId = await svc.CreateNetworkAsync(
            new CreatePartnerNetworkRequest("htx-ag", "Mạng lưới AG", "mekong-west", "Tây Nam Bộ"),
            AdminId, CancellationToken.None);
        await svc.ActivateNetworkAsync(netId, ReviewerId, CancellationToken.None);
        await svc.AddTenantAsync(netId, TenantMerchant, PartnerNetworkTenantRole.Member, AdminId, CancellationToken.None);
        await svc.ApproveTenantAsync(netId, TenantMerchant, ReviewerId, CancellationToken.None);
        await svc.UpdateTrustPolicyAsync(netId, TenantMerchant,
            new UpdateNetworkTrustPolicyRequest(true, true, true), AdminId, CancellationToken.None);

        var before = await trust.ResolveAsync(TenantMerchant, CustomerCredentialType.HtxMemberActive, TenantHtx, CancellationToken.None);
        before.Accepted.Should().BeTrue();

        await svc.SuspendTenantAsync(netId, TenantMerchant, AdminId, "audit", CancellationToken.None);
        var afterSuspend = await trust.ResolveAsync(TenantMerchant, CustomerCredentialType.HtxMemberActive, TenantHtx, CancellationToken.None);
        afterSuspend.Accepted.Should().BeFalse();

        // Re-approve then remove -> excluded again
        await svc.ApproveTenantAsync(netId, TenantMerchant, ReviewerId, CancellationToken.None);
        await svc.RemoveTenantAsync(netId, TenantMerchant, AdminId, "removed", CancellationToken.None);
        var afterRemove = await trust.ResolveAsync(TenantMerchant, CustomerCredentialType.HtxMemberActive, TenantHtx, CancellationToken.None);
        afterRemove.Accepted.Should().BeFalse();
    }

    [Fact(DisplayName = "T12: UpdateTrustPolicy persists all 3 trust flags and updates audit timestamp")]
    public async Task T12_UpdateTrustPolicy_PersistsThreeFlagsAndAudit()
    {
        var (scope, svc, _) = await CreateFixtureAsync();
        using var _ = scope;

        var netId = await svc.CreateNetworkAsync(
            new CreatePartnerNetworkRequest("htx-ag", "Mạng lưới AG", "mekong-west", "Tây Nam Bộ"),
            AdminId, CancellationToken.None);
        await svc.AddTenantAsync(netId, TenantMerchant, PartnerNetworkTenantRole.Member, AdminId, CancellationToken.None);

        await svc.UpdateTrustPolicyAsync(netId, TenantMerchant,
            new UpdateNetworkTrustPolicyRequest(
                TrustPlatformCredentials: false,
                TrustHtxMemberCredentials: true,
                TrustBusinessLicenseCredentials: false),
            AdminId, CancellationToken.None);

        var detail = await svc.GetNetworkAsync(netId, CancellationToken.None);
        var row = detail!.Tenants.Single(t => t.TenantIdValue == TenantMerchant);
        row.TrustPlatformCredentials.Should().BeFalse();
        row.TrustHtxMemberCredentials.Should().BeTrue();
        row.TrustBusinessLicenseCredentials.Should().BeFalse();

        var entity = await scope.Context.PartnerNetworkTenants.IgnoreQueryFilters()
            .FirstAsync(t => t.NetworkId == netId && t.TenantIdValue == TenantMerchant);
        entity.UpdatedAt.Should().BeAfter(DateTime.MinValue);
    }
}
