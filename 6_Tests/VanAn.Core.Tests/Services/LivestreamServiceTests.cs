using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using VanAn.CoreHub.Services;
using VanAn.CoreHub.Tests.TestInfrastructure;
using VanAn.Shared.DTOs;
using VanAn.Shared.Services;
using Xunit;

namespace VanAn.Core.Tests.Services;

/// <summary>
/// LIVESTREAM (SRS_Livestream_HLS_BanHang_v1.0 — G1/G3): control-plane.
/// Test: flag-gate create, key mint (plaintext 1 lần, hash lưu DB), verify publish
/// (path+secret), liveness từ webhook, tenant isolation, rotate key, pin ≤5.
/// SQLite in-memory qua VanAnDbContextTestFactory; flag bật thật qua
/// ShopFeatureSettingsService.UpdateSettingsAsync (end-to-end, không mock).
/// </summary>
public class LivestreamServiceTests
{
    private static readonly Guid TenantA = Guid.Parse("00000000-0000-0000-0000-0000000000a1");
    private static readonly Guid TenantB = Guid.Parse("00000000-0000-0000-0000-0000000000b2");

    private static LivestreamService NewService(TestContextScope scope)
    {
        IShopFeatureSettingsService flags =
            new ShopFeatureSettingsService(scope.Context, NullLogger<ShopFeatureSettingsService>.Instance);
        return new LivestreamService(
            scope.Context, flags,
            Options.Create(new LivestreamOptions()),
            NullLogger<LivestreamService>.Instance);
    }

    private static async Task EnableFlagAsync(TestContextScope scope, Guid tenantId)
    {
        var flags = new ShopFeatureSettingsService(scope.Context, NullLogger<ShopFeatureSettingsService>.Instance);
        var dto = await flags.GetSettingsAsync(tenantId);
        dto.Livestream_Enabled = true;
        await flags.UpdateSettingsAsync(tenantId, dto);
    }

    private static string PathOf(Guid sessionId) => $"live/{sessionId}";

    // ── Create ───────────────────────────────────────────────────

