using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using VanAn.CoreHub.Infrastructure;
using VanAn.CoreHub.Services.Membership;
using VanAn.CoreHub.Tests.TestInfrastructure;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Aggregates.MembershipAggregate;
using VanAn.Shared.Domain.Aggregates.TenantAggregate;
using Xunit;
using DemoUser = VanAn.Shared.Domain.Aggregates.UserAggregate.DemoUser;
using UserRole = VanAn.Shared.Domain.Aggregates.UserAggregate.UserRole;
using TenantAggregate = VanAn.Shared.Domain.Aggregates.TenantAggregate.Tenant;

namespace VanAn.Core.Tests.Services.Membership;

/// <summary>
/// Member-as-User (2026-12-30 — task htx_member_user_accounts P1):
/// provisioning DemoUser(HtxMember, Demo@2026, MustChangePassword) + UserTenant + MemberUserId link.
/// </summary>
public class MemberAccountProvisioningTests
{
    private async Task<(TestContextScope scope, VanAnDbContext db, MemberRegistryService svc, TenantId htxId, Member member)> SetupMemberAsync()
    {
        TestContextScope scope = VanAnDbContextTestFactory.Create();
        VanAnDbContext db = scope.Context;

        var htxId = new TenantId(Guid.NewGuid());
        var htx = TenantAggregate.CreateCompany(htxId, "HTX Sản Xuất A");
        htx.MarkAsHtx();
        db.Tenants.Add(htx);

        var member = Member.CreateActive(
            htxId, "HTX-2026-0001", MembershipType.OfficialMember,
            memberCustomerId: Guid.NewGuid(), capitalContributionAmount: 5_000_000m);
        db.Members.Add(member);
        await db.SaveChangesAsync();

        var svc = new MemberRegistryService(db, NullLogger<MemberRegistryService>.Instance);
        return (scope, db, svc, htxId, member);
    }

    [Fact]
    public async Task Provision_CreatesHtxMemberUser_MustChangePassword()
    {
        var (_, db, svc, htxId, member) = await SetupMemberAsync();

        var dto = await svc.ProvisionUserAccountAsync(member.Id, Guid.NewGuid());

        Assert.Equal(member.Id, dto.MemberId);
        Assert.Equal("HTX-2026-0001", dto.MemberNumber);
        Assert.Equal("mem-htx-2026-0001", dto.Username);
        Assert.True(dto.MustChangePassword);

        var user = await db.Users.IgnoreQueryFilters().SingleAsync(u => u.Id == dto.UserId);
        Assert.Equal(UserRole.HtxMember, user.Role);
        Assert.True(user.MustChangePassword);
        Assert.True(BCrypt.Net.BCrypt.Verify(MemberRegistryService.DefaultMemberPassword, user.PasswordHash));
        Assert.Equal(htxId, user.TenantId);

        var userTenant = await db.UserTenants.IgnoreQueryFilters()
            .SingleAsync(ut => ut.UserId == user.Id);
        Assert.Equal(htxId.Value, userTenant.TenantIdValue);
        Assert.Equal(UserRole.HtxMember, userTenant.Role);

        var linked = await db.Members.IgnoreQueryFilters().SingleAsync(m => m.Id == member.Id);
        Assert.Equal(user.Id, linked.MemberUserId);
    }

    [Fact]
    public async Task Provision_UsernameOverride_Respected()
    {
        var (_, _, svc, _, member) = await SetupMemberAsync();

        var dto = await svc.ProvisionUserAccountAsync(member.Id, Guid.NewGuid(), "baolhtx");

        Assert.Equal("baolhtx", dto.Username);
    }

    [Fact]
    public async Task Provision_AlreadyProvisioned_Throws()
    {
        var (_, _, svc, _, member) = await SetupMemberAsync();
        await svc.ProvisionUserAccountAsync(member.Id, Guid.NewGuid());

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(
            () => svc.ProvisionUserAccountAsync(member.Id, Guid.NewGuid()));
        Assert.Contains("đã có tài khoản", ex.Message);
    }

    [Fact]
    public async Task Provision_UsernameConflict_Throws()
    {
        var (scope, db, svc, htxId, member) = await SetupMemberAsync();
        // User khác tenant đã chiếm username "mem-htx-2026-0001"
        var otherTenant = new TenantId(Guid.NewGuid());
        db.Users.Add(new DemoUser(otherTenant, "mem-htx-2026-0001", "hash", "User Khác", UserRole.Staff));
        await db.SaveChangesAsync();

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(
            () => svc.ProvisionUserAccountAsync(member.Id, Guid.NewGuid()));
        Assert.Contains("đã tồn tại", ex.Message);
        scope.Dispose();
    }

