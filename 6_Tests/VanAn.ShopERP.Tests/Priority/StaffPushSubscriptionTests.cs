using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using VanAn.CoreHub.Infrastructure;
using VanAn.ShopERP.Infrastructure;
using VanAn.ShopERP.Modules.Priority;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Common;
using Xunit;

namespace VanAn.ShopERP.Tests.Priority;

/// <summary>
/// PR2B (task_pr2b §6): StaffPushSubscription entity + persistence — T1, T2, T3.
/// Real SQLite (Mode=Memory;Cache=Shared), never EF InMemory.
/// T1: ctor validation + stable SHA256 EndpointHash.
/// T2: SubscriptionJson/UserAgent encrypted at rest — raw SQLite value carries no plaintext.
/// T3: unique (TenantId,StaffUserId,EndpointHash) — duplicate subscribe upserts (idempotent).
/// </summary>
public class StaffPushSubscriptionTests : IDisposable
{
    protected static readonly Guid TenantA = Guid.Parse("00000000-0000-0000-0000-0000000000a1");
    protected static readonly Guid TenantB = Guid.Parse("00000000-0000-0000-0000-0000000000b2");
    protected static readonly Guid StaffU1 = Guid.Parse("33333333-3333-3333-3333-333333333301");
    protected static readonly Guid StaffU2 = Guid.Parse("33333333-3333-3333-3333-333333333302");

    private const string Endpoint1 = "https://push.example.com/sub/endpoint-alpha-1234";
    private const string Endpoint2 = "https://push.example.com/sub/endpoint-beta-5678";

    private static string SubJson(string endpoint) =>
        $"{{\"endpoint\":\"{endpoint}\",\"keys\":{{\"p256dh\":\"BP256dh_testkey\",\"auth\":\"authsecret\"}}}}";

    private readonly SqliteConnection _connection;
    private readonly ServiceProvider _sp;

    public StaffPushSubscriptionTests()
    {
        _connection = new SqliteConnection($"DataSource=test_{Guid.NewGuid()};Mode=Memory;Cache=Shared;Foreign Keys=False");
        _connection.Open();
        var ef = new ServiceCollection().AddEntityFrameworkSqlite().BuildServiceProvider();
        var services = new ServiceCollection();
        services.AddSingleton(typeof(Microsoft.Extensions.Logging.ILogger<>), typeof(NullLogger<>));
        services.AddSingleton<ITenantProvider>(new TestTenantProvider());
        services.AddDbContext<ShopERPDbContext>(o => o.UseInternalServiceProvider(ef).UseSqlite(_connection));
        services.AddScoped<IStaffPushSubscriptionService, StaffPushSubscriptionService>();
        _sp = services.BuildServiceProvider();
        using var scope = _sp.CreateScope();
        scope.ServiceProvider.GetRequiredService<ShopERPDbContext>().Database.EnsureCreated();
    }

    public void Dispose()
    {
        _sp.Dispose();
        _connection.Dispose();
    }

    private sealed class TestTenantProvider : ITenantProvider
    {
        public Guid TenantId => TenantA;
        public string? CurrentUser => "test";
        public bool HasTenant => true;
        public void SetTenant(Guid tenantId) { }
    }

    protected IServiceScope NewScope() => _sp.CreateScope();

    protected static ShopERPDbContext Db(IServiceScope scope)
        => scope.ServiceProvider.GetRequiredService<ShopERPDbContext>();

    // ── T1: validation + hash ────────────────────────────────────────────────

    [Fact(DisplayName = "T1: Create validates tenant/staffUserId/endpoint/subscriptionJson; EndpointHash is stable SHA256")]
    public void T1_Create_Validates()
    {
        Assert.Throws<ArgumentException>(() => StaffPushSubscription.Create(
            new TenantId(Guid.Empty), StaffU1, SubJson(Endpoint1)));
        Assert.Throws<ArgumentException>(() => StaffPushSubscription.Create(
            new TenantId(TenantA), Guid.Empty, SubJson(Endpoint1)));
        Assert.Throws<ArgumentException>(() => StaffPushSubscription.Create(
            new TenantId(TenantA), StaffU1, ""));
        Assert.Throws<ArgumentException>(() => StaffPushSubscription.Create(
            new TenantId(TenantA), StaffU1, "not json"));
        Assert.Throws<ArgumentException>(() => StaffPushSubscription.Create(
            new TenantId(TenantA), StaffU1, "{\"endpoint\":\"\"}"));

        var sub = StaffPushSubscription.Create(new TenantId(TenantA), StaffU1, SubJson(Endpoint1));
        Assert.Equal(sub.StaffPushSubscriptionId.Value, sub.Id); // single-identity
        Assert.Equal(64, sub.EndpointHash.Length); // SHA256 hex
        Assert.Equal(
            StaffPushSubscription.ComputeEndpointHash(Endpoint1),
            StaffPushSubscription.ComputeEndpointHash(Endpoint1)); // stable
        Assert.NotEqual(
            StaffPushSubscription.ComputeEndpointHash(Endpoint1),
            StaffPushSubscription.ComputeEndpointHash(Endpoint2));

        // The hash is a real SHA256 of the endpoint plaintext.
        using var sha = System.Security.Cryptography.SHA256.Create();
        var expected = Convert.ToHexString(sha.ComputeHash(
            System.Text.Encoding.UTF8.GetBytes(Endpoint1))).ToLowerInvariant();
        Assert.Equal(expected, sub.EndpointHash);
    }

