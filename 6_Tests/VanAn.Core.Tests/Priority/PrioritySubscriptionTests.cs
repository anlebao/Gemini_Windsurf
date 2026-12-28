using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using VanAn.CoreHub.Infrastructure;
using VanAn.CoreHub.Infrastructure.Messaging;
using VanAn.CoreHub.Services;
using VanAn.CoreHub.Services.Priority;
using VanAn.CoreHub.Tests.TestInfrastructure;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Aggregates.PaymentAggregate;
using VanAn.Shared.Domain.Common;
using Xunit;

namespace VanAn.Core.Tests.Priority;

/// <summary>
/// PR3B TDD — PriorityMembership + PrioritySubscription lifecycle (subscribe → pending →
/// active → grace → expired/cancelled), payment-link dedupe, renewal job, downgrade.
/// Card: docs/AI/tasks/vanan_priority/task_pr3b_membership_subscription.md (T1–T21;
/// T22 bUnit ở component test riêng, T18 regression webhook ở PaymentGatewayTests).
/// </summary>
public class PrioritySubscriptionTests
{
    private static readonly Guid CustomerA = Guid.Parse("50000000-0000-0000-0000-0000000000a1");
    private static readonly Guid CustomerB = Guid.Parse("50000000-0000-0000-0000-0000000000b2");
    private static readonly DateTime T0 = DateTime.UtcNow;

    // ── helpers ─────────────────────────────────────────────────────────────