    [Fact]
    public async Task Reprovision_ResetsPassword_SameUser_BumpsTokenVersion()
    {
        var (_, db, svc, _, member) = await SetupMemberAsync();
        var first = await svc.ProvisionUserAccountAsync(member.Id, Guid.NewGuid());

        // Member đã đổi password → officer reset về default trên CÙNG user row.
        var second = await svc.ReprovisionUserAccountAsync(member.Id, Guid.NewGuid());

        Assert.Equal(first.UserId, second.UserId);
        Assert.Equal(first.Username, second.Username);
        Assert.True(second.MustChangePassword);

        var user = await db.Users.IgnoreQueryFilters().SingleAsync(u => u.Id == second.UserId);
        Assert.True(user.IsActive);
        Assert.True(user.MustChangePassword);
        Assert.True(BCrypt.Net.BCrypt.Verify(MemberRegistryService.DefaultMemberPassword, user.PasswordHash));
        Assert.Equal(1, user.TokenVersion); // JWT cũ bị revoke
        Assert.Equal(user.Id,
            (await db.Members.IgnoreQueryFilters().SingleAsync(m => m.Id == member.Id)).MemberUserId);
    }

    [Fact]
    public async Task GetForUserAsync_ResolvesMember_ByUserAndTenant()
    {
        var (_, _, svc, htxId, member) = await SetupMemberAsync();
        var dto = await svc.ProvisionUserAccountAsync(member.Id, Guid.NewGuid());

        var found = await svc.GetForUserAsync(dto.UserId, htxId.Value);

        Assert.NotNull(found);
        Assert.Equal(member.Id, found!.Id);
        Assert.Equal(dto.UserId, found.MemberUserId);
    }

    [Fact]
    public async Task GetForUserAsync_WrongTenant_ReturnsNull()
    {
        var (_, _, svc, _, member) = await SetupMemberAsync();
        var dto = await svc.ProvisionUserAccountAsync(member.Id, Guid.NewGuid());

        // tenant_id claim của HTX khác → KHÔNG thấy member (isolation).
        Assert.Null(await svc.GetForUserAsync(dto.UserId, Guid.NewGuid()));
        // user không link member nào → null.
        Assert.Null(await svc.GetForUserAsync(Guid.NewGuid(), Guid.NewGuid()));
    }

    [Fact]
    public void ChangePassword_ClearsMustChangePassword()
    {
        var user = new DemoUser(new TenantId(Guid.NewGuid()), "mem-x", "hash", "Member", UserRole.HtxMember);
        user.RequirePasswordChange();
        Assert.True(user.MustChangePassword);

        user.ChangePassword("newhash");

        Assert.False(user.MustChangePassword);
        Assert.Equal("newhash", user.PasswordHash);
    }

    [Fact]
    public async Task Provision_PropagatesUserUpserted_ForSqliteMirror()
    {
        // Seam coverage: ShopERP login đọc SQLite — provision trên Gateway (PG) phải
        // publish user.upserted (outbox durable + direct) với MustChangePassword=true.
        var (_, db, _, _, member) = await SetupMemberAsync();
        var outbox = new Mock<VanAn.CoreHub.Infrastructure.Messaging.IOutboxRepository>();
        var publisher = new Mock<VanAn.CoreHub.Infrastructure.Messaging.INatsEventPublisher>();
        var svc = new MemberRegistryService(db, NullLogger<MemberRegistryService>.Instance,
            outbox.Object, publisher.Object);

        var dto = await svc.ProvisionUserAccountAsync(member.Id, Guid.NewGuid());

        outbox.Verify(o => o.EnqueueAsync(
            It.Is<VanAn.Shared.Domain.OutboxEvent>(e =>
                e.EventType == "UserUpserted" && e.EventData.Contains("\"MustChangePassword\":true")),
            It.IsAny<CancellationToken>()), Times.Once);

        publisher.Verify(p => p.PublishAsync(
            "vanan.cloud.user.upserted",
            It.Is<byte[]>(b => System.Text.Encoding.UTF8.GetString(b).Contains("\"MustChangePassword\":true")
                && System.Text.Encoding.UTF8.GetString(b).Contains(dto.Username)),
            It.IsAny<IReadOnlyDictionary<string, string>?>(),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Reprovision_PropagatesUpserted_WithResetHashAndFlag()
    {
        var (_, db, _, _, member) = await SetupMemberAsync();
        var outbox = new Mock<VanAn.CoreHub.Infrastructure.Messaging.IOutboxRepository>();
        var publisher = new Mock<VanAn.CoreHub.Infrastructure.Messaging.INatsEventPublisher>();
        var svc = new MemberRegistryService(db, NullLogger<MemberRegistryService>.Instance,
            outbox.Object, publisher.Object);
        await svc.ProvisionUserAccountAsync(member.Id, Guid.NewGuid());

        publisher.Invocations.Clear();
        var dto = await svc.ReprovisionUserAccountAsync(member.Id, Guid.NewGuid());

        publisher.Verify(p => p.PublishAsync(
            "vanan.cloud.user.upserted",
            It.Is<byte[]>(b => System.Text.Encoding.UTF8.GetString(b).Contains("\"MustChangePassword\":true")),
            It.IsAny<IReadOnlyDictionary<string, string>?>(),
            It.IsAny<CancellationToken>()), Times.Once);
        Assert.True(dto.MustChangePassword);
    }
}