    // ── T2: encryption at rest ───────────────────────────────────────────────

    [Fact(DisplayName = "T2: SubscriptionJson + UserAgent encrypted — raw SQLite has no endpoint/UA plaintext; EF roundtrips")]
    public async Task T2_Encrypted_At_Rest()
    {
        var ua = "Mozilla/5.0 StaffBrowser-TestAgent/9.9";
        using var scope = NewScope();
        var db = Db(scope);

        var sub = StaffPushSubscription.Create(new TenantId(TenantA), StaffU1, SubJson(Endpoint1), ua);
        db.StaffPushSubscriptions.Add(sub);
        await db.SaveChangesAsync();

        // Raw SQL read — bypasses EF converters → must show ciphertext, never plaintext.
        // (Guid PK TEXT storage format is EF-internal — no WHERE on Id; DB has exactly 1 row.)
        string? rawJson = null;
        string? rawUa = null;
        await using (var cmd = _connection.CreateCommand())
        {
            cmd.CommandText = "SELECT SubscriptionJson, UserAgent FROM StaffPushSubscriptions LIMIT 1";
            await using var reader = await cmd.ExecuteReaderAsync();
            Assert.True(await reader.ReadAsync());
            rawJson = reader.GetString(0);
            rawUa = reader.IsDBNull(1) ? null : reader.GetString(1);
        }

        Assert.False(string.IsNullOrEmpty(rawJson));
        Assert.DoesNotContain(Endpoint1, rawJson);
        Assert.DoesNotContain("p256dh", rawJson);
        Assert.False(string.IsNullOrEmpty(rawUa));
        Assert.DoesNotContain("StaffBrowser-TestAgent", rawUa);

        // EF materialization decrypts — roundtrip identical.
        var loaded = await db.StaffPushSubscriptions.IgnoreQueryFilters().SingleAsync(s => s.Id == sub.Id);
        Assert.Equal(SubJson(Endpoint1), loaded.SubscriptionJson);
        Assert.Equal(ua, loaded.UserAgent);
        Assert.Equal(StaffU1, loaded.StaffUserId);
        Assert.True(loaded.IsActive);
    }

    // ── T3: idempotent subscribe by endpoint hash ────────────────────────────

    [Fact(DisplayName = "T3: subscribe twice → 1 row renewed; second endpoint → 2 rows; unsubscribe → soft-deactivate")]
    public async Task T3_Subscribe_Idempotent_By_Endpoint()
    {
        using var scope = NewScope();
        var svc = scope.ServiceProvider.GetRequiredService<IStaffPushSubscriptionService>();

        var s1 = await svc.SubscribeAsync(TenantA, StaffU1, SubJson(Endpoint1), "ua/1", CancellationToken.None);
        var s2 = await svc.SubscribeAsync(TenantA, StaffU1, SubJson(Endpoint1), "ua/2", CancellationToken.None);
        Assert.Equal(s1.Id, s2.Id); // same row — renew, not duplicate

        var db = Db(scope);
        Assert.Equal(1, await db.StaffPushSubscriptions.CountAsync());

        // Distinct endpoint → new row.
        var s3 = await svc.SubscribeAsync(TenantA, StaffU1, SubJson(Endpoint2), null, CancellationToken.None);
        Assert.NotEqual(s1.Id, s3.Id);
        Assert.Equal(2, await db.StaffPushSubscriptions.CountAsync());

        // Same endpoint, different staff → separate row (unique is per staff).
        var s4 = await svc.SubscribeAsync(TenantA, StaffU2, SubJson(Endpoint1), null, CancellationToken.None);
        Assert.NotEqual(s1.Id, s4.Id);
        Assert.Equal(3, await db.StaffPushSubscriptions.CountAsync());

        // Unsubscribe soft-deactivates; idempotent.
        var n = await svc.UnsubscribeAsync(TenantA, StaffU1, Endpoint1, CancellationToken.None);
        Assert.Equal(1, n);
        var deactivated = await db.StaffPushSubscriptions.SingleAsync(s => s.Id == s1.Id);
        Assert.False(deactivated.IsActive);
        var n2 = await svc.UnsubscribeAsync(TenantA, StaffU1, Endpoint1, CancellationToken.None);
        Assert.Equal(0, n2); // already inactive — idempotent
    }

    [Fact(DisplayName = "T3b: invalid subscription JSON rejected before write — no endpoint or keys")]
    public async Task T3b_Invalid_Subscription_Rejected()
    {
        using var scope = NewScope();
        var svc = scope.ServiceProvider.GetRequiredService<IStaffPushSubscriptionService>();
        await Assert.ThrowsAsync<ArgumentException>(() =>
            svc.SubscribeAsync(TenantA, StaffU1, "{\"endpoint\":\"\"}", null, CancellationToken.None));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            svc.SubscribeAsync(TenantA, StaffU1, "garbage", null, CancellationToken.None));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            svc.SubscribeAsync(TenantA, StaffU1,
                "{\"endpoint\":\"https://x/y\"}", null, CancellationToken.None)); // missing keys
        Assert.Equal(0, await Db(scope).StaffPushSubscriptions.CountAsync());
    }
}
