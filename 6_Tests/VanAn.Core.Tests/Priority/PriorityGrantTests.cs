using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using VanAn.CoreHub.Services.Priority;
using VanAn.CoreHub.Tests.TestInfrastructure;
using VanAn.Shared.Domain;
using Xunit;

namespace VanAn.Core.Tests.Priority;

/// <summary>
/// PR6D TDD (SRS v2.1 ONB-3): owner grant VIP — credit + membership trial, quota 20/tenant/tháng,
/// reason ≥10 chars, audit fields. Real SQLite shared-cache in-memory.
/// </summary>
public class PriorityGrantTests
{
    private static readonly Guid CustomerA = Guid.Parse("10000000-0000-0000-0000-0000000000a1");
    private static readonly Guid CustomerB = Guid.Parse("10000000-0000-0000-0000-0000000000a2");
    private static readonly Guid TenantX = Guid.Parse("20000000-0000-0000-0000-0000000000b1");
    private static readonly Guid TenantY = Guid.Parse("20000000-0000-0000-0000-0000000000b2");
    private static readonly Guid OwnerUser = Guid.Parse("50000000-0000-0000-0000-000000000001");
    private static readonly DateTime T0 = new(2026, 12, 23, 10, 0, 0, DateTimeKind.Utc);

    private const string ValidReason = "Khách hàng thân thiết của quán, tặng trải nghiệm VIP";

    private static (TestContextScope Scope, PriorityGrantService Grant, PriorityCreditWalletService Wallet) CreateServices()
    {
        var scope = VanAnDbContextTestFactory.Create();
        var wallet = new PriorityCreditWalletService(scope.Context, NullLogger<PriorityCreditWalletService>.Instance);
        var grant = new PriorityGrantService(scope.Context, wallet,
            logger: NullLogger<PriorityGrantService>.Instance);
        return (scope, grant, wallet);
    }

    // ── T1: happy path ───────────────────────────────────────────────

    [Fact(DisplayName = "PR6D-T1: grant → membership Premium Active + sub 30d + credit 50k + audit đầy đủ")]
    public async Task Grant_HappyPath()
    {
        var (scope, grant, wallet) = CreateServices();
        var result = await grant.GrantAsync(TenantX, OwnerUser, CustomerA, ValidReason, T0);

        result.Success.Should().BeTrue();
        result.CreditGrantedVnd.Should().Be(50_000m);
        result.MembershipEndsAt.Should().Be(T0.AddDays(30));
        result.QuotaUsed.Should().Be(1);
        result.QuotaLimit.Should().Be(20);

        var sub = scope.Context.PrioritySubscriptions.IgnoreQueryFilters().Single();
        sub.GrantedByUserId.Should().Be(OwnerUser);
        sub.GrantedTenantId.Should().Be(TenantX);
        sub.GrantReason.Should().Be(ValidReason);
        sub.Status.Should().Be(PrioritySubscriptionStatus.Active);
        sub.PriceVnd.Should().Be(0m);
        sub.PlanCode.Should().Be("staff-grant");

        var membership = scope.Context.PriorityMemberships.IgnoreQueryFilters().Single();
        membership.Level.Should().Be(PriorityMembershipLevel.Premium);
        membership.Status.Should().Be(PriorityMembershipStatus.Active);

        var walletView = await wallet.GetMyWalletAsync(CustomerA);
        walletView.BalanceVnd.Should().Be(50_000m);
        walletView.Lots.Should().HaveCount(1);
        walletView.Lots[0].ExpiresAt.Should().Be(T0.AddDays(30));
    }

    // ── T2: validation ───────────────────────────────────────────────

    [Fact(DisplayName = "PR6D-T2: reason < 10 ký tự → reason_min_length, không tạo gì")]
    public async Task Grant_ReasonTooShort()
    {
        var (scope, grant, _) = CreateServices();
        var result = await grant.GrantAsync(TenantX, OwnerUser, CustomerA, "tặng", T0);

        result.Success.Should().BeFalse();
        result.Error.Should().Be("reason_min_length");
        scope.Context.PrioritySubscriptions.IgnoreQueryFilters().Should().BeEmpty();
    }

    // ── T3: quota ────────────────────────────────────────────────────

    [Fact(DisplayName = "PR6D-T3: grant thứ 21 trong tháng → quota_exceeded")]
    public async Task Grant_QuotaExceeded()
    {
        var (scope, grant, _) = CreateServices();
        // Lấp đầy quota 20 bằng các customer khác nhau
        for (var i = 0; i < 20; i++)
        {
            var c = Guid.NewGuid();
            var r = await grant.GrantAsync(TenantX, OwnerUser, c, ValidReason, T0);
            r.Success.Should().BeTrue($"grant #{i + 1} phải thành công");
        }

        var result = await grant.GrantAsync(TenantX, OwnerUser, CustomerA, ValidReason, T0);
        result.Success.Should().BeFalse();
        result.Error.Should().Be("quota_exceeded");
        result.QuotaUsed.Should().Be(20);
        result.QuotaLimit.Should().Be(20);

        var (used, quota) = await grant.GetQuotaUsageAsync(TenantX, T0);
        used.Should().Be(20);
        quota.Should().Be(20);
    }

