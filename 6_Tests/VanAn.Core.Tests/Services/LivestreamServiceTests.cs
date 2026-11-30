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

    [Fact(DisplayName = "OnPublish → StatusLive; OnUnpublish → Ended (webhook là truth)")]
    public async Task Publish_Unpublish_Lifecycle()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        await EnableFlagAsync(scope, TenantA);
        var svc = NewService(scope);
        var (session, _) = await svc.CreateAsync(TenantA, null);

        Assert.True(await svc.OnPublishAsync(PathOf(session.Id)));
        var live = await svc.GetPublicAsync(session.Id);
        Assert.Equal("live", live!.Status);

        Assert.True(await svc.OnUnpublishAsync(PathOf(session.Id)));
        var ended = await svc.GetPublicAsync(session.Id);
        Assert.Equal("ended", ended!.Status);
    }

    [Fact(DisplayName = "VerifyPublish trên session đã Ended → deny 'session ended'")]
    public async Task VerifyPublish_EndedSession_Denied()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        await EnableFlagAsync(scope, TenantA);
        var svc = NewService(scope);
        var (session, plainKey) = await svc.CreateAsync(TenantA, null);
        await svc.OnPublishAsync(PathOf(session.Id));
        await svc.OnUnpublishAsync(PathOf(session.Id));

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
        Assert.Equal($"https://live.timlathay.com/hls/{id}/index.m3u8", svc.PlaybackUrl(id));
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
}
