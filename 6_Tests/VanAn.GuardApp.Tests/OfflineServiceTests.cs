using Bunit;
using Microsoft.Extensions.Logging.Abstractions;
using VanAn.GuardApp.Components;
using VanAn.GuardApp.Services.Offline;
using Xunit;

namespace VanAn.GuardApp.Tests;

/// <summary>F4 (SRS §4.3–4.4): offline issue/verify/checkout + sync engine tests.</summary>
public class OfflineServiceTests : TestContext
{
    private static readonly Guid TenantId = Guid.NewGuid();

    // === Fakes ===

    private sealed class InMemorySessionStore : IOfflineSessionStore
    {
        public Dictionary<Guid, LocalSession> Items { get; } = new();

        public Task SaveAsync(LocalSession session, CancellationToken ct = default)
        {
            Items[session.ClientSessionId] = session;
            return Task.CompletedTask;
        }

        public Task<LocalSession?> GetAsync(Guid clientSessionId, CancellationToken ct = default) =>
            Task.FromResult(Items.TryGetValue(clientSessionId, out var s) ? s : null);

        public Task<List<LocalSession>> ListAsync(CancellationToken ct = default) =>
            Task.FromResult(Items.Values.ToList());

        public Task<List<LocalSession>> GetPendingAsync(int max, CancellationToken ct = default) =>
            Task.FromResult(Items.Values
                .Where(s => s.SyncStatus == LocalSyncStatus.Pending)
                .OrderBy(s => s.IssuedAtLocal)
                .Take(max)
                .ToList());

        public Task UpdateAsync(LocalSession session, CancellationToken ct = default)
        {
            Items[session.ClientSessionId] = session;
            return Task.CompletedTask;
        }

        public Task<int> CountPendingAsync(CancellationToken ct = default) =>
            Task.FromResult(Items.Values.Count(s => s.SyncStatus == LocalSyncStatus.Pending));
    }

    private sealed class InMemoryTokenStore : ITokenBatchStore
    {
        public List<LocalToken> Items { get; } = new();

        public Task SaveBatchAsync(IReadOnlyList<LocalToken> tokens, CancellationToken ct = default)
        {
            Items.AddRange(tokens);
            return Task.CompletedTask;
        }

        public Task<LocalToken?> TakeAsync(CancellationToken ct = default)
        {
            var token = Items.FirstOrDefault();
            if (token is not null) Items.Remove(token);
            return Task.FromResult(token);
        }

        public Task<int> RemainingAsync(CancellationToken ct = default) => Task.FromResult(Items.Count);
    }

    private sealed class FakeTransport : IOfflineSyncTransport
    {
        public List<IReadOnlyList<GuardSyncItem>> Calls { get; } = new();
        public Func<IReadOnlyList<GuardSyncItem>, GuardSyncResult>? Handler { get; set; }

        public Task<GuardSyncResult> SyncAsync(IReadOnlyList<GuardSyncItem> items, CancellationToken ct = default)
        {
            Calls.Add(items);
            if (Handler is not null) return Task.FromResult(Handler(items));

            return Task.FromResult(new GuardSyncResult(items
                .Select(i => new GuardSyncItemResult(i.ClientSessionId, GuardSyncItemStatus.Created, Guid.NewGuid(), null))
                .ToList()));
        }
    }

    private sealed class FakeClock : IGuardClock
    {
        public long OffsetMs { get; set; }
        public DateTime ToServerTime(DateTime local) => local.AddMilliseconds(-OffsetMs);
        public void Update(DateTime serverUtc, DateTime localUtc) =>
            OffsetMs = (long)(localUtc - serverUtc).TotalMilliseconds;
    }

    private static LocalToken Token(int index) => new()
    {
        TokenId = Guid.NewGuid(),
        Token = $"token-{index}",
        ShortCode = (100000 + index).ToString("D6"),
        ForDate = DateTime.UtcNow.Date
    };

