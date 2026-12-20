using VanAn.CoreHub.Services.Priority;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Common;
using Xunit;

namespace VanAn.Core.Tests.Priority;

/// <summary>
/// PR3A (task_pr3a §6 T1–T18): usage ingest cho VanAn Priority qua vanan-metering.
/// Service codes chốt trong card §3: priority.checkin (MeterOnly), priority.membership
/// (module-month, Deny được phép qua gate), priority.platform (phí nền tảng B2B).
/// Idempotency keys: priority:checkin:{sessionId} · priority:membership:{tenant}:{yyyy-MM}
/// · priority:platform:{tenant}:{yyyy-MM} — deterministic, replay an toàn.
/// Fail-open G9 tuyệt đối: metering lỗi → nghiệp vụ check-in không bao giờ bị chặn.
/// </summary>
public class PriorityUsageMeteringTests
{
    private static readonly Guid TenantA = Guid.Parse("20000000-0000-0000-0000-0000000000a1");
    private static readonly DateTime T0 = new(2026, 12, 20, 10, 0, 0, DateTimeKind.Utc);

    // ── stubs ───────────────────────────────────────────────────────────────

    private sealed class RecordingMeteringClient : IMeteringClient
    {
        public List<(MeteringUsageEvent Evt, MeteringTenantAttributes? Attrs)> Calls { get; } = new();
        public bool ThrowOnRecord { get; set; }

        public Task<bool> RecordUsageAsync(MeteringUsageEvent evt, MeteringTenantAttributes? attributes = null, CancellationToken ct = default)
        {
            if (ThrowOnRecord) throw new InvalidOperationException("metering transport down");
            Calls.Add((evt, attributes));
            return Task.FromResult(true);
        }

        public Task<bool> RecordUsageBatchAsync(IReadOnlyList<MeteringUsageEvent> events, MeteringTenantAttributes? attributes = null, CancellationToken ct = default)
            => Task.FromResult(false);

        public Task<MeteringBalanceCheck?> CheckBalanceAsync(Guid tenantId, string serviceCode, MeteringTenantAttributes? attributes = null, CancellationToken ct = default)
            => Task.FromResult<MeteringBalanceCheck?>(null);
    }

    private sealed class StubAttributeResolver(MeteringTenantAttributes? value) : IMeteringTenantAttributeResolver
    {
        public Task<MeteringTenantAttributes?> ResolveAsync(Guid tenantId, CancellationToken ct = default)
            => Task.FromResult(value);
    }

    private sealed class StubConfig(bool enabled) : Microsoft.Extensions.Configuration.IConfiguration
    {
        public string? this[string key]
        {
            get => key == "Metering:PriorityEnabled" ? (enabled ? "true" : "false") : null;
            set { }
        }
        public IEnumerable<Microsoft.Extensions.Configuration.IConfigurationSection> GetChildren() => [];
        public Microsoft.Extensions.Primitives.IChangeToken GetReloadToken() => new StubChangeToken();
        public Microsoft.Extensions.Configuration.IConfigurationSection GetSection(string key) => new StubSection();
        private sealed class StubSection : Microsoft.Extensions.Configuration.IConfigurationSection
        {
            public string? this[string key] { get => null; set { } }
            public string Key => "x"; public string Path => "x"; public string? Value { get => null; set { } }
            public IEnumerable<Microsoft.Extensions.Configuration.IConfigurationSection> GetChildren() => [];
            public Microsoft.Extensions.Primitives.IChangeToken GetReloadToken() => new StubChangeToken();
            public Microsoft.Extensions.Configuration.IConfigurationSection GetSection(string key) => this;
        }
        private sealed class StubChangeToken : Microsoft.Extensions.Primitives.IChangeToken
        {
            public bool HasChanged => false;
            public bool ActiveChangeCallbacks => false;
            public IDisposable RegisterChangeCallback(Action<object?> callback, object? state) => new Noop();
            private sealed class Noop : IDisposable { public void Dispose() { } }
        }
    }

    private static PriorityUsageMeteringService NewService(
        IMeteringClient? client = null,
        IMeteringTenantAttributeResolver? attrs = null,
        bool enabled = true)
        => new(client ?? new RecordingMeteringClient(), attrs, new StubConfig(enabled));

    // ── T1: check-in ingest — serviceCode/quantity/unit/key ──────────────────

