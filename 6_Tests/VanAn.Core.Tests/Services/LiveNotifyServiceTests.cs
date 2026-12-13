using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using VanAn.CoreHub.Domain.Repositories;
using VanAn.CoreHub.Infrastructure;
using VanAn.CoreHub.Infrastructure.Messaging;
using VanAn.CoreHub.Services;
using VanAn.CoreHub.Tests.TestInfrastructure;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Aggregates.SystemSettingAggregate;
using VanAn.Shared.Services;
using Xunit;

namespace VanAn.Core.Tests.Services;

/// <summary>
/// PU2: live→push trigger — session chuyển Live → push "đang live" cho khách đã opt-in.
/// Flag Livestream_PushNotify + rate-cap 6h + fail-open (sender lỗi không ảnh hưởng mark-Live).
/// </summary>
public class LiveNotifyServiceTests
{
    private static readonly Guid TenantA = Guid.Parse("00000000-0000-0000-0000-0000000000a1");
    private static readonly Guid TenantB = Guid.Parse("00000000-0000-0000-0000-0000000000b2");
    private static readonly Guid StreamId = Guid.Parse("00000000-0000-0000-0000-00000000051d");

    private static Mock<IShopFeatureSettingsService> SettingsWith(bool pushNotifyOn)
    {
        var m = new Mock<IShopFeatureSettingsService>();
        m.Setup(s => s.IsEnabledAsync(TenantA, nameof(ShopFeatureSettingsDto.Livestream_PushNotify), It.IsAny<CancellationToken>()))
            .ReturnsAsync(pushNotifyOn);
        return m;
    }