    private static (IssueService Issue, VerifyService Verify, CheckoutService Checkout, InMemorySessionStore Sessions, InMemoryTokenStore Tokens)
        Build(int tokenCount = 2, long offsetMs = 0)
    {
        var sessions = new InMemorySessionStore();
        var tokens = new InMemoryTokenStore();
        var clock = new FakeClock { OffsetMs = offsetMs };
        var list = Enumerable.Range(0, tokenCount).Select(Token).ToList();
        tokens.Items.AddRange(list);

        return (new IssueService(sessions, tokens, clock),
            new VerifyService(sessions),
            new CheckoutService(sessions),
            sessions, tokens);
    }

    // === Issue / store (8) ===

    [Fact]
    public async Task Issue_ConsumesOneToken()
    {
        var ctx = Build(tokenCount: 2);

        var outcome = await ctx.Issue.IssueAsync("51F-12345", TenantId);

        Assert.Equal(1, outcome.Remaining);
        Assert.Single(ctx.Tokens.Items);
        Assert.False(outcome.Temporary);
    }

    [Fact]
    public async Task Issue_NoToken_ReturnsTemporaryTicket()
    {
        var ctx = Build(tokenCount: 0);

        var outcome = await ctx.Issue.IssueAsync("51F-12345", TenantId);

        Assert.True(outcome.Temporary);
        Assert.True(outcome.Session.IsTemporary);
        Assert.StartsWith("T", outcome.Session.ShortCode);
        Assert.Empty(outcome.Session.QrPayload);
    }

    [Fact]
    public async Task Issue_SavesSession_Pending()
    {
        var ctx = Build();

        var outcome = await ctx.Issue.IssueAsync("51F-12345", TenantId);

        var saved = await ctx.Sessions.GetAsync(outcome.Session.ClientSessionId);
        Assert.NotNull(saved);
        Assert.Equal(LocalSyncStatus.Pending, saved!.SyncStatus);
        Assert.Equal(LocalSessionStatus.Issued, saved.Status);
    }

    [Fact]
    public async Task Remaining_Decrements()
    {
        var ctx = Build(tokenCount: 2);

        await ctx.Issue.IssueAsync("A", TenantId);
        var second = await ctx.Issue.IssueAsync("B", TenantId);

        Assert.Equal(0, second.Remaining);
    }

    [Fact]
    public async Task Queue_SurvivesSimulatedCrash()
    {
        var ctx = Build();
        var outcome = await ctx.Issue.IssueAsync("51F-12345", TenantId);

        // "Crash" = service mới, cùng store.
        var verify = new VerifyService(ctx.Sessions);
        var found = await verify.FindAsync(outcome.Session.ShortCode);

        Assert.NotNull(found);
        Assert.Equal(outcome.Session.ClientSessionId, found!.ClientSessionId);
    }

    [Fact]
    public async Task Verify_LocalSession_Found()
    {
        var ctx = Build();
        var outcome = await ctx.Issue.IssueAsync("51F-12345", TenantId);

        var found = await ctx.Verify.FindAsync(outcome.Session.QrPayload);

        Assert.NotNull(found);
        Assert.Equal(outcome.Session.ClientSessionId, found!.ClientSessionId);
    }

    [Fact]
    public async Task Verify_ByShortCode_Found()
    {
        var ctx = Build();
        var outcome = await ctx.Issue.IssueAsync("51F-12345", TenantId);

        var found = await ctx.Verify.FindAsync(outcome.Session.ShortCode);

        Assert.NotNull(found);
    }

    [Fact]
    public async Task Checkout_Local_UpdatesStatus()
    {
        var ctx = Build();
        var outcome = await ctx.Issue.IssueAsync("51F-12345", TenantId);

        var ok = await ctx.Checkout.CheckoutAsync(outcome.Session.ClientSessionId);

        var saved = await ctx.Sessions.GetAsync(outcome.Session.ClientSessionId);
        Assert.True(ok);
        Assert.Equal(LocalSessionStatus.CheckedOut, saved!.Status);
        Assert.NotNull(saved.CheckedOutAtLocal);
        Assert.Equal(LocalSyncStatus.Pending, saved.SyncStatus);
    }

    // === Sync (10) ===

    private static SyncEngine Engine(InMemorySessionStore sessions, FakeTransport transport) =>
        new(sessions, transport, NullLogger<SyncEngine>.Instance);

