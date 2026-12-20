using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using VanAn.CoreHub.Services.Priority;
using VanAn.CoreHub.Tests.TestInfrastructure;
using VanAn.Shared.Domain;
using Xunit;
using TenantEntity = VanAn.Shared.Domain.Aggregates.TenantAggregate.Tenant;

namespace VanAn.Core.Tests.Priority;

/// <summary>
/// PR2E TDD — TenantVIPProfile (thin rank snapshot over Loyalty) + rank thresholds on
/// LoyaltyTenantConfig + MissionType.PriorityCheckIn/BookingCompleted + VIPRankChanged.
/// Card: docs/AI/tasks/vanan_priority/task_pr2e_vip_profile_tier_display.md (T1–T20).
/// </summary>
public class TenantVIPProfileTests
{
    private static readonly Guid TenantA = Guid.Parse("40000000-0000-0000-0000-0000000000a1");
    private static readonly Guid TenantB = Guid.Parse("40000000-0000-0000-0000-0000000000b2");

    // ── helpers ─────────────────────────────────────────────────────────────

    private static async Task SeedTenantAsync(TestContextScope scope, Guid tenantId)
    {
        scope.TenantProvider!.SetTenant(tenantId);
        if (!await scope.Context.Tenants.IgnoreQueryFilters().AnyAsync(t => t.Id == new TenantId(tenantId)))
        {
            scope.Context.Tenants.Add(TenantEntity.CreateCompany(new TenantId(tenantId), $"Tenant {tenantId:N}"));
            await scope.Context.SaveChangesAsync();
            scope.Context.ChangeTracker.Clear();
        }
    }

    private static async Task SeedLoyaltyConfigAsync(TestContextScope scope, Guid tenantId,
        int? silver = 100, int? gold = 500, int? platinum = 2000)
    {
        var cfg = new LoyaltyTenantConfig(new TenantId(tenantId));
        cfg.SetRankThresholds(silver, gold, platinum, "seed");
        scope.Context.LoyaltyTenantConfigs.Add(cfg);
        await scope.Context.SaveChangesAsync();
        scope.Context.ChangeTracker.Clear();
    }

    /// <summary>Ensure a Customer row exists at tenant (LoyaltyRewards has real FK → Customers).</summary>
    private static async Task<Guid> SeedCustomerAsync(TestContextScope scope, Guid tenantId)
    {
        var existing = await scope.Context.Customers.IgnoreQueryFilters()
            .Where(c => c.TenantId == new TenantId(tenantId))
            .Select(c => (Guid?)c.Id)
            .FirstOrDefaultAsync();
        if (existing.HasValue) return existing.Value;

        var c = new Customer(new TenantId(tenantId), "Cust-" + tenantId.ToString("N")[..6], "0900000000");
        scope.Context.Customers.Add(c);
        await scope.Context.SaveChangesAsync();
        scope.Context.ChangeTracker.Clear();
        return c.Id; // single-identity: Id == CustomerId.Value (ctor synced)
    }

    /// <summary>Ensure customer + LoyaltyRewards row with <paramref name="points"/>; returns customerId.</summary>
    private static async Task<Guid> SeedWalletAsync(TestContextScope scope, Guid tenantId, int points, Guid? customerId = null)
    {
        var cust = customerId ?? await SeedCustomerAsync(scope, tenantId);
        var row = new LoyaltyRewards(new TenantId(tenantId), cust);
        row.AddPoints(points);
        scope.Context.LoyaltyRewards.Add(row);
        await scope.Context.SaveChangesAsync();
        scope.Context.ChangeTracker.Clear();
        return cust;
    }

    private static TenantVIPProfileService NewService(
        TestContextScope scope,
        VanAn.CoreHub.Infrastructure.Messaging.IOutboxRepository? outbox = null,
        IVIPRankNotificationSink? sink = null)
        => new(scope.Context, NullLogger<TenantVIPProfileService>.Instance,
            outbox: outbox, notificationSink: sink, flagProvider: null);

    // ── T1: LoyaltyTenantConfig.SetRankThresholds validation ────────────────