    [Fact(DisplayName = "T1: check-in ingest → priority.checkin qty=1 key=priority:checkin:{sessionId}")]
    public async Task T1_CheckIn_Records_Usage()
    {
        var client = new RecordingMeteringClient();
        var svc = NewService(client);
        var sessionId = Guid.NewGuid();

        await svc.RecordCheckInAsync(new TenantId(TenantA), sessionId, T0);

        var (evt, _) = Assert.Single(client.Calls);
        Assert.Equal(TenantA, evt.TenantId);
        Assert.Equal("priority.checkin", evt.ServiceCode);
        Assert.Equal(1m, evt.Quantity);
        Assert.Equal("checkin", evt.Unit);
        Assert.Equal($"priority:checkin:{sessionId}", evt.IdempotencyKey);
        Assert.Equal(T0, evt.OccurredAtUtc);
    }

    // ── T2: deterministic key — replay cùng session → server dedupe ─────────

    [Fact(DisplayName = "T2: same session fired twice → same idempotency key (deterministic)")]
    public async Task T2_CheckIn_Key_Deterministic()
    {
        var client = new RecordingMeteringClient();
        var svc = NewService(client);
        var sessionId = Guid.NewGuid();

        await svc.RecordCheckInAsync(new TenantId(TenantA), sessionId, T0);
        await svc.RecordCheckInAsync(new TenantId(TenantA), sessionId, T0.AddMinutes(5));

        Assert.Equal(2, client.Calls.Count);
        Assert.Equal(client.Calls[0].Evt.IdempotencyKey, client.Calls[1].Evt.IdempotencyKey);
    }

    // ── T3: scoped attributes truyền qua — rate resolution đúng chain ───────

    [Fact(DisplayName = "T3: tenant attributes (Issue #197) forwarded to metering client")]
    public async Task T3_Attributes_Forwarded()
    {
        var client = new RecordingMeteringClient();
        var attrs = new MeteringTenantAttributes(MeteringAttributeValues.Hkd, MeteringAttributeValues.Verified);
        var svc = NewService(client, new StubAttributeResolver(attrs));

        await svc.RecordCheckInAsync(new TenantId(TenantA), Guid.NewGuid(), T0);

        var (_, captured) = Assert.Single(client.Calls);
        Assert.Same(attrs, captured);
    }

    // ── T4: ingest resolve ở occurredAtUtc (metering.md §3) — event backdated giữ nguyên ──

    [Fact(DisplayName = "T4: OccurredAtUtc passthrough — backdated event keeps business time")]
    public async Task T4_OccurredAt_Passthrough()
    {
        var client = new RecordingMeteringClient();
        var svc = NewService(client);
        var backdated = T0.AddDays(-7);

        await svc.RecordCheckInAsync(new TenantId(TenantA), Guid.NewGuid(), backdated);

        Assert.Equal(backdated, Assert.Single(client.Calls).Evt.OccurredAtUtc);
    }

    // ── T5: Deny guard — deny=true → MeteringDeniedException; null/false → pass ──

    [Fact(DisplayName = "T5: MeteringDenyGuard throws on deny=true, passes on null/false")]
    public async Task T5_DenyGuard_Behavior()
    {
        var denying = new DenyingClient(deny: true);
        await Assert.ThrowsAsync<MeteringDeniedException>(() =>
            MeteringDenyGuard.CheckOrThrowAsync(denying, null, TenantA, "priority.membership"));

        var allowing = new DenyingClient(deny: false);
        await MeteringDenyGuard.CheckOrThrowAsync(allowing, null, TenantA, "priority.membership");
        await MeteringDenyGuard.CheckOrThrowAsync(new RecordingMeteringClient(), null, TenantA, "priority.membership"); // null check = allow
    }

    private sealed class DenyingClient(bool deny) : IMeteringClient
    {
        public Task<bool> RecordUsageAsync(MeteringUsageEvent evt, MeteringTenantAttributes? attributes = null, CancellationToken ct = default) => Task.FromResult(true);
        public Task<bool> RecordUsageBatchAsync(IReadOnlyList<MeteringUsageEvent> events, MeteringTenantAttributes? attributes = null, CancellationToken ct = default) => Task.FromResult(true);
        public Task<MeteringBalanceCheck?> CheckBalanceAsync(Guid tenantId, string serviceCode, MeteringTenantAttributes? attributes = null, CancellationToken ct = default)
            => Task.FromResult<MeteringBalanceCheck?>(new MeteringBalanceCheck(deny ? 0m : 100m, 50m, deny, null));
    }