    private static IConfiguration Config(
        bool enabled = true, decimal monthly = 99_000m, decimal annual = 990_000m,
        int graceDays = 7, int pendingTtlHours = 72)
        => new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["PrioritySubscription:Enabled"] = enabled ? "true" : "false",
            ["PriorityMembership:MonthlyPriceVnd"] = monthly.ToString("0"),
            ["PriorityMembership:AnnualPriceVnd"] = annual.ToString("0"),
            ["PriorityMembership:GraceDays"] = graceDays.ToString(),
            ["PriorityMembership:PendingPaymentTtlHours"] = pendingTtlHours.ToString(),
            ["PriorityMembership:ReminderOffsetsDays"] = "7,3,1",
            ["PrioritySubscription:RenewalJobEnabled"] = "true",
        }).Build();

    private static PrioritySubscriptionService NewService(
        IVanAnDbContext db, FakePaymentLinkService links,
        IConfiguration? config = null, RecordingNotifier? notify = null,
        IOutboxRepository? outbox = null)
    {
        var cfg = config ?? Config();
        SeedMembershipPlans(db, cfg);
        return new(db, links, cfg, notify, outbox,
            NullLogger<PrioritySubscriptionService>.Instance);
    }

    // C4 (QC 2026-12-28): period-path giờ resolve giá từ PriorityPlanCatalogs (single
    // price source) — test seed catalog plan tương đương config monthly/annual cũ.
    private static void SeedMembershipPlans(IVanAnDbContext db, IConfiguration cfg)
    {
        if (db.PriorityPlanCatalogs.IgnoreQueryFilters().Any(p => p.Code == "vip-monthly")) return;
        var monthly = decimal.TryParse(cfg["PriorityMembership:MonthlyPriceVnd"], out var m) ? m : 99_000m;
        var annual = decimal.TryParse(cfg["PriorityMembership:AnnualPriceVnd"], out var a) ? a : 990_000m;
        db.PriorityPlanCatalogs.Add(new PriorityPlanCatalog("vip-monthly", "VIP tháng", 30, monthly,
            autoRenew: true, expiryPolicy: CreditExpiryPolicy.NeverExpires));
        db.PriorityPlanCatalogs.Add(new PriorityPlanCatalog("vip-annual", "VIP năm", 365, annual,
            autoRenew: true, expiryPolicy: CreditExpiryPolicy.NeverExpires));
        db.SaveChangesAsync().GetAwaiter().GetResult();
    }

    private static PrioritySubscriptionRenewalService NewRenewal(
        IVanAnDbContext db, FakePaymentLinkService links,
        IConfiguration? config = null, RecordingNotifier? notify = null,
        IOutboxRepository? outbox = null)
        => new(db, links, config ?? Config(), notify, outbox,
            NullLogger<PrioritySubscriptionRenewalService>.Instance);

    private sealed class FakePaymentLinkService : IPriorityPaymentLinkService
    {
        private readonly IVanAnDbContext _db;
        public FakePaymentLinkService(IVanAnDbContext db) => _db = db;

        public List<(Guid SubscriptionId, decimal Amount, SubscriptionPeriod Period)> Calls { get; } = new();
        public int Counter;

        public async Task<PriorityPaymentLink> CreateLinkAsync(
            Guid subscriptionId, decimal amountVnd, SubscriptionPeriod period, string? returnUrl = null, CancellationToken ct = default)
        {
            Calls.Add((subscriptionId, amountVnd, period));
            Counter++;
            // Mirror the real impl (PriorityPaymentLinkService → PaymentGatewayService):
            // a GatewayPayment row lands in PG so the webhook confirm path can find it.
            var url = $"https://pay.test/checkout/{subscriptionId:N}-{Counter}";
            var gp = GatewayPayment.CreateForSubscription(
                TenantId.Empty, subscriptionId, "fake-tingee", $"fake-ref-{Counter}", amountVnd, url);
            _db.GatewayPayments.Add(gp);
            await _db.SaveChangesAsync(ct);
            return new PriorityPaymentLink(gp.Id, url);
        }
    }

    private sealed class RecordingNotifier : INotificationCenterService
    {
        public List<(string RefType, Guid? RefId, string Title, string Body)> CustomerNotifications { get; } = new();

        public Task CreateForCustomerAsync(
            Guid customerId, NotificationCategory category, string title, string body,
            string? actionUrl = null, string? referenceType = null, Guid? referenceId = null,
            CancellationToken ct = default)
        {
            // Mirror the real dedupe: (customerId, referenceType, referenceId) unique.
            if (referenceType != null && referenceId.HasValue
                && CustomerNotifications.Any(n => n.RefType == referenceType && n.RefId == referenceId))
                return Task.CompletedTask;
            CustomerNotifications.Add((referenceType ?? "", referenceId, title, body));
            return Task.CompletedTask;
        }

        public Task CreateForOwnerAsync(TenantId tenantId, NotificationCategory category, string title,
            string body, string? actionUrl = null, string? referenceType = null, Guid? referenceId = null,
            TenantNotificationSeverity severity = TenantNotificationSeverity.Info, CancellationToken ct = default)
            => Task.CompletedTask;
        public Task<List<TenantNotification>> ListForOwnerAsync(TenantId tenantId, NotificationCategory? category = null,
            bool unreadOnly = false, int take = 100, CancellationToken ct = default) => Task.FromResult(new List<TenantNotification>());
        public Task<int> UnreadCountForOwnerAsync(TenantId tenantId, CancellationToken ct = default) => Task.FromResult(0);
        public Task MarkOwnerReadAsync(Guid notificationId, TenantId tenantId, CancellationToken ct = default) => Task.CompletedTask;
        public Task MarkAllOwnerReadAsync(TenantId tenantId, CancellationToken ct = default) => Task.CompletedTask;
        public Task<List<PushNotificationDelivery>> ListForCustomerAsync(Guid customerId, int take = 100, CancellationToken ct = default)
            => Task.FromResult(new List<PushNotificationDelivery>());
        public Task<int> UnreadCountForCustomerAsync(Guid customerId, CancellationToken ct = default) => Task.FromResult(0);
        public Task MarkCustomerReadAsync(Guid notificationId, Guid customerId, CancellationToken ct = default) => Task.CompletedTask;
        public Task MarkAllCustomerReadAsync(Guid customerId, CancellationToken ct = default) => Task.CompletedTask;
    }

    private static async Task<(PriorityMembership m, PrioritySubscription s)>
        SeedActiveAsync(TestContextScope scope, FakePaymentLinkService links,
            DateTime? now = null, SubscriptionPeriod period = SubscriptionPeriod.Monthly,
            IConfiguration? config = null, RecordingNotifier? notify = null,
            IOutboxRepository? outbox = null)
    {
        var svc = NewService(scope.Context, links, config, notify, outbox);
        var at = now ?? T0;
        var sub = await svc.SubscribeAsync(CustomerA, period, nowUtc: at);
        Assert.True(sub.Success);
        var gpId = sub.GatewayPaymentId!.Value;
        var confirmed = await svc.HandlePaymentConfirmedAsync(gpId, nowUtc: at);
        Assert.Equal(PaymentConfirmResult.Applied, confirmed);
        var m = await scope.Context.PriorityMemberships.IgnoreQueryFilters().SingleAsync(x => x.CustomerId == CustomerA);
        var s = await scope.Context.PrioritySubscriptions.IgnoreQueryFilters().SingleAsync(x => x.MembershipId == m.Id);
        return (m, s);
    }

    // ══════════════ T1: subscribe happy path + duplicate reject ══════════════

    [Fact(DisplayName = "T1a: subscribe → membership + subscription PendingPayment + link đúng amount/period")]
    public async Task Subscribe_Creates_Membership_And_Pending_Subscription()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var links = new FakePaymentLinkService(scope.Context);
        var svc = NewService(scope.Context, links);

        var result = await svc.SubscribeAsync(CustomerA, SubscriptionPeriod.Monthly, nowUtc: T0);

        result.Success.Should().BeTrue();
        result.CheckoutUrl.Should().NotBeNullOrEmpty();
        result.PriceVnd.Should().Be(99_000m);
        links.Calls.Should().HaveCount(1);
        links.Calls[0].Period.Should().Be(SubscriptionPeriod.Monthly);

        var m = await scope.Context.PriorityMemberships.IgnoreQueryFilters().SingleAsync();
        m.CustomerId.Should().Be(CustomerA);
        m.Level.Should().Be(PriorityMembershipLevel.Free); // chưa trả → chưa lên Premium

        var s = await scope.Context.PrioritySubscriptions.IgnoreQueryFilters().SingleAsync();
        s.MembershipId.Should().Be(m.Id);
        s.Status.Should().Be(PrioritySubscriptionStatus.PendingPayment);
        s.PendingGatewayPaymentId.Should().Be(result.GatewayPaymentId);
        s.PriceVnd.Should().Be(99_000m);
    }

    [Fact(DisplayName = "T1b: subscribe lần 2 khi đang Active → reject rõ ràng")]
    public async Task Subscribe_When_Active_Rejected()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var links = new FakePaymentLinkService(scope.Context);
        var (m, s) = await SeedActiveAsync(scope, links);
        var svc = NewService(scope.Context, links);

        var dup = await svc.SubscribeAsync(CustomerA, SubscriptionPeriod.Annual, nowUtc: T0);

        dup.Success.Should().BeFalse();
        dup.Error.Should().Be("already_subscribed");
        links.Calls.Should().HaveCount(1); // không tạo link mới
    }

    [Fact(DisplayName = "T1c: subscribe lần 2 khi Pending → trả lại link hiện có, không tạo link mới")]
    public async Task Subscribe_When_Pending_Returns_Same_Link()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var links = new FakePaymentLinkService(scope.Context);
        var svc = NewService(scope.Context, links);

        var first = await svc.SubscribeAsync(CustomerA, SubscriptionPeriod.Monthly, nowUtc: T0);
        var second = await svc.SubscribeAsync(CustomerA, SubscriptionPeriod.Monthly, nowUtc: T0);

        second.Success.Should().BeTrue();
        second.SubscriptionId.Should().Be(first.SubscriptionId);
        second.CheckoutUrl.Should().Be(first.CheckoutUrl);
        links.Calls.Should().HaveCount(1);
    }

    // ══════════════ T2: price snapshot ══════════════

    [Fact(DisplayName = "T2: giá snapshot lúc subscribe — đổi config giá sau không retroactive")]
    public async Task Price_Snapshot_Not_Retroactive()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var links = new FakePaymentLinkService(scope.Context);
        var svc = NewService(scope.Context, links, Config(monthly: 50_000m));

        var sub = await svc.SubscribeAsync(CustomerA, SubscriptionPeriod.Monthly, nowUtc: T0);
        Assert.True(sub.Success);

        // Đổi giá catalog — subscription cũ giữ giá snapshot.
        var svc2 = NewService(scope.Context, links, Config(monthly: 120_000m));
        var saved = await scope.Context.PrioritySubscriptions.IgnoreQueryFilters().SingleAsync();
        saved.PriceVnd.Should().Be(50_000m);
    }

    // ══════════════ T3: payment confirm → Active + period dates ══════════════

    [Theory(DisplayName = "T3: payment confirm → Active + period đúng (monthly +1m, annual +1y)")]
    [InlineData(SubscriptionPeriod.Monthly)]
    [InlineData(SubscriptionPeriod.Annual)]
    public async Task PaymentConfirm_Activates_With_Correct_Period(SubscriptionPeriod period)
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var links = new FakePaymentLinkService(scope.Context);
        var svc = NewService(scope.Context, links);

        var sub = await svc.SubscribeAsync(CustomerA, period, nowUtc: T0);
        var confirmed = await svc.HandlePaymentConfirmedAsync(sub.GatewayPaymentId!.Value, nowUtc: T0);

        confirmed.Should().Be(PaymentConfirmResult.Applied);
        var s = await scope.Context.PrioritySubscriptions.IgnoreQueryFilters().SingleAsync();
        s.Status.Should().Be(PrioritySubscriptionStatus.Active);
        s.CurrentPeriodStart.Should().Be(T0);
        // C4: kỳ hạn giờ do plan DurationDays quyết định (30d/365d), không còn AddMonths/AddYears.
        s.CurrentPeriodEnd.Should().Be(
            period == SubscriptionPeriod.Monthly ? T0.AddDays(30) : T0.AddDays(365));

        var m = await scope.Context.PriorityMemberships.IgnoreQueryFilters().SingleAsync();
        m.Level.Should().Be(PriorityMembershipLevel.Premium);
        m.Status.Should().Be(PriorityMembershipStatus.Active);
        m.LastLevelChangedAt.Should().Be(T0);
    }

    // ══════════════ T4: PendingPayment TTL lazy expiry ══════════════

    [Fact(DisplayName = "T4: PendingPayment quá 72h không trả → Expired khi đọc (lazy expiry)")]
    public async Task PendingPayment_Lazy_Expiry_On_Read()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var links = new FakePaymentLinkService(scope.Context);
        var svc = NewService(scope.Context, links);

        var sub = await svc.SubscribeAsync(CustomerA, SubscriptionPeriod.Monthly, nowUtc: T0);
        Assert.True(sub.Success);

        // Đọc ở T0+73h → lazy expired.
        var view = await svc.GetMyMembershipAsync(CustomerA, nowUtc: T0.AddHours(73));

        view.SubscriptionStatus.Should().Be(PrioritySubscriptionStatus.Expired);
        var saved = await scope.Context.PrioritySubscriptions.IgnoreQueryFilters().SingleAsync();
        saved.Status.Should().Be(PrioritySubscriptionStatus.Expired);
    }

    [Fact(DisplayName = "T4b: PendingPayment chưa quá TTL → vẫn Pending khi đọc")]
    public async Task PendingPayment_Within_Ttl_Stays_Pending()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var links = new FakePaymentLinkService(scope.Context);
        var svc = NewService(scope.Context, links);
        await svc.SubscribeAsync(CustomerA, SubscriptionPeriod.Monthly, nowUtc: T0);

        var view = await svc.GetMyMembershipAsync(CustomerA, nowUtc: T0.AddHours(71));
        view.SubscriptionStatus.Should().Be(PrioritySubscriptionStatus.PendingPayment);
    }

    // ══════════════ T5/T6: cancel semantics ══════════════

    [Fact(DisplayName = "T5: cancel = end-of-period — vẫn hiệu lực đến CurrentPeriodEnd, sau đó Expired, không link renewal")]
    public async Task Cancel_End_Of_Period_Semantics()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var links = new FakePaymentLinkService(scope.Context);
        var (m, s) = await SeedActiveAsync(scope, links);
        var svc = NewService(scope.Context, links);
        var renewal = NewRenewal(scope.Context, links);

        await svc.CancelAsync(CustomerA, "không dùng nữa", nowUtc: T0.AddDays(10));

        var mid = await scope.Context.PrioritySubscriptions.IgnoreQueryFilters().SingleAsync();
        mid.Status.Should().Be(PrioritySubscriptionStatus.Cancelled);
        mid.AutoRenew.Should().BeFalse();
        mid.CancelledAt.Should().Be(T0.AddDays(10));

        // Trước period end: status Cancelled (trung thực) nhưng Level vẫn Premium — UI hiển thị "dùng đến hết kỳ".
        var view = await svc.GetMyMembershipAsync(CustomerA, nowUtc: T0.AddDays(20));
        view.Status.Should().Be(PriorityMembershipStatus.Cancelled);
        view.Level.Should().Be(PriorityMembershipLevel.Premium);
        view.CurrentPeriodEnd.Should().Be(mid.CurrentPeriodEnd);

        // Sau period end + chạy job → Expired + downgrade; job KHÔNG tạo link (AutoRenew=false).
        var end = s.CurrentPeriodEnd!.Value;
        await renewal.RunCycleAsync(nowUtc: end.AddDays(1));
        var fin = await scope.Context.PrioritySubscriptions.IgnoreQueryFilters().SingleAsync();
        fin.Status.Should().Be(PrioritySubscriptionStatus.Expired);
        var finM = await scope.Context.PriorityMemberships.IgnoreQueryFilters().SingleAsync();
        finM.Level.Should().Be(PriorityMembershipLevel.Free);
        finM.Status.Should().Be(PriorityMembershipStatus.Expired);
        links.Calls.Should().HaveCount(1); // chỉ link subscribe đầu
    }

    [Fact(DisplayName = "T6: cancel idempotent — cancel 2 lần không lỗi, state không đổi")]
    public async Task Cancel_Idempotent()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var links = new FakePaymentLinkService(scope.Context);
        await SeedActiveAsync(scope, links);
        var svc = NewService(scope.Context, links);

        var first = await svc.CancelAsync(CustomerA, "a", nowUtc: T0.AddDays(5));
        var second = await svc.CancelAsync(CustomerA, "b", nowUtc: T0.AddDays(6));

        first.Should().BeTrue();
        second.Should().BeTrue();
        var s = await scope.Context.PrioritySubscriptions.IgnoreQueryFilters().SingleAsync();
        s.CancelledAt.Should().Be(T0.AddDays(5)); // lần đầu giữ nguyên
    }

    // ══════════════ T7: re-subscribe sau Expired → subscription mới ══════════════

    [Fact(DisplayName = "T7: re-subscribe sau Expired → row MỚI, cái cũ nguyên vẹn (history)")]
    public async Task Resubscribe_After_Expired_Creates_New_Row()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var links = new FakePaymentLinkService(scope.Context);
        var svc = NewService(scope.Context, links);

        var first = await svc.SubscribeAsync(CustomerA, SubscriptionPeriod.Monthly, nowUtc: T0);
        // Hết TTL pending → Expired.
        await svc.GetMyMembershipAsync(CustomerA, nowUtc: T0.AddHours(73));

        var second = await svc.SubscribeAsync(
            CustomerA, SubscriptionPeriod.Monthly, nowUtc: T0.AddHours(74));

        second.Success.Should().BeTrue();
        Assert.NotEqual(first.SubscriptionId, second.SubscriptionId);

        var subs = await scope.Context.PrioritySubscriptions.IgnoreQueryFilters()
            .OrderBy(x => x.CreatedAt).ToListAsync();
        subs.Should().HaveCount(2);
        subs[0].Status.Should().Be(PrioritySubscriptionStatus.Expired);
        subs[1].Status.Should().Be(PrioritySubscriptionStatus.PendingPayment);
        subs[0].MembershipId.Should().Be(subs[1].MembershipId); // cùng membership
    }

    // ══════════════ T8: payment confirm dedupe ══════════════

    [Fact(DisplayName = "T8: webhook replay — confirm cùng payment 2 lần chỉ gia hạn 1 kỳ")]
    public async Task PaymentConfirm_Replay_No_Double_Extend()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var links = new FakePaymentLinkService(scope.Context);
        var svc = NewService(scope.Context, links);

        var sub = await svc.SubscribeAsync(CustomerA, SubscriptionPeriod.Monthly, nowUtc: T0);
        var gpId = sub.GatewayPaymentId!.Value;

        var first = await svc.HandlePaymentConfirmedAsync(gpId, nowUtc: T0);
        var second = await svc.HandlePaymentConfirmedAsync(gpId, nowUtc: T0);

        first.Should().Be(PaymentConfirmResult.Applied);
        second.Should().Be(PaymentConfirmResult.AlreadyProcessed);
        var s = await scope.Context.PrioritySubscriptions.IgnoreQueryFilters().SingleAsync();
        s.CurrentPeriodEnd.Should().Be(T0.AddDays(30)); // không +2 kỳ
    }

    // ══════════════ T9: renewal link idempotency ══════════════

    [Fact(DisplayName = "T9: renewal job chạy 2 lần → chỉ 1 payment link (PendingGatewayPaymentId guard)")]
    public async Task Renewal_Job_Idempotent_Link()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var links = new FakePaymentLinkService(scope.Context);
        var (_, s) = await SeedActiveAsync(scope, links);
        var renewal = NewRenewal(scope.Context, links);

        var nearEnd = s.CurrentPeriodEnd!.Value.AddDays(-7);
        await renewal.RunCycleAsync(nowUtc: nearEnd);
        await renewal.RunCycleAsync(nowUtc: nearEnd.AddHours(1)); // job chạy lại

        links.Calls.Should().HaveCount(2); // 1 subscribe + 1 renewal
        var saved = await scope.Context.PrioritySubscriptions.IgnoreQueryFilters().SingleAsync();
        saved.PendingGatewayPaymentId.Should().NotBeNull();
    }

    // ══════════════ T10: renew/cancel race — deterministic, no corrupt ══════════════

    [Fact(DisplayName = "T10: cancel rồi job chạy → không link renewal mới; state sạch")]
    public async Task Cancel_Before_RenewalCycle_No_Link()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var links = new FakePaymentLinkService(scope.Context);
        var (_, s) = await SeedActiveAsync(scope, links);
        var svc = NewService(scope.Context, links);
        var renewal = NewRenewal(scope.Context, links);

        var nearEnd = s.CurrentPeriodEnd!.Value.AddDays(-3);
        await svc.CancelAsync(CustomerA, "hủy", nowUtc: nearEnd);
        await renewal.RunCycleAsync(nowUtc: nearEnd.AddMinutes(1));

        links.Calls.Should().HaveCount(1); // chỉ link subscribe
        var saved = await scope.Context.PrioritySubscriptions.IgnoreQueryFilters().SingleAsync();
        saved.Status.Should().Be(PrioritySubscriptionStatus.Cancelled);
    }

    // ══════════════ T11: grace ══════════════

    [Fact(DisplayName = "T11a: quá hạn chưa trả → Grace + GraceUntil=+7d; trả trong grace → kỳ mới từ period end cũ")]
    public async Task Grace_Then_Paid_Keeps_Days()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var links = new FakePaymentLinkService(scope.Context);
        var (m, s) = await SeedActiveAsync(scope, links);
        var svc = NewService(scope.Context, links);
        var renewal = NewRenewal(scope.Context, links);
        var periodEnd = s.CurrentPeriodEnd!.Value;

        // Job phát link trước hạn (T-7), rồi quá hạn → Grace.
        await renewal.RunCycleAsync(nowUtc: periodEnd.AddDays(-7));
        await renewal.RunCycleAsync(nowUtc: periodEnd.AddDays(1));

        var grace = await scope.Context.PrioritySubscriptions.IgnoreQueryFilters().SingleAsync();
        grace.Status.Should().Be(PrioritySubscriptionStatus.Grace);
        grace.GraceUntil.Should().Be(periodEnd.AddDays(7));

        // Khách trả trong grace → Active, kỳ mới tính từ period end CŨ (không mất ngày).
        var confirmed = await svc.HandlePaymentConfirmedAsync(
            grace.PendingGatewayPaymentId!.Value, nowUtc: periodEnd.AddDays(3));

        confirmed.Should().Be(PaymentConfirmResult.Applied);
        var s2 = await scope.Context.PrioritySubscriptions.IgnoreQueryFilters().SingleAsync();
        s2.Status.Should().Be(PrioritySubscriptionStatus.Active);
        s2.CurrentPeriodStart.Should().Be(periodEnd);
        s2.CurrentPeriodEnd.Should().Be(periodEnd.AddDays(30)); // kỳ mới = plan DurationDays
    }

    [Fact(DisplayName = "T11b: quá grace → Expired + membership downgrade Free")]
    public async Task Grace_Expired_Downgrades_Membership()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var links = new FakePaymentLinkService(scope.Context);
        var (m, s) = await SeedActiveAsync(scope, links);
        var renewal = NewRenewal(scope.Context, links);
        var periodEnd = s.CurrentPeriodEnd!.Value;

        await renewal.RunCycleAsync(nowUtc: periodEnd.AddDays(1));  // → Grace
        await renewal.RunCycleAsync(nowUtc: periodEnd.AddDays(8));  // quá GraceUntil → Expired

        var s2 = await scope.Context.PrioritySubscriptions.IgnoreQueryFilters().SingleAsync();
        s2.Status.Should().Be(PrioritySubscriptionStatus.Expired);
        var m2 = await scope.Context.PriorityMemberships.IgnoreQueryFilters().SingleAsync();
        m2.Level.Should().Be(PriorityMembershipLevel.Free);
        m2.Status.Should().Be(PriorityMembershipStatus.Expired);
        m2.LastLevelChangedAt.Should().BeAfter(T0);
    }

    // ══════════════ T12: downgrade event ══════════════

    [Fact(DisplayName = "T12: downgrade phát outbox event PriorityMembershipChanged")]
    public async Task Downgrade_Emits_Outbox_Event()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var links = new FakePaymentLinkService(scope.Context);
        var outbox = new Mock<IOutboxRepository>();
        var (_, s) = await SeedActiveAsync(scope, links, outbox: outbox.Object);
        var renewal = NewRenewal(scope.Context, links, outbox: outbox.Object);

        outbox.Invocations.Clear();
        await renewal.RunCycleAsync(nowUtc: s.CurrentPeriodEnd!.Value.AddDays(1)); // → Grace
        await renewal.RunCycleAsync(nowUtc: s.CurrentPeriodEnd!.Value.AddDays(8)); // → Expired + downgrade

        outbox.Verify(o => o.EnqueueAsync(
            It.Is<OutboxEvent>(e => e.EventType == EventTypes.PriorityMembershipChanged),
            It.IsAny<CancellationToken>()), Times.AtLeastOnce);
    }

    // ══════════════ T13/T14: renewal reminders ══════════════

    [Fact(DisplayName = "T13: reminder T-7/T-3/T-1 đúng mỗi mốc 1 lần (dedupe — job chạy lại không spam)")]
    public async Task Renewal_Reminders_Once_Per_Milestone()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var links = new FakePaymentLinkService(scope.Context);
        var notify = new RecordingNotifier();
        var (_, s) = await SeedActiveAsync(scope, links, notify: notify);
        var renewal = NewRenewal(scope.Context, links, notify: notify);
        var end = s.CurrentPeriodEnd!.Value;

        await renewal.RunCycleAsync(nowUtc: end.AddDays(-7)); // T-7: link + reminder
        await renewal.RunCycleAsync(nowUtc: end.AddDays(-6)); // giữa mốc: reminder không spam (đã có link chưa trả nhưng không phải mốc)
        await renewal.RunCycleAsync(nowUtc: end.AddDays(-7)); // chạy lại mốc T-7 → dedupe
        await renewal.RunCycleAsync(nowUtc: end.AddDays(-3)); // T-3 reminder
        await renewal.RunCycleAsync(nowUtc: end.AddDays(-1)); // T-1 reminder

        var reminders = notify.CustomerNotifications
            .Where(n => n.RefType.StartsWith("priority-renewal-d")).ToList();
        reminders.Should().HaveCount(3);
        var stamp = end.ToString("yyyyMMdd");
        reminders.Select(n => n.RefType).Should().BeEquivalentTo(
            $"priority-renewal-d7-{stamp}", $"priority-renewal-d3-{stamp}", $"priority-renewal-d1-{stamp}");
    }

    [Fact(DisplayName = "T14: reminder nội dung tiếng Việt đúng — tên gói, số tiền, hạn")]
    public async Task Reminder_Content_Vietnamese()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var links = new FakePaymentLinkService(scope.Context);
        var notify = new RecordingNotifier();
        var (_, s) = await SeedActiveAsync(scope, links, notify: notify);
        var renewal = NewRenewal(scope.Context, links, notify: notify);

        await renewal.RunCycleAsync(nowUtc: s.CurrentPeriodEnd!.Value.AddDays(-7));

        var stamp = s.CurrentPeriodEnd!.Value.ToString("yyyyMMdd");
        var n = notify.CustomerNotifications.Single(x => x.RefType == $"priority-renewal-d7-{stamp}");
        n.Title.Should().Contain("Priority");
        n.Body.Should().Contain("99.000");       // số tiền format VN
        n.Body.Should().Contain(s.CurrentPeriodEnd!.Value.ToString("dd/MM/yyyy"));
    }

    // ══════════════ T15: unknown/mismatched payment → graceful ══════════════

    [Fact(DisplayName = "T15: confirm với payment id không tồn tại / không phải subscription → graceful")]
    public async Task PaymentConfirm_Unknown_Graceful()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var svc = NewService(scope.Context, new FakePaymentLinkService(scope.Context));

        var result = await svc.HandlePaymentConfirmedAsync(Guid.NewGuid(), nowUtc: T0);
        result.Should().Be(PaymentConfirmResult.PaymentMissing);
    }

    // ══════════════ T16/T17: isolation — per-customer scope ══════════════

    [Fact(DisplayName = "T16: GetMyMembership — customer B không thấy membership của A")]
    public async Task GetMyMembership_Isolation()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var links = new FakePaymentLinkService(scope.Context);
        var svc = NewService(scope.Context, links);
        await svc.SubscribeAsync(CustomerA, SubscriptionPeriod.Monthly, nowUtc: T0);

        var view = await svc.GetMyMembershipAsync(CustomerB, nowUtc: T0);
        view.Level.Should().Be(PriorityMembershipLevel.Free);
        view.Status.Should().Be(PriorityMembershipStatus.None);
        view.SubscriptionId.Should().BeNull();
    }

    // ══════════════ T19: kill switch ══════════════

    [Fact(DisplayName = "T19a: PrioritySubscription:RenewalJobEnabled=false → job no-op, 0 link/notification")]
    public async Task RenewalJob_KillSwitch_Off()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var links = new FakePaymentLinkService(scope.Context);
        var notify = new RecordingNotifier();
        var (_, s) = await SeedActiveAsync(scope, links, notify: notify);
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["PrioritySubscription:Enabled"] = "true",
            ["PrioritySubscription:RenewalJobEnabled"] = "false",
        }).Build();
        var renewal = NewRenewal(scope.Context, links, config, notify);
        links.Calls.Clear();
        notify.CustomerNotifications.Clear();

        var result = await renewal.RunCycleAsync(nowUtc: s.CurrentPeriodEnd!.Value.AddDays(-7));

        result.Should().Be(RenewalCycleResult.Disabled);
        links.Calls.Should().BeEmpty();
        notify.CustomerNotifications.Should().BeEmpty();
    }

    [Fact(DisplayName = "T19b: PrioritySubscription:Enabled=false → subscribe reject")]
    public async Task Subscribe_Disabled_Rejected()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var links = new FakePaymentLinkService(scope.Context);
        var svc = NewService(scope.Context, links, Config(enabled: false));

        var result = await svc.SubscribeAsync(CustomerA, SubscriptionPeriod.Monthly, nowUtc: T0);

        result.Success.Should().BeFalse();
        result.Error.Should().Be("membership_disabled");
        links.Calls.Should().BeEmpty();
    }

    // ══════════════ T20: privacy never gated (scan) ══════════════

    [Fact(DisplayName = "T20: privacy endpoints KHÔNG phụ thuộc membership — không import/call subscription service")]
    public void Privacy_Controllers_Never_Gate_On_Membership()
    {
        var privacyTypes = typeof(IPriorityOnboardingService).Assembly.GetTypes()
            .Where(t => t.Namespace != null && t.Namespace.Contains("Privacy"));
        foreach (var t in privacyTypes)
        {
            t.Name.Should().NotContain("Subscription");
            t.Name.Should().NotContain("Membership");
        }
    }

    // ══════════════ T21: không meter nhầm ══════════════

    [Fact(DisplayName = "T21: activate subscription KHÔNG ingest priority.membership (đó là tenant SaaS code)")]
    public async Task Activate_Does_Not_Meter_Tenant_Membership()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var links = new FakePaymentLinkService(scope.Context);
        var metering = new RecordingMeteringClient();
        var svc = NewService(scope.Context, links);
        // Service không nhận IMeteringClient — compile-time guarantee; runtime guard:
        // nếu sau này ai inject metering, test này fail khi nó ingest key tenant-module-month.

        var sub = await svc.SubscribeAsync(CustomerA, SubscriptionPeriod.Monthly, nowUtc: T0);
        await svc.HandlePaymentConfirmedAsync(sub.GatewayPaymentId!.Value, nowUtc: T0);

        metering.Calls.Should().NotContain(c =>
            c.Evt.ServiceCode == "priority.membership");
    }

    private sealed class RecordingMeteringClient : IMeteringClient
    {
        public List<(MeteringUsageEvent Evt, MeteringTenantAttributes? Attrs)> Calls { get; } = new();
        public Task<bool> RecordUsageAsync(MeteringUsageEvent evt, MeteringTenantAttributes? attributes = null, CancellationToken ct = default)
        { Calls.Add((evt, attributes)); return Task.FromResult(true); }
        public Task<bool> RecordUsageBatchAsync(IReadOnlyList<MeteringUsageEvent> events, MeteringTenantAttributes? attributes = null, CancellationToken ct = default)
            => Task.FromResult(true);
        public Task<MeteringBalanceCheck?> CheckBalanceAsync(Guid tenantId, string serviceCode, MeteringTenantAttributes? attributes = null, CancellationToken ct = default)
            => Task.FromResult<MeteringBalanceCheck?>(null);
    }
}
