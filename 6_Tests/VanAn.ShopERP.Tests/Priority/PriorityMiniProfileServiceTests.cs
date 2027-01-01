using System.Net;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using VanAn.CoreHub.Infrastructure;
using VanAn.CoreHub.Infrastructure.Messaging;
using VanAn.ShopERP.Infrastructure;
using VanAn.ShopERP.Modules.CustomerContext;
using VanAn.ShopERP.Modules.Priority;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Common;
using Xunit;

namespace VanAn.ShopERP.Tests.Priority;

/// <summary>
/// PR2B (task_pr2b §4.5/§6): server-side mini-profile composer — T13–T19.
/// Access decision = allowedCategories from PR1B shared-profile ONLY (fail-closed).
/// T13 no BasicProfile → generic name. T14 preferred+salutation via CanDisplayPreferredName.
/// T15 invalid NameSource → canonical fallback. T16/T17 preferences matrix. T18/T19
/// ContactInfo/VisitHistory gate + explicit visitHistoryPurpose on the enforcement request.
/// </summary>
public class PriorityMiniProfileServiceTests : IDisposable
{
    private static readonly Guid TenantA = Guid.Parse("00000000-0000-0000-0000-0000000000a1");
    private static readonly Guid TenantB = Guid.Parse("00000000-0000-0000-0000-0000000000b2");
    private static readonly Guid CustomerX = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid StaffU1 = Guid.Parse("33333333-3333-3333-3333-333333333301");
    private static readonly DateTime T0 = new(2026, 12, 17, 9, 0, 0, DateTimeKind.Utc);

    private readonly SqliteConnection _connection;
    private readonly ServiceProvider _sp;
    private readonly StubSharedProfileClient _profileClient = new();

    /// <summary>Deterministic stub — set Result to shape the access decision per test.</summary>
    private sealed class StubSharedProfileClient : IPrioritySharedProfileClient
    {
        public SharedProfileResult? Result { get; set; }
        public (Guid CustomerId, Guid TenantId)? LastCall { get; private set; }
        public Task<SharedProfileResult?> GetAsync(Guid customerId, Guid accessorTenantId, Guid? actorUserId, CancellationToken ct)
        {
            LastCall = (customerId, accessorTenantId);
            LastActorUserId = actorUserId;
            return Task.FromResult(Result);
        }

        public Guid? LastActorUserId { get; private set; }
    }

    public PriorityMiniProfileServiceTests()
    {
        _connection = new SqliteConnection($"DataSource=test_{Guid.NewGuid()};Mode=Memory;Cache=Shared;Foreign Keys=False");
        _connection.Open();
        var ef = new ServiceCollection().AddEntityFrameworkSqlite().BuildServiceProvider();
        var services = new ServiceCollection();
        services.AddSingleton(typeof(Microsoft.Extensions.Logging.ILogger<>), typeof(NullLogger<>));
        services.AddSingleton<ITenantProvider>(new TestTenantProvider());
        services.AddDbContext<ShopERPDbContext>(o => o.UseInternalServiceProvider(ef).UseSqlite(_connection));
        services.AddScoped<IVanAnDbContext>(sp => sp.GetRequiredService<ShopERPDbContext>());
        services.AddScoped<IOutboxRepository, OutboxRepository>();
        services.AddSingleton<IPrioritySharedProfileClient>(_ => _profileClient);
        services.AddScoped<IPriorityMiniProfileService, PriorityMiniProfileService>();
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

    private IServiceScope NewScope() => _sp.CreateScope();

    private static ShopERPDbContext Db(IServiceScope scope)
        => scope.ServiceProvider.GetRequiredService<ShopERPDbContext>();

    private async Task<Guid> SeedSessionAsync(IServiceScope scope, Guid? customerId = null, Guid? tenantId = null)
    {
        var db = Db(scope);
        var session = PriorityVisitSession.Create(
            new TenantId(tenantId ?? TenantA), customerId ?? CustomerX,
            PriorityCheckInMethod.Qr, T0, TimeSpan.FromHours(4), "key");
        db.PriorityVisitSessions.Add(session);
        await db.SaveChangesAsync();
        return session.Id;
    }

    private static Customer SeedLocalCustomer(
        ShopERPDbContext db, Guid customerId,
        string? preferredName = null, string? salutation = null, CustomerNameSource? source = null)
    {
        var c = new Customer(new TenantId(TenantA), "Nguyen Van X", "0900000000");
        // Deterministic identity for the session's logical customer ref.
        typeof(Customer).GetProperty(nameof(Customer.Id))!.SetValue(c, customerId);
        if (preferredName is not null)
            c.SetPreferredName(preferredName, salutation, source ?? CustomerNameSource.Customer);
        db.Customers.Add(c);
        return c;
    }

    private static SharedProfileResult ProfileWith(
        string[] allowed,
        SharedBasicProfileData? basic = null,
        SharedLoyaltySummaryData? loyalty = null)
        => new(basic, loyalty, allowed, Array.Empty<string>());

    private static readonly JsonSerializerOptions CamelNullFree = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull
    };