    private static (Mock<PushNotificationService> Sender, List<IReadOnlyList<Guid>> CapturedIds, List<string?> CapturedUrls)
        MockSender(bool throwOnSend = false)
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["PushNotifications:VapidPrivateKey"] = "test-private",
            ["PushNotifications:VapidPublicKey"] = "test-public",
        }).Build();
        var repo = new Mock<IPushSubscriptionRepository>();
        var sender = new Mock<PushNotificationService>(
            config, NullLogger<PushNotificationService>.Instance, repo.Object,
            (INatsEventPublisher?)null, (IVanAnDbContext?)null, (INotificationCenterService?)null);

        var ids = new List<IReadOnlyList<Guid>>();
        var urls = new List<string?>();
        var setup = sender.Setup(s => s.SendBulkNotificationAsync(
                It.IsAny<IReadOnlyList<Guid>>(), It.IsAny<string>(), It.IsAny<string>(),
                It.IsAny<string?>(), It.IsAny<Guid?>(), It.IsAny<NotificationCategory?>(),
                It.IsAny<string?>(), It.IsAny<Guid?>()))
            .Callback<IReadOnlyList<Guid>, string, string, string?, Guid?, NotificationCategory?, string?, Guid?>(
                (c, _, _, url, _, _, _, _) => { ids.Add(c); urls.Add(url); });
        if (throwOnSend)
            setup.ThrowsAsync(new InvalidOperationException("webpush down"));
        else
            setup.ReturnsAsync((1, 0));
        return (sender, ids, urls);
    }

    private static void SeedTenant(TestContextScope scope, Guid tenantId, string name)
    {
        var tenant = VanAn.Shared.Domain.Aggregates.TenantAggregate.Tenant
            .CreateCompany(new TenantId(tenantId), name);
        scope.Context.Tenants.Add(tenant);
        scope.Context.SaveChanges();
    }

    private static void SeedSubscription(TestContextScope scope, Guid tenantId, Guid customerId)
    {
        scope.Context.PushSubscriptions.Add(new PushSubscription(
            new TenantId(tenantId), customerId, "{\"endpoint\":\"https://x\",\"keys\":{}}"));
        scope.Context.SaveChanges();
    }

    // PU2-T1: flag OFF → không gọi sender
    [Fact(DisplayName = "PU2-T1: Livestream_PushNotify OFF → không gửi push")]
    public async Task Notify_FlagOff_Skips()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var (sender, ids, _) = MockSender();

        await LiveNotifyService.NotifyCoreAsync(
            scope.Context, SettingsWith(false).Object, sender.Object,
            TenantA, StreamId, "Live bán hàng", NullLogger<LiveNotifyService>.Instance);

        Assert.Empty(ids);
    }

    // PU2-T2: rate-cap — push gần nhất <6h → skip
    [Fact(DisplayName = "PU2-T2: push lần 2 trong 6h → bị rate-cap")]
    public async Task Notify_RateCap_Skips()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        SeedTenant(scope, TenantA, "Shop A");
        SeedSubscription(scope, TenantA, Guid.NewGuid());
        scope.Context.SystemSettings.Add(new SystemSetting(
            new TenantId(TenantA), $"livepush:last:{TenantA}", DateTime.UtcNow.AddHours(-2).ToString("O")));
        await scope.Context.SaveChangesAsync();

        var (sender, ids, _) = MockSender();
        await LiveNotifyService.NotifyCoreAsync(
            scope.Context, SettingsWith(true).Object, sender.Object,
            TenantA, StreamId, "Live", NullLogger<LiveNotifyService>.Instance);

        Assert.Empty(ids);
    }

    // PU2-T3: chỉ customer tenant đó có subscription → đúng ids + payload
    [Fact(DisplayName = "PU2-T3: gửi đúng customerIds của tenant + url /live/{id} + tên shop")]
    public async Task Notify_SendsToTenantSubscribers()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        SeedTenant(scope, TenantA, "Quán Cô Ba");
        var c1 = Guid.NewGuid();
        var c2 = Guid.NewGuid();
        SeedSubscription(scope, TenantA, c1);
        SeedSubscription(scope, TenantA, c2);
        SeedSubscription(scope, TenantB, Guid.NewGuid()); // tenant khác — không được nhận

        var (sender, ids, urls) = MockSender();
        await LiveNotifyService.NotifyCoreAsync(
            scope.Context, SettingsWith(true).Object, sender.Object,
            TenantA, StreamId, "Xả kho cuối tuần", NullLogger<LiveNotifyService>.Instance);

        sender.Verify(s => s.SendBulkNotificationAsync(
            It.Is<IReadOnlyList<Guid>>(l => l.Count == 2 && l.Contains(c1) && l.Contains(c2)),
            It.Is<string>(t => t.Contains("Quán Cô Ba")),
            It.Is<string>(b => b.Contains("Xả kho cuối tuần")),
            It.Is<string?>(u => u != null && u.Contains($"/live/{StreamId}")),
            It.IsAny<Guid?>(), It.IsAny<NotificationCategory?>(), It.IsAny<string?>(), It.IsAny<Guid?>()), Times.Once);
    }

    // PU2-T4: sender throw → nuốt lỗi, không propagate (NFR-3 fail-open)
    [Fact(DisplayName = "PU2-T4: sender lỗi → NotifyCore không throw")]
    public async Task Notify_SenderThrows_FailOpen()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        SeedTenant(scope, TenantA, "Shop A");
        SeedSubscription(scope, TenantA, Guid.NewGuid());
        var (sender, _, _) = MockSender(throwOnSend: true);

        var ex = await Record.ExceptionAsync(() => LiveNotifyService.NotifyCoreAsync(
            scope.Context, SettingsWith(true).Object, sender.Object,
            TenantA, StreamId, "Live", NullLogger<LiveNotifyService>.Instance));

        Assert.Null(ex);
    }

    // PU2-T5: sau khi gửi → stamp rate-cap timestamp
    [Fact(DisplayName = "PU2-T5: gửi xong → SystemSettings livepush:last được ghi")]
    public async Task Notify_Sent_StampsRateCap()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        SeedTenant(scope, TenantA, "Shop A");
        SeedSubscription(scope, TenantA, Guid.NewGuid());
        var (sender, _, _) = MockSender();

        await LiveNotifyService.NotifyCoreAsync(
            scope.Context, SettingsWith(true).Object, sender.Object,
            TenantA, StreamId, "Live", NullLogger<LiveNotifyService>.Instance);

        var row = await scope.Context.SystemSettings.IgnoreQueryFilters()
            .FirstOrDefaultAsync(s => s.Key == $"livepush:last:{TenantA}");
        Assert.NotNull(row);
        Assert.True(DateTime.TryParse(row!.Value, out var stamped));
        Assert.True((DateTime.UtcNow - stamped).TotalMinutes < 5);
    }

    // PU2-T6: không có subscriber → không gọi sender nhưng vẫn stamp? — spec: không gửi = không stamp
    // (để lần live sau khi có subscriber vẫn gửi được). Sender với list rỗng = no-op.
    [Fact(DisplayName = "PU2-T6: không có subscriber → sender được gọi với list rỗng (no-op)")]
    public async Task Notify_NoSubscribers_SendsEmpty()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        SeedTenant(scope, TenantA, "Shop A");
        var (sender, ids, _) = MockSender();

        await LiveNotifyService.NotifyCoreAsync(
            scope.Context, SettingsWith(true).Object, sender.Object,
            TenantA, StreamId, "Live", NullLogger<LiveNotifyService>.Instance);

        // Cho phép gọi với list rỗng hoặc không gọi — miễn không gửi cho ai.
        Assert.All(ids, l => Assert.Empty(l));
    }
}