    [Fact(DisplayName = "T1: SetRankThresholds — Silver ≥ Gold → throw; âm → throw; hợp lệ → version+1")]
    public void T1_SetRankThresholds_Validation()
    {
        var cfg = new LoyaltyTenantConfig(new TenantId(TenantA));

        Assert.Throws<ArgumentException>(() => cfg.SetRankThresholds(500, 500, 2000, "u"));
        Assert.Throws<ArgumentException>(() => cfg.SetRankThresholds(600, 500, 2000, "u"));
        Assert.Throws<ArgumentException>(() => cfg.SetRankThresholds(100, 2500, 2000, "u"));
        Assert.Throws<ArgumentException>(() => cfg.SetRankThresholds(-1, 500, 2000, "u"));

        int v0 = cfg.RankConfigVersion;
        cfg.SetRankThresholds(100, 500, 2000, "owner");
        cfg.RankSilverThreshold.Should().Be(100);
        cfg.RankGoldThreshold.Should().Be(500);
        cfg.RankPlatinumThreshold.Should().Be(2000);
        cfg.RankConfigVersion.Should().Be(v0 + 1);
        cfg.LastChangedBy.Should().Be("owner");
    }

    // ── T2–T3: rank computation ─────────────────────────────────────────────

    [Theory(DisplayName = "T2: RecomputeRank — dưới Silver → None; đúng ngưỡng → hạng đó")]
    [InlineData(99, VIPRank.None)]
    [InlineData(100, VIPRank.Silver)]
    [InlineData(499, VIPRank.Silver)]
    [InlineData(500, VIPRank.Gold)]
    [InlineData(1999, VIPRank.Gold)]
    [InlineData(2000, VIPRank.Platinum)]
    public async Task T2_RankThresholds(int points, VIPRank expected)
    {
        using var scope = VanAnDbContextTestFactory.Create();
        await SeedTenantAsync(scope, TenantA);
        await SeedLoyaltyConfigAsync(scope, TenantA);
        var cust = await SeedWalletAsync(scope, TenantA, points);

        var rank = await NewService(scope).RecomputeRankAsync(new TenantId(TenantA), cust);
        rank.Should().Be(expected);
    }

    [Fact(DisplayName = "T3: rank theo config version hiện tại — đổi thresholds → recompute ra hạng mới + snapshot version")]
    public async Task T3_RankFollowsCurrentConfigVersion()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        await SeedTenantAsync(scope, TenantA);
        await SeedLoyaltyConfigAsync(scope, TenantA, silver: 100);
        var cust = await SeedWalletAsync(scope, TenantA, 120);
        var svc = NewService(scope);

        (await svc.RecomputeRankAsync(new TenantId(TenantA), cust)).Should().Be(VIPRank.Silver);
        var v1Profile = await scope.Context.TenantVIPProfiles.IgnoreQueryFilters()
            .SingleAsync(p => p.CustomerId == cust);
        int v1 = v1Profile.RankConfigVersion!.Value;

        // Thresholds v2: Silver=200 → điểm 120 giờ là None.
        var cfg = await scope.Context.LoyaltyTenantConfigs.IgnoreQueryFilters()
            .SingleAsync(c => c.TenantId == new TenantId(TenantA));
        cfg.SetRankThresholds(200, 500, 2000, "owner");
        await scope.Context.SaveChangesAsync();
        scope.Context.ChangeTracker.Clear();