    [Fact(DisplayName = "Create khi flag OFF → InvalidOperationException (FR-A1 + §7 flag-gate)")]
    public async Task Create_FlagOff_Throws()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var svc = NewService(scope);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => svc.CreateAsync(TenantA, "Trà sữa live"));
    }

    [Fact(DisplayName = "Create khi flag ON → session Draft + plaintext sk_ trả 1 lần")]
    public async Task Create_FlagOn_ReturnsDraftAndPlainKey()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        await EnableFlagAsync(scope, TenantA);
        var svc = NewService(scope);

        var (session, plainKey) = await svc.CreateAsync(TenantA, "Trà sữa live");

        Assert.Equal(0, session.Status); // Draft
        Assert.StartsWith("sk_", plainKey);
        Assert.NotEqual(plainKey, session.StreamKeyHash); // chỉ lưu hash
        Assert.Equal(64, session.StreamKeyHash.Length);   // SHA-256 hex
    }

    // ── VerifyPublish (MediaMTX externalAuthenticationURL) ───────

    [Fact(DisplayName = "VerifyPublish: path đúng + secret đúng → Allowed")]
    public async Task VerifyPublish_CorrectKey_Allowed()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        await EnableFlagAsync(scope, TenantA);
        var svc = NewService(scope);
        var (session, plainKey) = await svc.CreateAsync(TenantA, null);

        var (allowed, sessionId, _) = await svc.VerifyPublishAsync(
            PathOf(session.Id), $"secret={plainKey}");

        Assert.True(allowed);
        Assert.Equal(session.Id, sessionId);
    }

    [Fact(DisplayName = "VerifyPublish: secret sai → deny 'bad key'")]
    public async Task VerifyPublish_WrongKey_Denied()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        await EnableFlagAsync(scope, TenantA);
        var svc = NewService(scope);
        var (session, _) = await svc.CreateAsync(TenantA, null);

        var (allowed, _, reason) = await svc.VerifyPublishAsync(
            PathOf(session.Id), "secret=sk_wrongwrongwrong");

        Assert.False(allowed);
        Assert.Equal("bad key", reason);
    }

    [Fact(DisplayName = "VerifyPublish: path không tồn tại → deny")]
    public async Task VerifyPublish_UnknownPath_Denied()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var svc = NewService(scope);

        var (allowed, _, reason) = await svc.VerifyPublishAsync(
            PathOf(Guid.NewGuid()), "secret=sk_x");

        Assert.False(allowed);
        Assert.Equal("unknown path", reason);
    }

    // ── Liveness từ webhook (D4) ─────────────────────────────────

    [Fact(DisplayName = "OnPublish → Live; OnUnpublish → interrupt (vẫn Live, InterruptedAt set)")]
    public async Task Publish_Unpublish_Interrupts_NotEnds()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        await EnableFlagAsync(scope, TenantA);
        var svc = NewService(scope);
        var (session, _) = await svc.CreateAsync(TenantA, null);

        Assert.True(await svc.OnPublishAsync(PathOf(session.Id)));
        var live = await svc.GetPublicAsync(session.Id);
        Assert.Equal("live", live!.Status);
        Assert.Null(live.InterruptedAt);

        // D4-resume: unpublish = mất tín hiệu, KHÔNG phải kết thúc phiên.
        Assert.True(await svc.OnUnpublishAsync(PathOf(session.Id)));
        var interrupted = await svc.GetPublicAsync(session.Id);
        Assert.Equal("live", interrupted!.Status);
        Assert.NotNull(interrupted.InterruptedAt);
    }

    [Fact(DisplayName = "Interrupt → re-publish resume: InterruptedAt cleared, auth vẫn allow")]
    public async Task Interrupt_RePublish_Resumes()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        await EnableFlagAsync(scope, TenantA);
        var svc = NewService(scope);
        var (session, plainKey) = await svc.CreateAsync(TenantA, null);
        await svc.OnPublishAsync(PathOf(session.Id));
        await svc.OnUnpublishAsync(PathOf(session.Id));

        // Larix auto-reconnect: auth hook vẫn cho publish (chỉ deny khi Ended).
        var (allowed, _, _) = await svc.VerifyPublishAsync(PathOf(session.Id), $"secret={plainKey}");
        Assert.True(allowed);

        Assert.True(await svc.OnPublishAsync(PathOf(session.Id)));
        var resumed = await svc.GetPublicAsync(session.Id);
        Assert.Equal("live", resumed!.Status);
        Assert.Null(resumed.InterruptedAt); // resume xóa cờ interrupt
    }

    [Fact(DisplayName = "VerifyPublish trên session đã Ended → deny 'session ended'")]
    public async Task VerifyPublish_EndedSession_Denied()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        await EnableFlagAsync(scope, TenantA);
        var svc = NewService(scope);
        var (session, plainKey) = await svc.CreateAsync(TenantA, null);
        await svc.OnPublishAsync(PathOf(session.Id));
        await svc.EndAsync(TenantA, session.Id); // end thật chỉ qua seller/watchdog

        var (allowed, _, reason) = await svc.VerifyPublishAsync(
            PathOf(session.Id), $"secret={plainKey}");

        Assert.False(allowed);
        Assert.Equal("session ended", reason);
    }

    // ── Tenant isolation ─────────────────────────────────────────

    [Fact(DisplayName = "End session của tenant khác → false (không chạm)")]
    public async Task End_OtherTenant_NotOwned()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        await EnableFlagAsync(scope, TenantA);
        await EnableFlagAsync(scope, TenantB);
        var svc = NewService(scope);
        var (session, _) = await svc.CreateAsync(TenantA, null);

        Assert.False(await svc.EndAsync(TenantB, session.Id));
        var still = await svc.GetPublicAsync(session.Id);
        Assert.NotEqual("ended", still!.Status);
    }

    // ── Rotate key ───────────────────────────────────────────────

    [Fact(DisplayName = "RotateKey: key cũ deny, key mới allow")]
    public async Task RotateKey_InvalidatesOld()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        await EnableFlagAsync(scope, TenantA);
        var svc = NewService(scope);
        var (session, oldKey) = await svc.CreateAsync(TenantA, null);

        var newKey = await svc.RotateKeyAsync(TenantA, session.Id);
        Assert.NotNull(newKey);
        Assert.NotEqual(oldKey, newKey);

        Assert.False((await svc.VerifyPublishAsync(PathOf(session.Id), $"secret={oldKey}")).Allowed);
        Assert.True((await svc.VerifyPublishAsync(PathOf(session.Id), $"secret={newKey}")).Allowed);
    }

    // ── Pinned items ≤5 (FR-A5) ──────────────────────────────────

    [Fact(DisplayName = "Pin >5 món → ArgumentOutOfRangeException")]
    public async Task Pin_TooMany_Throws()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        await EnableFlagAsync(scope, TenantA);
        var svc = NewService(scope);
        var (session, _) = await svc.CreateAsync(TenantA, null);
        var items = Enumerable.Range(1, 6)
            .Select(i => new LivestreamPinnedItem(Guid.NewGuid(), $"Món {i}", 10000m * i))
            .ToList();

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
            () => svc.UpdatePinnedItemsAsync(TenantA, session.Id, items));
    }

    // ── PU4: live-only deal (SRS_PullUsers FR-PU4) ────────────────

    [Fact(DisplayName = "PU4-T1: pin liveOnly + livePrice < price → lưu snapshot đúng")]
    public async Task Pin_LiveOnly_Valid_Saves()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        await EnableFlagAsync(scope, TenantA);
        var svc = NewService(scope);
        var (session, _) = await svc.CreateAsync(TenantA, null);

        var pid = Guid.NewGuid();
        await svc.UpdatePinnedItemsAsync(TenantA, session.Id,
            [new LivestreamPinnedItem(pid, "Combo T5", 30000m, LiveOnly: true, LivePrice: 25000m)]);

        var check = await svc.CheckLiveOrderAsync(session.Id, [pid]);
        Assert.True(check.LiveOnlyPrices.ContainsKey(pid));
        Assert.Equal(25000m, check.LiveOnlyPrices[pid]);
    }

    [Fact(DisplayName = "PU4-T2: livePrice >= giá gốc → ArgumentException")]
    public async Task Pin_LivePrice_GtePrice_Throws()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        await EnableFlagAsync(scope, TenantA);
        var svc = NewService(scope);
        var (session, _) = await svc.CreateAsync(TenantA, null);

        var items = new[]
        {
            new LivestreamPinnedItem(Guid.NewGuid(), "X", 30000m, LiveOnly: true, LivePrice: 30000m)
        };
        await Assert.ThrowsAsync<ArgumentException>(
            () => svc.UpdatePinnedItemsAsync(TenantA, session.Id, items));
    }

    [Fact(DisplayName = "PU4-T3: session đang Live → check trả SessionLive=true + tenant đúng")]
    public async Task CheckLiveOrder_LiveSession_ReturnsLive()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        await EnableFlagAsync(scope, TenantA);
        var svc = NewService(scope);
        var (session, _) = await svc.CreateAsync(TenantA, null);
        var entity = scope.Context.LivestreamSessions.IgnoreQueryFilters().First(s => s.Id == session.Id);
        entity.MarkLive(DateTime.UtcNow);
        await scope.Context.SaveChangesAsync();

        var pid = Guid.NewGuid();
        await svc.UpdatePinnedItemsAsync(TenantA, session.Id,
            [new LivestreamPinnedItem(pid, "M", 20000m, LiveOnly: true)]);

        var check = await svc.CheckLiveOrderAsync(session.Id, [pid]);
        Assert.True(check.SessionLive);
        Assert.Equal(TenantA, check.SessionTenantId);
    }

    [Fact(DisplayName = "PU4-T4: session Ended/Created → SessionLive=false (deal hết hiệu lực)")]
    public async Task CheckLiveOrder_NotLive_ReturnsNotLive()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        await EnableFlagAsync(scope, TenantA);
        var svc = NewService(scope);
        var (session, _) = await svc.CreateAsync(TenantA, null); // Created — chưa publish

        var pid = Guid.NewGuid();
        await svc.UpdatePinnedItemsAsync(TenantA, session.Id,
            [new LivestreamPinnedItem(pid, "M", 20000m, LiveOnly: true)]);

        var check = await svc.CheckLiveOrderAsync(session.Id, [pid]);
        Assert.False(check.SessionLive);
        Assert.True(check.LiveOnlyPrices.ContainsKey(pid)); // vẫn báo liveOnly để caller reject
    }

    [Fact(DisplayName = "PU4-T5: session không tồn tại → check rỗng, đơn đi tiếp bình thường")]
    public async Task CheckLiveOrder_MissingSession_ReturnsEmpty()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var svc = NewService(scope);

        var check = await svc.CheckLiveOrderAsync(Guid.NewGuid(), [Guid.NewGuid()]);
        Assert.False(check.SessionLive);
        Assert.Empty(check.LiveOnlyPrices);
    }

    [Fact(DisplayName = "PU4-T6: item thường (không liveOnly) → không nằm trong LiveOnlyPrices")]
    public async Task CheckLiveOrder_NormalItem_NotInMap()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        await EnableFlagAsync(scope, TenantA);
        var svc = NewService(scope);
        var (session, _) = await svc.CreateAsync(TenantA, null);

        var pid = Guid.NewGuid();
        await svc.UpdatePinnedItemsAsync(TenantA, session.Id,
            [new LivestreamPinnedItem(pid, "M", 20000m)]); // liveOnly=false default

        var check = await svc.CheckLiveOrderAsync(session.Id, [pid]);
        Assert.False(check.LiveOnlyPrices.ContainsKey(pid));
    }

    // ── History (FR-A7) ──────────────────────────────────────────

    [Fact(DisplayName = "ListHistory: chỉ trả sessions của tenant đó, mới nhất trước")]
    public async Task ListHistory_TenantScoped()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        await EnableFlagAsync(scope, TenantA);
        await EnableFlagAsync(scope, TenantB);
        var svc = NewService(scope);
        await svc.CreateAsync(TenantA, "A-1");
        await svc.CreateAsync(TenantA, "A-2");
        await svc.CreateAsync(TenantB, "B-1");

        var hist = await svc.ListHistoryAsync(TenantA, 50);

        Assert.Equal(2, hist.Count);
        Assert.All(hist, h => Assert.StartsWith("A-", h.Title));
    }

    // ── URL builders + parsers ───────────────────────────────────

    [Fact(DisplayName = "PublishUrl/PlaybackUrl đúng format rtmp/hls")]
    public void UrlBuilders_Format()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var svc = NewService(scope);
        var id = Guid.NewGuid();

        Assert.Equal($"rtmp://live.timlathay.com/live/{id}?secret=sk_k", svc.PublishUrl(id, "sk_k"));
        Assert.Equal($"https://live.timlathay.com/live/{id}/index.m3u8", svc.PlaybackUrl(id));
    }

    [Theory(DisplayName = "ParseSessionId/ExtractSecret các dạng path/query")]
    [InlineData("live/00000000-0000-0000-0000-0000000000c3", true)]
    [InlineData("00000000-0000-0000-0000-0000000000c3", true)]
    [InlineData("live/not-a-guid", false)]
    [InlineData(null, false)]
    public void ParseSessionId_Cases(string? path, bool shouldParse)
    {
        var parsed = LivestreamService.ParseSessionId(path);
        Assert.Equal(shouldParse, parsed.HasValue);
    }

    // ── IsViewableAsync (comms-matrix card #4 — LiveChatHub join gate) ──

    [Fact(DisplayName = "IsViewable: session không tồn tại → false (chặn join GUID bịa/enumerate)")]
    public async Task IsViewable_MissingSession_False()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var svc = NewService(scope);

        Assert.False(await svc.IsViewableAsync(Guid.NewGuid()));
    }

    [Fact(DisplayName = "IsViewable: session Created (chưa publish) vẫn viewable — watch page public render được")]
    public async Task IsViewable_CreatedSession_True()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        await EnableFlagAsync(scope, TenantA);
        var svc = NewService(scope);
        var (session, _) = await svc.CreateAsync(TenantA, null);

        Assert.True(await svc.IsViewableAsync(session.Id));
    }

    [Fact(DisplayName = "IsViewable: session Live + Ended đều viewable (gate giống GetPublicAsync)")]
    public async Task IsViewable_LiveAndEnded_True()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        await EnableFlagAsync(scope, TenantA);
        var svc = NewService(scope);
        var (session, _) = await svc.CreateAsync(TenantA, null);

        await svc.OnPublishAsync(PathOf(session.Id));
        Assert.True(await svc.IsViewableAsync(session.Id)); // Live

        await svc.EndAsync(TenantA, session.Id);
        Assert.True(await svc.IsViewableAsync(session.Id)); // Ended — VOD/chat replay vẫn public
    }

    [Fact(DisplayName = "IsViewable: global kill-switch OFF → false dù session tồn tại (playback đóng)")]
    public async Task IsViewable_GlobalOff_False()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        await EnableFlagAsync(scope, TenantA);
        var svc = NewService(scope);
        var (session, _) = await svc.CreateAsync(TenantA, null);

        var gated = new LivestreamService(
            scope.Context,
            new ShopFeatureSettingsService(scope.Context, NullLogger<ShopFeatureSettingsService>.Instance),
            Options.Create(new LivestreamOptions()),
            NullLogger<LivestreamService>.Instance,
            featureFlags: new FakeFeatureFlags(enabled: false));

        Assert.False(await gated.IsViewableAsync(session.Id));
    }

    private sealed class FakeFeatureFlags(bool enabled) : IFeatureFlagService
    {
        public Task<bool> IsEnabledAsync(string featureName, bool defaultWhenMissing = false, CancellationToken ct = default)
            => Task.FromResult(enabled);
        public Task<IReadOnlyList<FeatureFlagDto>> GetAllAsync(CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<FeatureFlagDto>>([]);
        public Task SetEnabledAsync(string featureName, bool enabled, Guid updatedBy, CancellationToken ct = default)
            => Task.CompletedTask;
    }
}