    private static async Task SeedSessions(InMemorySessionStore store, int count)
    {
        for (var i = 0; i < count; i++)
        {
            await store.SaveAsync(new LocalSession
            {
                ClientSessionId = Guid.NewGuid(),
                TokenId = Guid.NewGuid(),
                Token = $"tok-{i}",
                ShortCode = (200000 + i).ToString("D6"),
                IssuedAtLocal = DateTime.UtcNow.AddSeconds(i),
                SyncStatus = LocalSyncStatus.Pending
            });
        }
    }

    [Fact]
    public async Task Sync_BatchMax50_Splits()
    {
        var sessions = new InMemorySessionStore();
        var transport = new FakeTransport();
        await SeedSessions(sessions, 60);
        var engine = Engine(sessions, transport);

        await engine.SyncAsync();
        await engine.SyncAsync();

        Assert.Equal(2, transport.Calls.Count);
        Assert.Equal(50, transport.Calls[0].Count);
        Assert.Equal(10, transport.Calls[1].Count);
    }

    [Fact]
    public async Task Sync_Duplicate_NoNewSession()
    {
        var sessions = new InMemorySessionStore();
        await SeedSessions(sessions, 1);
        var serverId = Guid.NewGuid();
        var transport = new FakeTransport
        {
            Handler = items => new GuardSyncResult(items
                .Select(i => new GuardSyncItemResult(i.ClientSessionId, GuardSyncItemStatus.Duplicate, serverId, null))
                .ToList())
        };

        var report = await Engine(sessions, transport).SyncAsync();

        Assert.Equal(1, report.Synced);
        Assert.Single(sessions.Items);
        Assert.Equal(serverId, sessions.Items.Values.First().ServerSessionId);
    }

    [Fact]
    public async Task Sync_Partial_KeepsFailedInQueue()
    {
        var sessions = new InMemorySessionStore();
        await SeedSessions(sessions, 2);
        var transport = new FakeTransport
        {
            Handler = items => new GuardSyncResult(new List<GuardSyncItemResult>
            {
                new(items[0].ClientSessionId, GuardSyncItemStatus.Created, Guid.NewGuid(), null),
                new(items[1].ClientSessionId, GuardSyncItemStatus.InvalidToken, null, "INVALID_TOKEN")
            })
        };

        var report = await Engine(sessions, transport).SyncAsync();

        Assert.Equal(1, report.Synced);
        Assert.Equal(1, report.Conflicts);
        Assert.Equal(1, sessions.Items.Values.Count(s => s.SyncStatus == LocalSyncStatus.Synced));
        Assert.Equal(1, sessions.Items.Values.Count(s => s.SyncStatus == LocalSyncStatus.Conflict));
    }

    [Fact]
    public async Task Sync_TokenConflict_MarksItem()
    {
        var sessions = new InMemorySessionStore();
        await SeedSessions(sessions, 1);
        var transport = new FakeTransport
        {
            Handler = items => new GuardSyncResult(items
                .Select(i => new GuardSyncItemResult(i.ClientSessionId, GuardSyncItemStatus.TokenConflict, null, "TOKEN_CONFLICT"))
                .ToList())
        };

        var report = await Engine(sessions, transport).SyncAsync();

        Assert.Equal(1, report.Conflicts);
        Assert.Equal(LocalSyncStatus.Conflict, sessions.Items.Values.First().SyncStatus);
    }

    [Fact]
    public void Sync_RetryBackoff_Increases()
    {
        Assert.Equal(TimeSpan.FromSeconds(1), SyncEngine.RetryDelay(0));
        Assert.Equal(TimeSpan.FromSeconds(2), SyncEngine.RetryDelay(1));
        Assert.Equal(TimeSpan.FromSeconds(32), SyncEngine.RetryDelay(5));
        Assert.Equal(TimeSpan.FromSeconds(60), SyncEngine.RetryDelay(10));
    }

    [Fact]
    public async Task Sync_ClockOffset_Applied()
    {
        var ctx = Build(offsetMs: 120_000);
        await ctx.Issue.IssueAsync("51F-12345", TenantId);
        var transport = new FakeTransport();

        await Engine(ctx.Sessions, transport).SyncAsync();

        Assert.Equal(120_000, transport.Calls[0][0].ClockOffsetMs);
    }