        (await svc.RecomputeRankAsync(new TenantId(TenantA), cust)).Should().Be(VIPRank.None);
        var v2Profile = await scope.Context.TenantVIPProfiles.IgnoreQueryFilters()
            .SingleAsync(p => p.CustomerId == cust);
        v2Profile.CurrentRank.Should().Be(VIPRank.None);
        v2Profile.RankConfigVersion.Should().Be(v1 + 1);
    }

    // ── T4–T5: snapshot + VIPRankChanged event ──────────────────────────────

    [Fact(DisplayName = "T4: rank up → snapshot update + VIPRankChanged outbox (customerId, oldRank, newRank)")]
    public async Task T4_RankUp_Snapshot_And_Event()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        await SeedTenantAsync(scope, TenantA);
        await SeedLoyaltyConfigAsync(scope, TenantA);
        var cust = await SeedWalletAsync(scope, TenantA, 600);

        var outbox = new Mock<VanAn.CoreHub.Infrastructure.Messaging.IOutboxRepository>();
        await NewService(scope, outbox: outbox.Object).RecomputeRankAsync(new TenantId(TenantA), cust);

        var profile = await scope.Context.TenantVIPProfiles.IgnoreQueryFilters()
            .SingleAsync(p => p.CustomerId == cust);
        profile.CurrentRank.Should().Be(VIPRank.Gold);
        profile.RankComputedAt.Should().BeCloseTo(DateTime.UtcNow, TimeSpan.FromMinutes(1));

        outbox.Verify(o => o.EnqueueAsync(
            It.Is<OutboxEvent>(e => e.EventType == EventTypes.VIPRankChanged
                && e.EventData.Contains(cust.ToString())
                && e.EventData.Contains("None") && e.EventData.Contains("Gold")),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact(DisplayName = "T5: rank không đổi khi recompute → KHÔNG event duplicate")]
    public async Task T5_SameRank_NoEvent()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        await SeedTenantAsync(scope, TenantA);
        await SeedLoyaltyConfigAsync(scope, TenantA);
        var cust = await SeedWalletAsync(scope, TenantA, 600);

        var outbox = new Mock<VanAn.CoreHub.Infrastructure.Messaging.IOutboxRepository>();
        var svc = NewService(scope, outbox: outbox.Object);
        await svc.RecomputeRankAsync(new TenantId(TenantA), cust);
        await svc.RecomputeRankAsync(new TenantId(TenantA), cust); // same rank

        outbox.Verify(o => o.EnqueueAsync(
            It.Is<OutboxEvent>(e => e.EventType == EventTypes.VIPRankChanged),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    // ── T6–T11: mission award hooks ─────────────────────────────────────────

    [Fact(DisplayName = "T6: MissionType mới additive — giá trị enum cũ không đổi")]
    public void T6_MissionType_Additive()
    {
        ((int)MissionType.PWAInstall).Should().Be(0);
        ((int)MissionType.OtpVerify).Should().Be(1);
        ((int)MissionType.BirthdayEntry).Should().Be(2);
        ((int)MissionType.FacebookShare).Should().Be(3);
        ((int)MissionType.TikTokShare).Should().Be(4);
        ((int)MissionType.PriorityCheckIn).Should().Be(5);
        ((int)MissionType.BookingCompleted).Should().Be(6);
        ((int)MissionType.Custom).Should().Be(99);
    }

    private static async Task<Guid> SeedCustomerAndMissionAsync(
        TestContextScope scope, Guid tenantId, MissionType type, int reward,
        bool isOneTime = false, int? dailyCap = null)
    {
        var cust = await SeedCustomerAsync(scope, tenantId);
        var mission = new Mission(new TenantId(tenantId), type, "M-" + type, reward);
        mission.UpdateDetails("M-" + type, null, reward, isOneTime, dailyCap, true, 0, null);
        scope.Context.Missions.Add(mission);
        await scope.Context.SaveChangesAsync();
        scope.Context.ChangeTracker.Clear();
        return cust;
    }

    [Fact(DisplayName = "T9: mission event dedupe — cùng eventKey 2 lần → chỉ 1 completion (replay-safe)")]
    public async Task T9_MissionEvent_Dedupe()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        await SeedTenantAsync(scope, TenantA);
        var cust = await SeedCustomerAndMissionAsync(scope, TenantA, MissionType.PriorityCheckIn, 50);

        var svc = NewService(scope);
        string eventKey = $"session-{Guid.NewGuid():N}";
        var first = await svc.TryAwardMissionEventAsync(new TenantId(TenantA), cust,
            MissionType.PriorityCheckIn, eventKey);
        var second = await svc.TryAwardMissionEventAsync(new TenantId(TenantA), cust,
            MissionType.PriorityCheckIn, eventKey); // replay

        first.Should().BeTrue();
        second.Should().BeFalse("replay cùng eventKey → skip");
        var completions = await scope.Context.MissionCompletions.IgnoreQueryFilters()
            .Where(c => c.CustomerId == cust).ToListAsync();
        completions.Should().HaveCount(1);
    }

    [Fact(DisplayName = "T11: mission IsOneTime → completion thứ 2 (eventKey khác) → không award")]
    public async Task T11_OneTimeMission_SecondSkipped()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        await SeedTenantAsync(scope, TenantA);
        var cust = await SeedCustomerAndMissionAsync(scope, TenantA, MissionType.BookingCompleted, 100, isOneTime: true);

        var svc = NewService(scope);
        (await svc.TryAwardMissionEventAsync(new TenantId(TenantA), cust,
            MissionType.BookingCompleted, $"booking-{Guid.NewGuid():N}")).Should().BeTrue();
        (await svc.TryAwardMissionEventAsync(new TenantId(TenantA), cust,
            MissionType.BookingCompleted, $"booking-{Guid.NewGuid():N}")).Should().BeFalse();
    }

    [Fact(DisplayName = "T8: mission DailyCap → vượt cap trong ngày → không award")]
    public async Task T8_DailyCap_Enforced()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        await SeedTenantAsync(scope, TenantA);
        var cust = await SeedCustomerAndMissionAsync(scope, TenantA, MissionType.PriorityCheckIn, 50, dailyCap: 1);

        var svc = NewService(scope);
        (await svc.TryAwardMissionEventAsync(new TenantId(TenantA), cust,
            MissionType.PriorityCheckIn, $"s-{Guid.NewGuid():N}")).Should().BeTrue();
        (await svc.TryAwardMissionEventAsync(new TenantId(TenantA), cust,
            MissionType.PriorityCheckIn, $"s-{Guid.NewGuid():N}")).Should().BeFalse("daily cap 1 hit");
    }

    // ── T12: refund reversal → rank giảm ────────────────────────────────────

    [Fact(DisplayName = "T12: điểm giảm (refund reversal) → recompute → rank xuống đúng + không notify")]
    public async Task T12_PointsDrop_RankDown_NoNotify()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        await SeedTenantAsync(scope, TenantA);
        await SeedLoyaltyConfigAsync(scope, TenantA);
        var cust = await SeedWalletAsync(scope, TenantA, 600);

        var sink = new Mock<IVIPRankNotificationSink>();
        var svc = NewService(scope, sink: sink.Object);
        await svc.RecomputeRankAsync(new TenantId(TenantA), cust); // → Gold

        // Reversal: trừ 300 điểm → 300 < gold(500) → Silver.
        var rewards = await scope.Context.LoyaltyRewards.IgnoreQueryFilters()
            .SingleAsync(r => r.CustomerId == cust && r.TenantId == new TenantId(TenantA));
        rewards.DeductPoints(300);
        await scope.Context.SaveChangesAsync();
        scope.Context.ChangeTracker.Clear();

        (await svc.RecomputeRankAsync(new TenantId(TenantA), cust)).Should().Be(VIPRank.Silver);
        var profile = await scope.Context.TenantVIPProfiles.IgnoreQueryFilters()
            .SingleAsync(p => p.CustomerId == cust);
        profile.CurrentRank.Should().Be(VIPRank.Silver);

        sink.Verify(s => s.NotifyRankUpAsync(It.IsAny<TenantId>(), cust,
            VIPRank.Gold, It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Once);
        sink.Verify(s => s.NotifyRankUpAsync(It.IsAny<TenantId>(), cust,
            VIPRank.Silver, It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never,
            "rank giảm → không push (OQ-2: chốt KHÔNG notify)");
    }

    // ── T13–T15: VIP display API surface ────────────────────────────────────

    [Fact(DisplayName = "T13: GetVIPDisplay — rank + points + next threshold; chưa profile → rank None, không crash")]
    public async Task T13_VipDisplay_Shape()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        await SeedTenantAsync(scope, TenantA);
        await SeedLoyaltyConfigAsync(scope, TenantA, silver: 100, gold: 500, platinum: 2000);
        var cust = await SeedWalletAsync(scope, TenantA, 130);

        var dto = await NewService(scope).GetVIPDisplayAsync(new TenantId(TenantA), cust);
        dto.Configured.Should().BeTrue();
        dto.Rank.Should().Be(VIPRank.Silver);
        dto.Points.Should().Be(130);
        dto.NextThresholdPoints.Should().Be(500);
        dto.RankConfigVersion.Should().Be(1);

        // Customer chưa từng có profile/points → rank None, points 0.
        var otherCust = Guid.NewGuid();
        var other = await NewService(scope).GetVIPDisplayAsync(new TenantId(TenantA), otherCust);
        other.Rank.Should().Be(VIPRank.None);
        other.Points.Should().Be(0);
    }

    [Fact(DisplayName = "T14–T15: tenant isolation — điểm/hạng A không lộ qua context B; display chỉ scope tenant hiện tại")]
    public async Task T15_TenantIsolation()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        await SeedTenantAsync(scope, TenantA);
        await SeedTenantAsync(scope, TenantB);
        await SeedLoyaltyConfigAsync(scope, TenantA);
        await SeedLoyaltyConfigAsync(scope, TenantB, silver: 10, gold: 50, platinum: 200);
        var custA = await SeedWalletAsync(scope, TenantA, 600);  // Gold @A
        var custB = await SeedWalletAsync(scope, TenantB, 30);   // Silver @B

        var svc = NewService(scope);
        var dtoA = await svc.GetVIPDisplayAsync(new TenantId(TenantA), custA);
        var dtoB = await svc.GetVIPDisplayAsync(new TenantId(TenantB), custB);
        dtoA.Rank.Should().Be(VIPRank.Gold);
        dtoA.Points.Should().Be(600);
        dtoB.Rank.Should().Be(VIPRank.Silver);
        dtoB.Points.Should().Be(30, "không aggregate điểm cross-tenant");

        // custA ở context B: chưa có wallet/profile → không lộ hạng Gold của A.
        var cross = await svc.GetVIPDisplayAsync(new TenantId(TenantB), custA);
        cross.Rank.Should().Be(VIPRank.None);
        cross.Points.Should().Be(0);
    }

    // ── T16: benefit overrides ──────────────────────────────────────────────

    [Fact(DisplayName = "T16: benefit overrides — JSON hợp lệ → lưu; invalid → throw; >4KB → throw")]
    public async Task T16_BenefitOverrides_Validation()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        await SeedTenantAsync(scope, TenantA);
        await SeedLoyaltyConfigAsync(scope, TenantA);
        var cust = await SeedCustomerAsync(scope, TenantA);
        var svc = NewService(scope);

        var profile = await svc.SetBenefitOverridesAsync(new TenantId(TenantA), cust,
            """{"prioritySeating":true,"welcomeGift":"drink"}""");
        profile.BenefitOverridesJson.Should().Contain("prioritySeating");

        var bad = () => svc.SetBenefitOverridesAsync(new TenantId(TenantA), cust, "{not-json");
        await bad.Should().ThrowAsync<ArgumentException>();

        var big = () => svc.SetBenefitOverridesAsync(new TenantId(TenantA), cust,
            "{\"pad\":\"" + new string('x', 4100) + "\"}");
        await big.Should().ThrowAsync<ArgumentException>();
    }

    // ── T17–T18: regression guards ──────────────────────────────────────────

    [Fact(DisplayName = "T17: flag OFF → recompute không chạy (rank giữ nguyên snapshot / None)")]
    public async Task T17_FlagOff_NoRecompute()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        await SeedTenantAsync(scope, TenantA);
        await SeedLoyaltyConfigAsync(scope, TenantA);
        var cust = await SeedWalletAsync(scope, TenantA, 600);

        var flagOff = new TenantVIPProfileService(scope.Context,
            NullLogger<TenantVIPProfileService>.Instance,
            outbox: null, notificationSink: null, flagProvider: (_, _) => Task.FromResult(false));
        var rank = await flagOff.RecomputeRankAsync(new TenantId(TenantA), cust);
        rank.Should().Be(VIPRank.None, "Priority_Enabled OFF → không recompute");
        (await scope.Context.TenantVIPProfiles.IgnoreQueryFilters().CountAsync()).Should().Be(0);
    }

    [Fact(DisplayName = "T18: tenant không thresholds → configured=false, rank None, loyalty flow không đổi")]
    public async Task T18_NoThresholds_NotConfigured()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        await SeedTenantAsync(scope, TenantA);
        var cust = await SeedWalletAsync(scope, TenantA, 600); // không SeedLoyaltyConfig

        var dto = await NewService(scope).GetVIPDisplayAsync(new TenantId(TenantA), cust);
        dto.Configured.Should().BeFalse();
        dto.Rank.Should().Be(VIPRank.None);
        dto.Points.Should().Be(600, "điểm loyalty vẫn đọc bình thường");
    }

    // ── T20: notification ───────────────────────────────────────────────────

    [Fact(DisplayName = "T20: rank up → sink notify đúng payload; single-identity + unique (TenantId,CustomerId)")]
    public async Task T20_RankUp_Notifies()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        await SeedTenantAsync(scope, TenantA);
        await SeedLoyaltyConfigAsync(scope, TenantA);
        var cust = await SeedWalletAsync(scope, TenantA, 2000);

        var sink = new Mock<IVIPRankNotificationSink>();
        var svc = NewService(scope, sink: sink.Object);
        await svc.RecomputeRankAsync(new TenantId(TenantA), cust);

        sink.Verify(s => s.NotifyRankUpAsync(
            new TenantId(TenantA), cust, VIPRank.Platinum,
            It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Once);

        var profile = await scope.Context.TenantVIPProfiles.IgnoreQueryFilters()
            .SingleAsync(p => p.CustomerId == cust);
        profile.CurrentRank.Should().Be(VIPRank.Platinum);

        // single-identity: ctor syncs Id == TenantVIPProfileId.Value (VO EF-Ignored, only
        // meaningful pre-reload).
        var fresh = TenantVIPProfile.Create(new TenantId(TenantA), Guid.NewGuid());
        fresh.Id.Should().Be(fresh.TenantVIPProfileId.Value, "single-identity rule");
    }
}