// ── W4: free quota + wallet deny-gate (D10) ──────────────────────

public class LivestreamFreeQuotaTests
{
    private static readonly Guid TenantA = Guid.Parse("00000000-0000-0000-0000-0000000000d1");

    private sealed class FakeMeteringClient(bool deny) : VanAn.Shared.Domain.Common.IMeteringClient
    {
        public List<VanAn.Shared.Domain.Common.MeteringUsageEvent> Recorded { get; } = new();

        public Task<bool> RecordUsageAsync(VanAn.Shared.Domain.Common.MeteringUsageEvent evt,
            VanAn.Shared.Domain.Common.MeteringTenantAttributes? attributes = null, CancellationToken ct = default)
        { Recorded.Add(evt); return Task.FromResult(true); }

        public Task<bool> RecordUsageBatchAsync(IReadOnlyList<VanAn.Shared.Domain.Common.MeteringUsageEvent> events,
            VanAn.Shared.Domain.Common.MeteringTenantAttributes? attributes = null, CancellationToken ct = default)
        { Recorded.AddRange(events); return Task.FromResult(true); }

        public Task<VanAn.Shared.Domain.Common.MeteringBalanceCheck?> CheckBalanceAsync(Guid tenantId,
            string serviceCode, VanAn.Shared.Domain.Common.MeteringTenantAttributes? attributes = null,
            CancellationToken ct = default)
            => Task.FromResult<VanAn.Shared.Domain.Common.MeteringBalanceCheck?>(
                new VanAn.Shared.Domain.Common.MeteringBalanceCheck(0m, 1m, deny, null));
    }