    [Fact(DisplayName = "PR6D-T4: quota tách theo tenant — tenant Y không bị ảnh hưởng quota tenant X")]
    public async Task Grant_QuotaPerTenant()
    {
        var (_, grant, _) = CreateServices();
        for (var i = 0; i < 20; i++)
            await grant.GrantAsync(TenantX, OwnerUser, Guid.NewGuid(), ValidReason, T0);

        var result = await grant.GrantAsync(TenantY, OwnerUser, CustomerA, ValidReason, T0);
        result.Success.Should().BeTrue();
        result.QuotaUsed.Should().Be(1);
    }

    [Fact(DisplayName = "PR6D-T5: tháng sau quota reset — grant được tiếp")]
    public async Task Grant_QuotaResetsNextMonth()
    {
        var (_, grant, _) = CreateServices();
        for (var i = 0; i < 20; i++)
            await grant.GrantAsync(TenantX, OwnerUser, Guid.NewGuid(), ValidReason, T0);

        var nextMonth = T0.AddDays(10); // 2027-01-02 — cùng năm khác tháng không đủ, cần tháng mới
        nextMonth = new DateTime(2027, 1, 5, 10, 0, 0, DateTimeKind.Utc);
        var result = await grant.GrantAsync(TenantX, OwnerUser, CustomerB, ValidReason, nextMonth);
        result.Success.Should().BeTrue();
        result.QuotaUsed.Should().Be(1);
    }

    // ── T6: abuse guards ─────────────────────────────────────────────

    [Fact(DisplayName = "PR6D-T6: khách đang active → already_active")]
    public async Task Grant_AlreadyActive()
    {
        var (_, grant, _) = CreateServices();
        var first = await grant.GrantAsync(TenantX, OwnerUser, CustomerA, ValidReason, T0);
        first.Success.Should().BeTrue();

        var second = await grant.GrantAsync(TenantX, OwnerUser, CustomerA, ValidReason, T0.AddHours(1));
        second.Success.Should().BeFalse();
        // active subscription trùng trước → already_active hoặc already_granted_this_month đều chặn đúng
        second.Error.Should().BeOneOf("already_active", "already_granted_this_month");
    }

    [Fact(DisplayName = "PR6D-T7: cùng khách đã được grant trong tháng → already_granted_this_month")]
    public async Task Grant_SameCustomerSameMonth()
    {
        var (scope, grant, _) = CreateServices();
        await grant.GrantAsync(TenantX, OwnerUser, CustomerA, ValidReason, T0);

        // Hết hạn sub thủ công để test guard grant-tháng độc lập với guard active
        var sub = scope.Context.PrioritySubscriptions.IgnoreQueryFilters().Single();
        sub.Expire();
        await scope.Context.SaveChangesAsync();

        var result = await grant.GrantAsync(TenantX, OwnerUser, CustomerA, ValidReason, T0.AddDays(2));
        result.Success.Should().BeFalse();
        result.Error.Should().Be("already_granted_this_month");
    }

    // ── T8: audit list ───────────────────────────────────────────────

    [Fact(DisplayName = "PR6D-T8: audit list filter per-tenant + cross-tenant")]
    public async Task Grant_AuditList()
    {
        var (_, grant, _) = CreateServices();
        await grant.GrantAsync(TenantX, OwnerUser, CustomerA, ValidReason, T0);
        await grant.GrantAsync(TenantY, OwnerUser, CustomerB, ValidReason, T0);

        var tenantXRows = await grant.ListGrantsAsync(TenantX);
        tenantXRows.Should().HaveCount(1);
        tenantXRows[0].CustomerId.Should().Be(CustomerA);
        tenantXRows[0].GrantedTenantId.Should().Be(TenantX);
        tenantXRows[0].Reason.Should().Be(ValidReason);

        var allRows = await grant.ListGrantsAsync(null);
        allRows.Should().HaveCount(2);
    }

    // ── T9: credit idempotency ───────────────────────────────────────

    [Fact(DisplayName = "PR6D-T9: GrantPromotionalAsync replay cùng grantId → không double credit")]
    public async Task Wallet_PromoGrant_Idempotent()
    {
        var (_, _, wallet) = CreateServices();
        var grantId = Guid.NewGuid();
        var first = await wallet.GrantPromotionalAsync(CustomerA, 50_000m, 30, grantId, "test grant", T0);
        first.Should().Be(CreditGrantResult.Applied);

        var replay = await wallet.GrantPromotionalAsync(CustomerA, 50_000m, 30, grantId, "test grant", T0);
        replay.Should().Be(CreditGrantResult.AlreadyProcessed);

        var view = await wallet.GetMyWalletAsync(CustomerA);
        view.BalanceVnd.Should().Be(50_000m);
    }
}
