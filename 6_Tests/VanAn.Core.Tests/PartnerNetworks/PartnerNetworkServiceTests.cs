using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using VanAn.CoreHub.Infrastructure;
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
        var hubRes = await svc.AddTenantAsync(netId, TenantHtx, PartnerNetworkTenantRole.Hub, AdminId, CancellationToken.None);
        var memRes = await svc.AddTenantAsync(netId, TenantMerchant, PartnerNetworkTenantRole.Member, AdminId, CancellationToken.None);
        hubRes.Id.Should().NotBeEmpty();
        hubRes.Created.Should().BeTrue();
        hubRes.Reused.Should().BeFalse();
        hubRes.Role.Should().Be(PartnerNetworkTenantRole.Hub);
        hubRes.Status.Should().Be(PartnerNetworkTenantStatus.PendingApproval);
        memRes.Id.Should().NotBeEmpty();
        memRes.Created.Should().BeTrue();
        memRes.Reused.Should().BeFalse();
        memRes.Role.Should().Be(PartnerNetworkTenantRole.Member);
        memRes.Status.Should().Be(PartnerNetworkTenantStatus.PendingApproval);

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

        var first = await svc.AddTenantAsync(netId, TenantMerchant, PartnerNetworkTenantRole.Member, AdminId, CancellationToken.None);
        first.Created.Should().BeTrue();
        first.Reused.Should().BeFalse();
        first.Status.Should().Be(PartnerNetworkTenantStatus.PendingApproval);

        var dup = await svc.AddTenantAsync(netId, TenantMerchant, PartnerNetworkTenantRole.Member, AdminId, CancellationToken.None);
        dup.Id.Should().Be(first.Id);
        dup.Created.Should().BeFalse();
        dup.Reused.Should().BeTrue();
        dup.Status.Should().Be(PartnerNetworkTenantStatus.PendingApproval);
        dup.Role.Should().Be(PartnerNetworkTenantRole.Member);

        await svc.ApproveTenantAsync(netId, TenantMerchant, ReviewerId, CancellationToken.None);
        var dupActive = await svc.AddTenantAsync(netId, TenantMerchant, PartnerNetworkTenantRole.Member, AdminId, CancellationToken.None);
        dupActive.Id.Should().Be(first.Id);
        dupActive.Created.Should().BeFalse();
        dupActive.Reused.Should().BeTrue();
        dupActive.Status.Should().Be(PartnerNetworkTenantStatus.Active);
        dupActive.Role.Should().Be(PartnerNetworkTenantRole.Member);

        // Remove -> keeps row history, rejoin creates NEW row in PendingApproval
        await svc.RemoveTenantAsync(netId, TenantMerchant, AdminId, "ended pilot", CancellationToken.None);
        var rejoin = await svc.AddTenantAsync(netId, TenantMerchant, PartnerNetworkTenantRole.Member, AdminId, CancellationToken.None);
        rejoin.Id.Should().NotBe(first.Id);
        rejoin.Created.Should().BeTrue();
        rejoin.Reused.Should().BeFalse();
        rejoin.Status.Should().Be(PartnerNetworkTenantStatus.PendingApproval);

        var rows = await scope.Context.PartnerNetworkTenants
            .IgnoreQueryFilters()
            .Where(t => t.NetworkId == netId && t.TenantIdValue == TenantMerchant)
            .OrderBy(t => t.JoinedAt)
            .ToListAsync();
        rows.Should().HaveCount(2);
        rows[0].Status.Should().Be(PartnerNetworkTenantStatus.Removed);
        rows[1].Status.Should().Be(PartnerNetworkTenantStatus.PendingApproval);
    }

    [Fact(DisplayName = "B6: Re-adding existing member with conflicting role throws InvalidOperationException; same role on Suspended returns actual Suspended status with Reused=true")]
    public async Task B6_AddTenant_ConflictingRoleThrows_SameRoleReturnsActualStatusAndReused()
    {
        var (scope, svc, _) = await CreateFixtureAsync();
        using var _ = scope;

        var netId = await svc.CreateNetworkAsync(
            new CreatePartnerNetworkRequest("htx-ag", "Mạng lưới AG", "mekong-west", "Tây Nam Bộ"),
            AdminId, CancellationToken.None);
        await svc.ActivateNetworkAsync(netId, ReviewerId, CancellationToken.None);

        // HTX joins as Member, gets approved (Active)
        var created = await svc.AddTenantAsync(netId, TenantHtx, PartnerNetworkTenantRole.Member, AdminId, CancellationToken.None);
        created.Created.Should().BeTrue();
        await svc.ApproveTenantAsync(netId, TenantHtx, ReviewerId, CancellationToken.None);

        // Re-adding same HTX as Hub (conflicting role) -> explicit conflict
        Func<Task> conflict = () => svc.AddTenantAsync(netId, TenantHtx, PartnerNetworkTenantRole.Hub, AdminId, CancellationToken.None);
        await conflict.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*conflicting role*");

        // Suspend membership, then re-add with same role -> returns actual Suspended status + Reused=true
        await svc.SuspendTenantAsync(netId, TenantHtx, AdminId, "audit hold", CancellationToken.None);
        var reused = await svc.AddTenantAsync(netId, TenantHtx, PartnerNetworkTenantRole.Member, AdminId, CancellationToken.None);
        reused.Id.Should().Be(created.Id);
        reused.Created.Should().BeFalse();
        reused.Reused.Should().BeTrue();
        reused.Role.Should().Be(PartnerNetworkTenantRole.Member);
        reused.Status.Should().Be(PartnerNetworkTenantStatus.Suspended);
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

    [Fact(DisplayName = "B3: Interleaved Archive during ActivateNetwork rejects stale activation with conflict and preserves Archived status")]
    public async Task B3_ActivateNetwork_InterleavedWithArchive_ThrowsConflictAndPreservesArchived()
    {
        var (scope, seedSvc, _) = await CreateFixtureAsync();
        using var _ = scope;

        var netId = await seedSvc.CreateNetworkAsync(
            new CreatePartnerNetworkRequest("htx-race-net", "Race Net", "mekong-west", "Tây Nam Bộ"),
            AdminId, CancellationToken.None);
        await seedSvc.ActivateNetworkAsync(netId, ReviewerId, CancellationToken.None);
        await seedSvc.SuspendNetworkAsync(netId, AdminId, "temp suspend", CancellationToken.None);

        var connStr = scope.Context.Database.GetDbConnection().ConnectionString;
        await using var conn1 = new SqliteConnection(connStr);
        await using var conn2 = new SqliteConnection(connStr);
        await conn1.OpenAsync();
        await conn2.OpenAsync();

        var opts2 = new DbContextOptionsBuilder<VanAnDbContext>().UseSqlite(conn2).Options;
        await using var ctx2 = new VanAnDbContext(opts2, scope.TenantProvider!);
        var svc2 = new PartnerNetworkService(ctx2, NullLogger<PartnerNetworkService>.Instance);

        var interceptor = new OnceBeforeSaveInterceptor(async ct =>
            await svc2.ArchiveNetworkAsync(netId, AdminId, "archived concurrently", ct));

        var opts1 = new DbContextOptionsBuilder<VanAnDbContext>()
            .UseSqlite(conn1)
            .AddInterceptors(interceptor)
            .Options;
        await using var ctx1 = new VanAnDbContext(opts1, scope.TenantProvider!);
        var svc1 = new PartnerNetworkService(ctx1, NullLogger<PartnerNetworkService>.Instance);

        Func<Task> staleActivate = () => svc1.ActivateNetworkAsync(netId, ReviewerId, CancellationToken.None);
        await staleActivate.Should().ThrowAsync<InvalidOperationException>();

        var persisted = await ctx2.PartnerNetworks.IgnoreQueryFilters().AsNoTracking()
            .SingleAsync(n => n.Id == netId);
        persisted.Status.Should().Be(PartnerNetworkStatus.Archived);
        persisted.StatusReason.Should().Be("archived concurrently");
    }

    [Fact(DisplayName = "B3: Interleaved Remove during ApproveTenant rejects stale approval with conflict and preserves Removed status")]
    public async Task B3_ApproveTenant_InterleavedWithRemove_ThrowsConflictAndPreservesRemoved()
    {
        var (scope, seedSvc, _) = await CreateFixtureAsync();
        using var _ = scope;

        var netId = await seedSvc.CreateNetworkAsync(
            new CreatePartnerNetworkRequest("htx-race-mem", "Race Mem", "mekong-west", "Tây Nam Bộ"),
            AdminId, CancellationToken.None);
        await seedSvc.ActivateNetworkAsync(netId, ReviewerId, CancellationToken.None);
        await seedSvc.AddTenantAsync(netId, TenantMerchant, PartnerNetworkTenantRole.Member, AdminId, CancellationToken.None);
        await seedSvc.ApproveTenantAsync(netId, TenantMerchant, ReviewerId, CancellationToken.None);
        await seedSvc.SuspendTenantAsync(netId, TenantMerchant, AdminId, "temp hold", CancellationToken.None);

        var connStr = scope.Context.Database.GetDbConnection().ConnectionString;
        await using var conn1 = new SqliteConnection(connStr);
        await using var conn2 = new SqliteConnection(connStr);
        await conn1.OpenAsync();
        await conn2.OpenAsync();

        var opts2 = new DbContextOptionsBuilder<VanAnDbContext>().UseSqlite(conn2).Options;
        await using var ctx2 = new VanAnDbContext(opts2, scope.TenantProvider!);
        var svc2 = new PartnerNetworkService(ctx2, NullLogger<PartnerNetworkService>.Instance);

        var interceptor = new OnceBeforeSaveInterceptor(async ct =>
            await svc2.RemoveTenantAsync(netId, TenantMerchant, AdminId, "removed concurrently", ct));

        var opts1 = new DbContextOptionsBuilder<VanAnDbContext>()
            .UseSqlite(conn1)
            .AddInterceptors(interceptor)
            .Options;
        await using var ctx1 = new VanAnDbContext(opts1, scope.TenantProvider!);
        var svc1 = new PartnerNetworkService(ctx1, NullLogger<PartnerNetworkService>.Instance);

        Func<Task> staleApprove = () => svc1.ApproveTenantAsync(netId, TenantMerchant, ReviewerId, CancellationToken.None);
        await staleApprove.Should().ThrowAsync<InvalidOperationException>();

        var persisted = await ctx2.PartnerNetworkTenants.IgnoreQueryFilters().AsNoTracking()
            .SingleAsync(m => m.NetworkId == netId && m.TenantIdValue == TenantMerchant);
        persisted.Status.Should().Be(PartnerNetworkTenantStatus.Removed);
        persisted.StatusReason.Should().Be("removed concurrently");
    }

    private sealed class OnceBeforeSaveInterceptor(Func<CancellationToken, Task> onBeforeSave) : SaveChangesInterceptor
    {
        private int _fired;

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            if (Interlocked.Exchange(ref _fired, 1) == 0)
                await onBeforeSave(cancellationToken);
            return result;
        }
    }
}