    private static LivestreamService NewService(TestContextScope scope, FakeMeteringClient metering)
    {
        IShopFeatureSettingsService flags =
            new ShopFeatureSettingsService(scope.Context, NullLogger<ShopFeatureSettingsService>.Instance);
        return new LivestreamService(
            scope.Context, flags,
            Options.Create(new LivestreamOptions()),
            NullLogger<LivestreamService>.Instance,
            metering: metering);
    }

    private static async Task EnableFlagAsync(TestContextScope scope, Guid tenantId)
    {
        var flags = new ShopFeatureSettingsService(scope.Context, NullLogger<ShopFeatureSettingsService>.Instance);
        var dto = await flags.GetSettingsAsync(tenantId);
        dto.Livestream_Enabled = true;
        await flags.UpdateSettingsAsync(tenantId, dto);
    }

    /// <summary>Seed phiên đã kết thúc <paramref name="minutes"/> phút trong tháng hiện tại.</summary>
    private static async Task SeedFinishedSessionAsync(TestContextScope scope, Guid tenantId, double minutes)
    {
        var e = new VanAn.CoreHub.Infrastructure.Entities.LivestreamSessionEntity(
            new VanAn.Shared.Domain.TenantId(tenantId), "seeded-hash", "old-session");
        // Clamp PublishedAt vào trong tháng hiện tại — chạy đầu tháng vẫn deterministic.
        var now = DateTime.UtcNow;
        var monthStart = new DateTime(now.Year, now.Month, 1, 0, 0, 0, DateTimeKind.Utc);
        e.MarkLive(now.AddMinutes(-minutes - 10) < monthStart ? monthStart.AddMinutes(1) : now.AddMinutes(-minutes - 10));
        e.MarkEnded(now.AddMinutes(-10) < monthStart ? monthStart.AddMinutes(2) : now.AddMinutes(-10));
        scope.Context.LivestreamSessions.Add(e);
        await scope.Context.SaveChangesAsync();
    }

