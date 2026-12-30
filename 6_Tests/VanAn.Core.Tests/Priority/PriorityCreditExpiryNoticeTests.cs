using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using VanAn.CoreHub.Services;
using VanAn.CoreHub.Services.Priority;
using VanAn.CoreHub.Tests.TestInfrastructure;
using VanAn.Shared.Domain;
using Xunit;

namespace VanAn.Core.Tests.Priority;

/// <summary>
/// M1 TDD: T-2h vé expiry notification — scan lots sắp hết hạn, notify in-app idempotent.
/// Real SQLite shared-cache in-memory (VanAnDbContextTestFactory).
/// </summary>
public class PriorityCreditExpiryNoticeTests
{
    private static readonly Guid CustomerA = Guid.Parse("10000000-0000-0000-0000-0000000000a1");
    private static readonly Guid Payment1 = Guid.Parse("30000000-0000-0000-0000-000000000001");
    private static readonly DateTime T0 = new(2026, 12, 24, 10, 0, 0, DateTimeKind.Utc);

    private static (TestContextScope Scope, PriorityCreditExpiryNoticeService Svc) Create()
    {
        var scope = VanAnDbContextTestFactory.Create();
        var center = new NotificationCenterService(
            scope.Context, NullLogger<NotificationCenterService>.Instance);
        var svc = new PriorityCreditExpiryNoticeService(
            scope.Context, center, push: null,
            logger: NullLogger<PriorityCreditExpiryNoticeService>.Instance);
        return (scope, svc);
    }

    private static async Task SeedExpiringLotAsync(
        TestContextScope scope, Guid customerId, decimal remaining, DateTime expiresAt,
        decimal granted = 50_000m)
    {
        var wallet = new PriorityCreditWalletService(scope.Context, NullLogger<PriorityCreditWalletService>.Instance);
        // Grant với expiry theo duration policy: purchasedAt = expiresAt - 7d.
        var result = await wallet.GrantPurchaseAsync(
            customerId, "vip-ticket-week", granted, CreditExpiryPolicy.ExpiresWithDuration, 7,
            Payment1 == Guid.Empty ? Guid.NewGuid() : Payment1,
            expiresAt.AddDays(-7));
        result.Should().Be(CreditGrantResult.Applied);
        if (remaining < granted)
        {
            // Burn phần chênh để còn đúng remaining.
            var lot = scope.Context.PriorityCreditLots.IgnoreQueryFilters().First();
            lot.BurnUpTo(granted - remaining);
            await scope.Context.SaveChangesAsync();
        }
    }

    [Fact(DisplayName = "M1-T1: lot expire trong T-2h → notification được tạo với referenceType/Id đúng")]
    public async Task ExpiringWithinWindow_Notifies()
    {
        var (scope, svc) = Create();
        await SeedExpiringLotAsync(scope, CustomerA, 30_000m, T0.AddHours(1));

        var notified = await svc.NotifyExpiringLotsAsync(nowUtc: T0);

        notified.Should().Be(1);
        var deliveries = scope.Context.PushNotificationDeliveries.IgnoreQueryFilters().ToList();
        deliveries.Should().HaveCount(1);
        deliveries[0].ReferenceType.Should().Be("credit-expiry-notice");
        deliveries[0].CustomerId.Should().Be(CustomerA);
        deliveries[0].Title.Should().Contain("sắp hết hạn");
        deliveries[0].Body.Should().Contain("30");
    }

    [Fact(DisplayName = "M1-T2: lot expire sau T-2h (xa window) → KHÔNG notify")]
    public async Task ExpiringBeyondWindow_NoNotify()
    {
        var (scope, svc) = Create();
        await SeedExpiringLotAsync(scope, CustomerA, 30_000m, T0.AddHours(5));

        var notified = await svc.NotifyExpiringLotsAsync(nowUtc: T0);

        notified.Should().Be(0);
        scope.Context.PushNotificationDeliveries.IgnoreQueryFilters().Should().BeEmpty();
    }

    [Fact(DisplayName = "M1-T3: lot đã hết credit (Remaining=0) → KHÔNG notify")]
    public async Task ExhaustedLot_NoNotify()
    {
        var (scope, svc) = Create();
        await SeedExpiringLotAsync(scope, CustomerA, 0m, T0.AddHours(1));

        var notified = await svc.NotifyExpiringLotsAsync(nowUtc: T0);

        notified.Should().Be(0);
    }

    [Fact(DisplayName = "M1-T4: scan lần 2 cùng lot → KHÔNG gửi trùng (idempotent)")]
    public async Task SecondScan_NoDuplicate()
    {
        var (scope, svc) = Create();
        await SeedExpiringLotAsync(scope, CustomerA, 30_000m, T0.AddHours(1));

        var first = await svc.NotifyExpiringLotsAsync(nowUtc: T0);
        var second = await svc.NotifyExpiringLotsAsync(nowUtc: T0.AddHours(1));

        first.Should().Be(1);
        second.Should().Be(0);
        scope.Context.PushNotificationDeliveries.IgnoreQueryFilters().Should().HaveCount(1);
    }

    [Fact(DisplayName = "M1-T5: membership credit (không ExpiresAt) → KHÔNG notify")]
    public async Task NoExpiryLot_NoNotify()
    {
        var (scope, svc) = Create();
        var wallet = new PriorityCreditWalletService(scope.Context, NullLogger<PriorityCreditWalletService>.Instance);
        await wallet.GrantPurchaseAsync(
            CustomerA, "vip-month", 300_000m, CreditExpiryPolicy.NeverExpires, 0, Payment1, T0);

        var notified = await svc.NotifyExpiringLotsAsync(nowUtc: T0);

        notified.Should().Be(0);
    }

    [Fact(DisplayName = "M1-T6: lot đã expired (qua hạn) → KHÔNG notify notice (đã xử lý bởi expiry path)")]
    public async Task AlreadyExpiredLot_NoNotify()
    {
        var (scope, svc) = Create();
        await SeedExpiringLotAsync(scope, CustomerA, 30_000m, T0.AddHours(-1)); // đã quá hạn

        var notified = await svc.NotifyExpiringLotsAsync(nowUtc: T0);

        notified.Should().Be(0);
    }
}