    // ── T13: no BasicProfile grant → generic ─────────────────────────────────

    [Fact(DisplayName = "T13: no BasicProfile in allowedCategories → generic displayName, no name/phone keys; audit outbox enqueued")]
    public async Task T13_No_BasicProfile_Generic()
    {
        using var scope = NewScope();
        var db = Db(scope);
        var sessionId = await SeedSessionAsync(scope);
        SeedLocalCustomer(db, CustomerX, "Hùng", "anh", CustomerNameSource.Customer);
        await db.SaveChangesAsync();

        // Deny-style response: empty allowed categories (also covers 404/503 via null Result below).
        _profileClient.Result = ProfileWith(new[] { "LoyaltySummary" },
            basic: null, loyalty: new SharedLoyaltySummaryData(120, "Gold"));

        var svc = scope.ServiceProvider.GetRequiredService<IPriorityMiniProfileService>();
        var profile = await svc.BuildAsync(TenantA, sessionId, StaffU1, CancellationToken.None);

        Assert.NotNull(profile);
        Assert.Equal("Khách Priority", profile!.DisplayName);
        Assert.Null(profile.Salutation);
        Assert.Empty(profile.Preferences);

        var json = JsonSerializer.Serialize(profile, CamelNullFree);
        Assert.DoesNotContain("fullName", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("preferredName", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("phone", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("customerId", json, StringComparison.OrdinalIgnoreCase);

        // Enforcement call made with session's customer + current tenant.
        Assert.Equal((CustomerX, TenantA), _profileClient.LastCall);

        // T13b variant: enforcement unavailable (null) → same fail-closed generic.
        _profileClient.Result = null;
        var denied = await svc.BuildAsync(TenantA, sessionId, StaffU1, CancellationToken.None);
        Assert.Equal("Khách Priority", denied!.DisplayName);
        Assert.Null(denied.LoyaltyTier); // 404/503 → nothing shared at all

        // Access audit hook: PriorityProfileViewed outbox event enqueued.
        Assert.True(await db.OutboxMessages.IgnoreQueryFilters()
            .AnyAsync(m => m.EventType == EventTypes.PriorityProfileViewed));
    }

    // ── T14: BasicProfile + local preferred name ─────────────────────────────

    [Fact(DisplayName = "T14: BasicProfile grant + local CanDisplayPreferredName → salutation+preferred shown; LoyaltySummary → tier/points")]
    public async Task T14_BasicProfile_Preferred()
    {
        using var scope = NewScope();
        var db = Db(scope);
        var sessionId = await SeedSessionAsync(scope);
        SeedLocalCustomer(db, CustomerX, "Hùng", "anh", CustomerNameSource.Customer);
        await db.SaveChangesAsync();

        _profileClient.Result = ProfileWith(
            new[] { "BasicProfile", "LoyaltySummary" },
            basic: new SharedBasicProfileData("Nguyen Van X", "X", null, "Gold", "Full"),
            loyalty: new SharedLoyaltySummaryData(240, "Gold"));

        var svc = scope.ServiceProvider.GetRequiredService<IPriorityMiniProfileService>();
        var profile = await svc.BuildAsync(TenantA, sessionId, StaffU1, CancellationToken.None);

        Assert.Equal("Hùng", profile!.DisplayName);   // local preferred wins (INV-01 ok)
        Assert.Equal("anh", profile.Salutation);
        Assert.Equal("Gold", profile.LoyaltyTier);
        Assert.Equal(240, profile.LoyaltyPoints);
    }

    // ── T15: invalid NameSource → canonical fallback ─────────────────────────

    [Fact(DisplayName = "T15: local PreferredName with invalid NameSource → falls back to canonical basicProfile.preferredName")]
    public async Task T15_Invalid_NameSource_Fallback()
    {
        using var scope = NewScope();
        var db = Db(scope);
        var sessionId = await SeedSessionAsync(scope);
        // NameSource.Imported → CanDisplayPreferredName == false (INV-01).
        SeedLocalCustomer(db, CustomerX, "Tên Bị Khóa", "anh", CustomerNameSource.Imported);
        await db.SaveChangesAsync();

        _profileClient.Result = ProfileWith(
            new[] { "BasicProfile" },
            basic: new SharedBasicProfileData("Nguyen Van X", "Hùng", "anh", null, null));

        var svc = scope.ServiceProvider.GetRequiredService<IPriorityMiniProfileService>();
        var profile = await svc.BuildAsync(TenantA, sessionId, StaffU1, CancellationToken.None);

        Assert.Equal("Hùng", profile!.DisplayName);   // canonical preferred — NOT local restricted name
        Assert.Equal("anh", profile.Salutation);
    }

    // ── T16: preferences gate + enforcement failure ──────────────────────────

    [Fact(DisplayName = "T16: Preferences not in allowedCategories → empty prefs; enforcement null → empty + generic")]
    public async Task T16_Preferences_Gated()
    {
        using var scope = NewScope();
        var db = Db(scope);
        var sessionId = await SeedSessionAsync(scope);
        SeedLocalCustomer(db, CustomerX, "Hùng", "anh", CustomerNameSource.Customer);
        db.CustomerPreferenceLabels.Add(new CustomerPreferenceLabel(
            new TenantId(TenantA), CustomerX, PreferenceKind.Like, "Trà đào", "evidence", PreferenceProposedBy.Staff));
        foreach (var l in db.CustomerPreferenceLabels.Local) l.Confirm(StaffU1);
        await db.SaveChangesAsync();

        // BasicProfile allowed but Preferences not → name visible, prefs empty.
        _profileClient.Result = ProfileWith(
            new[] { "BasicProfile" },
            basic: new SharedBasicProfileData(null, "Hùng", "anh", null, null));

        var svc = scope.ServiceProvider.GetRequiredService<IPriorityMiniProfileService>();
        var profile = await svc.BuildAsync(TenantA, sessionId, StaffU1, CancellationToken.None);
        Assert.Equal("Hùng", profile!.DisplayName);
        Assert.Empty(profile.Preferences);

        // Enforcement down → generic + no prefs (fail-closed).
        _profileClient.Result = null;
        var denied = await svc.BuildAsync(TenantA, sessionId, StaffU1, CancellationToken.None);
        Assert.Equal("Khách Priority", denied!.DisplayName);
        Assert.Empty(denied.Preferences);
    }

    // ── T17: local preference labels via grant ───────────────────────────────

    [Fact(DisplayName = "T17: Preferences in allowedCategories (no canonical payload) → local Confirmed labels, Constraint first, max 5")]
    public async Task T17_Local_Preference_Labels()
    {
        using var scope = NewScope();
        var db = Db(scope);
        var sessionId = await SeedSessionAsync(scope);
        var labels = new[]
        {
            (PreferenceKind.Like, "Trà đào", PreferenceLabelStatus.Confirmed),
            (PreferenceKind.Dislike, "Hành", PreferenceLabelStatus.Confirmed),
            (PreferenceKind.Constraint, "Dị ứng đậu phộng", PreferenceLabelStatus.Confirmed),
            (PreferenceKind.Like, "Nhạc acoustic", PreferenceLabelStatus.Confirmed),
            (PreferenceKind.Like, "Ghế cửa sổ", PreferenceLabelStatus.Confirmed),
            (PreferenceKind.Like, "Ít đường", PreferenceLabelStatus.Confirmed),
            (PreferenceKind.Like, "Proposed — hidden", PreferenceLabelStatus.Proposed),
            (PreferenceKind.Like, "Rejected — hidden", PreferenceLabelStatus.Rejected),
        };
        foreach (var (kind, label, status) in labels)
        {
            var l = new CustomerPreferenceLabel(
                new TenantId(TenantA), CustomerX, kind, label, "evidence", PreferenceProposedBy.Staff);
            if (status == PreferenceLabelStatus.Confirmed) l.Confirm(StaffU1);
            else if (status == PreferenceLabelStatus.Rejected) l.Reject(StaffU1);
            db.CustomerPreferenceLabels.Add(l);
        }
        await db.SaveChangesAsync();

        _profileClient.Result = ProfileWith(new[] { "Preferences", "BasicProfile" },
            basic: new SharedBasicProfileData(null, "Hùng", "anh", null, null));

        var svc = scope.ServiceProvider.GetRequiredService<IPriorityMiniProfileService>();
        var profile = await svc.BuildAsync(TenantA, sessionId, StaffU1, CancellationToken.None);

        Assert.Equal(5, profile!.Preferences.Count); // 6 confirmed → capped at 5
        Assert.Equal("Dị ứng đậu phộng", profile.Preferences[0].Label); // Constraint first
        Assert.Equal("Constraint", profile.Preferences[0].Kind);
        Assert.DoesNotContain(profile.Preferences, p => p.Label.Contains("hidden"));
        Assert.All(profile.Preferences.Skip(1), p => Assert.NotEqual("Constraint", p.Kind));
    }

    // ── T18: ContactInfo never projected ─────────────────────────────────────

    [Fact(DisplayName = "T18: even with ContactInfo allowed, serialized profile exposes no phone/contactInfo keys (OQ-2 MVP)")]
    public async Task T18_No_Phone_Keys()
    {
        using var scope = NewScope();
        var sessionId = await SeedSessionAsync(scope);
        _profileClient.Result = ProfileWith(
            new[] { "BasicProfile", "ContactInfo" },
            basic: new SharedBasicProfileData(null, "Hùng", "anh", null, null));

        var svc = scope.ServiceProvider.GetRequiredService<IPriorityMiniProfileService>();
        var profile = await svc.BuildAsync(TenantA, sessionId, StaffU1, CancellationToken.None);

        var json = JsonSerializer.Serialize(profile, CamelNullFree);
        Assert.DoesNotContain("phone", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("email", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("contactInfo", json, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("Hùng", profile!.DisplayName);
    }

    // ── T19: VisitHistory gate + explicit purpose on request ─────────────────

    [Fact(DisplayName = "T19: VisitHistory grant → local visit aggregates; no grant → keys absent; request sends visitHistoryPurpose=Presence")]
    public async Task T19_VisitHistory_Gate()
    {
        using var scope = NewScope();
        var db = Db(scope);
        var sessionId = await SeedSessionAsync(scope);
        db.StoreVisitEvents.Add(new StoreVisitEvent(
            new TenantId(TenantA), VisitSource.Qr, VisitConfidence.Confirmed,
            $"d1-{Guid.NewGuid():N}", T0.AddDays(-3), customerId: CustomerX));
        db.StoreVisitEvents.Add(new StoreVisitEvent(
            new TenantId(TenantA), VisitSource.Qr, VisitConfidence.Confirmed,
            $"d2-{Guid.NewGuid():N}", T0.AddDays(-1), customerId: CustomerX));
        // Different tenant's visit — must not leak into tenant A aggregate.
        db.StoreVisitEvents.Add(new StoreVisitEvent(
            new TenantId(TenantB), VisitSource.Qr, VisitConfidence.Confirmed,
            $"d3-{Guid.NewGuid():N}", T0.AddDays(-2), customerId: CustomerX));
        await db.SaveChangesAsync();

        var svc = scope.ServiceProvider.GetRequiredService<IPriorityMiniProfileService>();

        // Granted → aggregates present (tenant-scoped: 2, not 3).
        _profileClient.Result = ProfileWith(new[] { "VisitHistory", "BasicProfile" },
            basic: new SharedBasicProfileData(null, "Hùng", "anh", null, null));
        var granted = await svc.BuildAsync(TenantA, sessionId, StaffU1, CancellationToken.None);
        Assert.Equal(2, granted!.VisitCount);
        Assert.Equal(T0.AddDays(-1), granted.LastVisitAt);

        // Not granted → null + keys absent in JSON.
        _profileClient.Result = ProfileWith(new[] { "BasicProfile" },
            basic: new SharedBasicProfileData(null, "Hùng", "anh", null, null));
        var denied = await svc.BuildAsync(TenantA, sessionId, StaffU1, CancellationToken.None);
        Assert.Null(denied!.VisitCount);
        Assert.Null(denied.LastVisitAt);
        var json = JsonSerializer.Serialize(denied, CamelNullFree);
        Assert.DoesNotContain("visitCount", json);
        Assert.DoesNotContain("lastVisitAt", json);
    }

    [Fact(DisplayName = "T19b: shared-profile HTTP client requests categories WITH visitHistoryPurpose=Presence")]
    public async Task T19b_Client_Sends_Explicit_Purpose()
    {
        var handler = new CaptureHandler();
        var httpClient = new HttpClient(handler) { BaseAddress = new Uri("http://gateway.test") };
        var factory = new Mock<IHttpClientFactory>();
        factory.Setup(f => f.CreateClient("GatewayInternal")).Returns(httpClient);

        var client = new PrioritySharedProfileClient(
            factory.Object, NullLogger<PrioritySharedProfileClient>.Instance);
        await client.GetAsync(CustomerX, TenantA, null, CancellationToken.None);

        var uri = handler.LastRequest!.RequestUri!.ToString();
        Assert.Contains($"customerId={CustomerX}", uri);
        Assert.Contains($"accessorTenantId={TenantA}", uri);
        Assert.Contains("VisitHistory", uri);
        Assert.Contains("visitHistoryPurpose=Presence", uri);
    }

    [Fact(DisplayName = "PV1-T11: shared-profile client forwards actorUserId when provided")]
    public async Task PV1_Client_Forwards_ActorUserId()
    {
        var handler = new CaptureHandler();
        var httpClient = new HttpClient(handler) { BaseAddress = new Uri("http://gateway.test") };
        var factory = new Mock<IHttpClientFactory>();
        factory.Setup(f => f.CreateClient("GatewayInternal")).Returns(httpClient);

        var client = new PrioritySharedProfileClient(
            factory.Object, NullLogger<PrioritySharedProfileClient>.Instance);
        await client.GetAsync(CustomerX, TenantA, StaffU1, CancellationToken.None);

        var uri = handler.LastRequest!.RequestUri!.ToString();
        Assert.Contains($"actorUserId={StaffU1}", uri);
    }

    private sealed class CaptureHandler : HttpMessageHandler
    {
        public HttpRequestMessage? LastRequest { get; private set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            LastRequest = request;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    "{\"customerId\":\"" + Guid.NewGuid() + "\",\"allowedCategories\":[],\"redactedCategories\":[]}")
            });
        }
    }

    // ── tenant isolation on the session lookup itself ────────────────────────

    [Fact(DisplayName = "T-safety: session in tenant B not readable via tenant A (fail-closed, no oracle)")]
    public async Task T20ish_Session_Tenant_Scoped()
    {
        using var scope = NewScope();
        var sessionIdB = await SeedSessionAsync(scope, tenantId: TenantB);
        _profileClient.Result = ProfileWith(new[] { "BasicProfile" },
            basic: new SharedBasicProfileData(null, "Hùng", "anh", null, null));

        var svc = scope.ServiceProvider.GetRequiredService<IPriorityMiniProfileService>();
        var profile = await svc.BuildAsync(TenantA, sessionIdB, StaffU1, CancellationToken.None);
        Assert.Null(profile); // tenant B session invisible to tenant A
    }
}