    [Fact(DisplayName = "VerifyPublish: dưới 100 phút/tháng → ví deny vẫn Allowed (free quota D10)")]
    public async Task VerifyPublish_UnderFreeQuota_SkipsWalletGate()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        await EnableFlagAsync(scope, TenantA);
        await SeedFinishedSessionAsync(scope, TenantA, 30); // 30/100 phút
        var svc = NewService(scope, new FakeMeteringClient(deny: true));

        var (session, plainKey) = await svc.CreateAsync(TenantA, null);
        var (allowed, _, _) = await svc.VerifyPublishAsync($"live/{session.Id}", $"secret={plainKey}");

        Assert.True(allowed);
    }

    [Fact(DisplayName = "VerifyPublish: vượt 100 phút/tháng + ví deny → từ chối publish")]
    public async Task VerifyPublish_OverFreeQuota_WalletEmpty_Denied()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        await EnableFlagAsync(scope, TenantA);
        await SeedFinishedSessionAsync(scope, TenantA, 120); // vượt quota
        var svc = NewService(scope, new FakeMeteringClient(deny: true));

        var (session, plainKey) = await svc.CreateAsync(TenantA, null);
        var (allowed, _, reason) = await svc.VerifyPublishAsync($"live/{session.Id}", $"secret={plainKey}");

        Assert.False(allowed);
        Assert.Contains("Ví phí nền tảng", reason);
    }

    [Fact(DisplayName = "Accrue: chỉ charge phần vượt 100 phút (30+90 → billable 20)")]
    public async Task Accrue_OnlyExcessBeyondFreeQuota()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        await EnableFlagAsync(scope, TenantA);
        await SeedFinishedSessionAsync(scope, TenantA, 30);
        var metering = new FakeMeteringClient(deny: false);
        var svc = NewService(scope, metering);

        // Phiên 90 phút vừa end → total=120 → billable=20
        var e = new VanAn.CoreHub.Infrastructure.Entities.LivestreamSessionEntity(
            new VanAn.Shared.Domain.TenantId(TenantA), "h", "cur");
        e.MarkLive(DateTime.UtcNow.AddMinutes(-100));
        e.MarkEnded(DateTime.UtcNow.AddMinutes(-10));
        scope.Context.LivestreamSessions.Add(e);
        await scope.Context.SaveChangesAsync();

        await svc.AccrueMinutesAsync(e, CancellationToken.None);

        Assert.Single(metering.Recorded);
        Assert.Equal(20m, Math.Round(metering.Recorded[0].Quantity, 0));
    }

    [Fact(DisplayName = "Accrue: toàn bộ trong free quota → không ghi usage event")]
    public async Task Accrue_WithinFreeQuota_NoUsageEvent()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var metering = new FakeMeteringClient(deny: false);
        var svc = NewService(scope, metering);

        var e = new VanAn.CoreHub.Infrastructure.Entities.LivestreamSessionEntity(
            new VanAn.Shared.Domain.TenantId(TenantA), "h", "cur");
        e.MarkLive(DateTime.UtcNow.AddMinutes(-50));
        e.MarkEnded(DateTime.UtcNow.AddMinutes(-10)); // 40 phút < 100
        scope.Context.LivestreamSessions.Add(e);
        await scope.Context.SaveChangesAsync();

        await svc.AccrueMinutesAsync(e, CancellationToken.None);

        Assert.Empty(metering.Recorded);
    }
}