    // ── T7/T8: fail-open G9 tuyệt đối — client throw → nuốt; flag OFF → no-op ──

    [Fact(DisplayName = "T7: client throws → service swallows (check-in không bị chặn)")]
    public async Task T7_Client_Throw_Swallowed()
    {
        var client = new RecordingMeteringClient { ThrowOnRecord = true };
        var svc = NewService(client);
        await svc.RecordCheckInAsync(new TenantId(TenantA), Guid.NewGuid(), T0); // must not throw
    }

    [Fact(DisplayName = "T8: Metering:PriorityEnabled=false → zero ingest calls; null client → no-op")]
    public async Task T8_Flag_Off_NoOp()
    {
        var client = new RecordingMeteringClient();
        var disabled = NewService(client, enabled: false);
        await disabled.RecordCheckInAsync(new TenantId(TenantA), Guid.NewGuid(), T0);
        await disabled.RecordMembershipMonthAsync(new TenantId(TenantA), "2026-12");
        await disabled.RecordPlatformVolumeAsync(new TenantId(TenantA), 10, "2026-12");
        Assert.Empty(client.Calls);

        var noClient = NewService(client: null);
        await noClient.RecordCheckInAsync(new TenantId(TenantA), Guid.NewGuid(), T0); // must not throw
    }

    // ── T10: module-month dedupe key ─────────────────────────────────────────

    [Fact(DisplayName = "T10: membership ingest → key priority:membership:{tenant}:{yyyy-MM}")]
    public async Task T10_Membership_Key()
    {
        var client = new RecordingMeteringClient();
        var svc = NewService(client);

        await svc.RecordMembershipMonthAsync(new TenantId(TenantA), "2026-12");
        await svc.RecordMembershipMonthAsync(new TenantId(TenantA), "2026-12");

        Assert.Equal(2, client.Calls.Count);
        var (evt, _) = client.Calls[0];
        Assert.Equal("priority.membership", evt.ServiceCode);
        Assert.Equal(1m, evt.Quantity);
        Assert.Equal("module-month", evt.Unit);
        Assert.Equal($"priority:membership:{TenantA}:2026-12", evt.IdempotencyKey);
        Assert.Equal(evt.IdempotencyKey, client.Calls[1].Evt.IdempotencyKey);
    }

    // ── T11: platform fee monthly — quantity = check-in volume; 0 → no ingest ──

    [Fact(DisplayName = "T11: platform fee ingest — qty=check-in count, unit=checkin; zero → skipped")]
    public async Task T11_Platform_Volume()
    {
        var client = new RecordingMeteringClient();
        var svc = NewService(client);

        await svc.RecordPlatformVolumeAsync(new TenantId(TenantA), 42, "2026-12");
        var (evt, _) = Assert.Single(client.Calls);
        Assert.Equal("priority.platform", evt.ServiceCode);
        Assert.Equal(42m, evt.Quantity);
        Assert.Equal("checkin", evt.Unit);
        Assert.Equal($"priority:platform:{TenantA}:2026-12", evt.IdempotencyKey);

        client.Calls.Clear();
        await svc.RecordPlatformVolumeAsync(new TenantId(TenantA), 0, "2026-12");
        Assert.Empty(client.Calls);
    }

    // ── T17 (regression scan): checkout path không chứa priority ingest ──────

    [Fact(DisplayName = "T17: checkout path (OrderService/PublicOrdersController) contains no priority ingest")]
    public void T17_Checkout_No_Ingest()
    {
        var root = LocateRepoRoot();
        var forbidden = new[]
        {
            System.IO.Path.Combine(root, "3_CoreHub", "Services", "OrderService.cs"),
            System.IO.Path.Combine(root, "2_Gateway", "Controllers", "PublicOrdersController.cs"),
        };
        foreach (var file in forbidden)
        {
            var text = System.IO.File.ReadAllText(file);
            Assert.DoesNotContain("IPriorityUsageMeteringService", text);
            Assert.DoesNotContain("priority.checkin", text);
            Assert.DoesNotContain("priority.membership", text);
            Assert.DoesNotContain("priority.platform", text);
            Assert.DoesNotContain("RecordUsageAsync", text); // phụ thu PR2D KHÔNG qua metering (D-FEE.2.5)
        }
    }

    private static string LocateRepoRoot()
    {
        var dir = new System.IO.DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !System.IO.File.Exists(System.IO.Path.Combine(dir.FullName, "VanAn.sln")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("repo root not found");
    }
}