    [Fact]
    public async Task Sync_Photos_AfterSessions()
    {
        var sessions = new InMemorySessionStore();
        var session = new LocalSession
        {
            ClientSessionId = Guid.NewGuid(),
            TokenId = Guid.NewGuid(),
            Token = "tok",
            ShortCode = "300001",
            IssuedAtLocal = DateTime.UtcNow,
            SyncStatus = LocalSyncStatus.Pending,
            Photos = { new LocalPhoto { Slot = "plate", Base64Data = "abc", ContentType = "image/jpeg" } }
        };
        await sessions.SaveAsync(session);
        var transport = new FakeTransport();

        await Engine(sessions, transport).SyncAsync();

        Assert.Single(transport.Calls[0][0].Photos!);
        Assert.Equal("plate", transport.Calls[0][0].Photos![0].Slot);
    }

    [Fact]
    public async Task Sync_Offline_NoRequest()
    {
        var sessions = new InMemorySessionStore();
        await SeedSessions(sessions, 2);
        var transport = new FakeTransport { Handler = _ => throw new HttpRequestException("offline") };

        var report = await Engine(sessions, transport).SyncAsync();

        Assert.Equal(2, report.Failed);
        Assert.Equal(2, sessions.Items.Values.Count(s => s.SyncStatus == LocalSyncStatus.Pending));
    }

    [Fact]
    public async Task Sync_Reconnect_FlushesQueue()
    {
        var sessions = new InMemorySessionStore();
        await SeedSessions(sessions, 1);
        var transport = new FakeTransport { Handler = _ => throw new HttpRequestException("offline") };
        var engine = Engine(sessions, transport);
        await engine.SyncAsync();

        transport.Handler = null; // reconnect
        var report = await engine.SyncAsync();

        Assert.Equal(1, report.Synced);
        Assert.Equal(LocalSyncStatus.Synced, sessions.Items.Values.First().SyncStatus);
    }

    [Fact]
    public async Task Sync_Badge_CountsPending()
    {
        var sessions = new InMemorySessionStore();
        await SeedSessions(sessions, 3);
        var engine = Engine(sessions, new FakeTransport());

        Assert.Equal(3, await sessions.CountPendingAsync());
        await engine.SyncAsync();
        Assert.Equal(0, await sessions.CountPendingAsync());
    }

    // === QR / ticket (4) ===

    [Fact]
    public void QrPayload_ContainsTokenTenantShortCode()
    {
        var payload = QrPayloadBuilder.Build("tok", TenantId, "100001");

        Assert.True(QrPayloadBuilder.TryParse(payload, out var parsed));
        Assert.Equal("tok", parsed.T);
        Assert.Equal(TenantId, parsed.Tn);
        Assert.Equal("100001", parsed.Sc);
    }

    [Fact]
    public void QrPayload_Invalid_ReturnsFalse()
    {
        Assert.False(QrPayloadBuilder.TryParse("not-json", out _));
        Assert.False(QrPayloadBuilder.TryParse("{}", out _));
    }

    [Fact]
    public async Task ShortCode_Displayed()
    {
        var ctx = Build();
        var outcome = await ctx.Issue.IssueAsync("51F-12345", TenantId);

        Assert.False(string.IsNullOrWhiteSpace(outcome.Session.ShortCode));
        Assert.Contains(outcome.Session.ShortCode, outcome.Session.QrPayload);
    }

    [Fact]
    public void Print_RendersTicketDom()
    {
        var session = new LocalSession
        {
            ClientSessionId = Guid.NewGuid(),
            ShortCode = "100001",
            PlateNumber = "51F-12345",
            IssuedAtLocal = DateTime.UtcNow
        };

        var cut = RenderComponent<TicketView>(p => p.Add(x => x.Session, session));

        Assert.Equal("51F-12345", cut.Find("[data-testid='ticket-plate']").TextContent);
        Assert.Equal("100001", cut.Find("[data-testid='ticket-code']").TextContent);
        Assert.NotNull(cut.Find("[data-testid='ticket-qr']"));
    }
}