// ── W5: viewer count qua hub connection tracking ──────────────────
// (mediamtx /v3/hlsmuxers KHÔNG đếm HLS viewer — stateless HTTP; đếm hub conn)

public class LiveChatServiceViewerTests
{
    [Fact(DisplayName = "TrackJoin/TrackLeave: count đúng, peak lũy, reconnect sang stream khác gỡ stream cũ")]
    public void ViewerTracking_JoinLeavePeak()
    {
        var chat = new VanAn.CoreHub.Services.LiveChatService();
        var s1 = Guid.NewGuid();
        var s2 = Guid.NewGuid();

        Assert.Equal(1, chat.TrackJoin(s1, "c1"));
        Assert.Equal(2, chat.TrackJoin(s1, "c2"));
        Assert.Equal(2, chat.GetViewerCount(s1));
        Assert.Equal(2, chat.GetViewerPeak(s1));

        // c1 chuyển sang stream khác → s1 còn 1
        Assert.Equal(1, chat.TrackJoin(s2, "c1"));
        Assert.Equal(1, chat.GetViewerCount(s1));
        Assert.Equal(1, chat.GetViewerCount(s2));

        // leave trả (streamId, count) để hub broadcast
        var (leftStream, remaining) = chat.TrackLeave("c2");
        Assert.Equal(s1, leftStream);
        Assert.Equal(0, remaining);

        // peak vẫn giữ giá trị max
        Assert.Equal(2, chat.GetViewerPeak(s1));

        // conn không track → null
        Assert.Equal((null, 0), chat.TrackLeave("unknown"));
    }
}
