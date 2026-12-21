using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using VanAn.CoreHub.Infrastructure;
using VanAn.CoreHub.Infrastructure.Messaging;
using VanAn.CoreHub.Services;
using VanAn.CoreHub.Services.Priority;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Aggregates.PriorityConsentAggregate;
using VanAn.Shared.Domain.Common;
using VanAn.Shared.Services;
using VanAn.ShopERP.Controllers;
using VanAn.ShopERP.Infrastructure;
using VanAn.ShopERP.Modules.CustomerContext;
using VanAn.ShopERP.Modules.Priority;
using VanAn.ShopERP.Services.Priority;
using Xunit;

namespace VanAn.ShopERP.Tests.Priority;

/// <summary>
/// PR4B (task_pr4b §7.1–7.2, §7.4): rule engine pure tests T1–T9 + consent/service
/// tests T10–T19 + endpoint schema tests T27–T28.
/// Consent check là Gateway-authoritative (PR1B trên PG); sessions SQLite-canonical
/// nên payload internal là {tenantId, customerId} — session validate ở ShopERP.
/// </summary>
public class PriorityGuidanceTests : IDisposable
{
    private static readonly Guid TenantA = Guid.Parse("00000000-0000-0000-0000-0000000000a1");
    private static readonly Guid TenantB = Guid.Parse("00000000-0000-0000-0000-0000000000b2");
    private static readonly Guid CustomerX = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid StaffUser = Guid.Parse("33333333-3333-3333-3333-333333333333");
    private static readonly DateTime T0 = new(2026, 12, 22, 9, 0, 0, DateTimeKind.Utc);

    private readonly SqliteConnection _connection;
    private readonly ServiceProvider _sp;

    public PriorityGuidanceTests()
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
        services.AddScoped<IPreferenceLabelService, PreferenceLabelService>();
        services.AddScoped<IConsentService, FakeConsentService>();
        services.AddScoped<IPriorityGuidanceConsentService, PriorityGuidanceConsentService>();
        _sp = services.BuildServiceProvider();
        using var scope = _sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ShopERPDbContext>();
        db.Database.EnsureCreated();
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

    private ShopERPDbContext Db(IServiceScope scope)
        => scope.ServiceProvider.GetRequiredService<ShopERPDbContext>();

    // ── Test doubles ─────────────────────────────────────────────────────────

    private sealed class FakeConsentChecker : IPriorityConsentChecker
    {
        public PriorityConsentDecision Next { get; set; } = new(true, null);
        public int Calls;
        public Task<PriorityConsentDecision> CheckGuidanceConsentAsync(
            Guid tenantId, Guid customerId, CancellationToken ct = default)
        {
            Calls++;
            return Task.FromResult(Next);
        }
    }

    private sealed class FakeEligibility(bool eligible) : IPriorityStaffEligibilityService
    {
        public int Calls;
        public Task<IReadOnlyList<EligibleStaffMember>> GetEligibleStaffAsync(Guid tenantId, CancellationToken ct)
            => Task.FromResult<IReadOnlyList<EligibleStaffMember>>(Array.Empty<EligibleStaffMember>());
        public Task<bool> IsEligibleAsync(Guid tenantId, Guid staffUserId, CancellationToken ct)
        {
            Calls++;
            return Task.FromResult(eligible);
        }
    }

    private sealed class FakeAiClient : IPriorityAiGuidanceClient
    {
        public PriorityAiGuidanceResult? Next { get; set; }
        public int Calls;
        public Task<PriorityAiGuidanceResult?> AssistAsync(PriorityAiGuidanceAssistCall call, CancellationToken ct = default)
        {
            Calls++;
            return Task.FromResult(Next);
        }
    }

    /// <summary>Fake PR1B consent service — per-purpose grant map.</summary>
    private sealed class FakeConsentService : IConsentService
    {
        public readonly HashSet<(Guid Customer, ConsentPurposeKind Purpose, Guid Tenant)> Grants = new();

        public Task<ConsentDto> GrantAsync(GrantConsentCommand command, CancellationToken ct)
            => throw new NotImplementedException();
        public Task<ConsentDto> RevokeAsync(RevokeConsentCommand command, CancellationToken ct)
            => throw new NotImplementedException();
        public Task<IReadOnlyList<ConsentStatusDto>> ListCurrentAsync(Guid customerId, Guid? tenantScopeId, CancellationToken ct)
            => throw new NotImplementedException();

        public Task<ConsentDecision> CheckAsync(Guid customerId, ConsentPurposeKind purpose, Guid? requestingTenantId, CancellationToken ct)
        {
            var ok = requestingTenantId is Guid t && Grants.Contains((customerId, purpose, t));
            return Task.FromResult(new ConsentDecision(ok, ok ? "granted" : "no_consent", null, null, DateTime.UtcNow));
        }
    }

    private sealed class FakeShopFeatures(bool on = true) : IShopFeatureSettingsService
    {
        public Task<bool> IsEnabledAsync(Guid tenantId, string toggleName, CancellationToken ct = default)
            => Task.FromResult(on);
        public Task<ShopFeatureSettingsDto> GetSettingsAsync(Guid tenantId, CancellationToken ct = default)
            => Task.FromResult(new ShopFeatureSettingsDto());
        public Task<ShopFeatureSettingsDto> UpdateSettingsAsync(Guid tenantId, ShopFeatureSettingsDto settings, CancellationToken ct = default)
            => Task.FromResult(settings);
    }

    // ── Seed helpers ─────────────────────────────────────────────────────────

    private static CustomerPreferenceLabel MakeLabel(
        Guid tenantId, PreferenceKind kind, string label, string evidence = "seed",
        bool confirmed = true, bool expired = false)
    {
        var l = new CustomerPreferenceLabel(new TenantId(tenantId), CustomerX, kind, label, evidence, PreferenceProposedBy.Staff);
        if (confirmed) l.Confirm(Guid.NewGuid(), expired ? T0.AddDays(-1) : T0.AddMonths(6));
        if (expired) l.Expire();
        return l;
    }

    private static PriorityVisitSession MakeSession(Guid tenantId, Guid customerId, bool open = true)
    {
        var s = PriorityVisitSession.Create(
            new TenantId(tenantId), customerId, PriorityCheckInMethod.Qr,
            T0, TimeSpan.FromHours(4), PriorityVisitSession.BuildOpenSessionKey(tenantId, customerId));
        if (!open) s.Checkout(T0.AddHours(1));
        return s;
    }

    private static async Task SeedOrderAsync(ShopERPDbContext db, Guid tenantId, Guid customerId, string productName)
    {
        var order = Order.Create(Guid.NewGuid(), new TenantId(tenantId), customerId,
            new List<OrderItem>
            {
                OrderItem.Create(Guid.NewGuid(), new TenantId(tenantId), Guid.NewGuid(), Guid.NewGuid(), 1, 30000m, productName)
            });
        db.Orders.Add(order);
        await db.SaveChangesAsync();
    }

    private PriorityGuidanceService Svc(
        IServiceScope scope,
        FakeConsentChecker? consent = null,
        FakeEligibility? elig = null,
        FakeAiClient? ai = null,
        bool featureOn = true)
        => new(
            Db(scope),
            consent ?? new FakeConsentChecker(),
            elig ?? new FakeEligibility(true),
            scope.ServiceProvider.GetRequiredService<IPreferenceLabelService>(),
            ai,
            new FakeShopFeatures(featureOn),
            NullLogger<PriorityGuidanceService>.Instance);

    // ── T1–T9: rule engine pure ──────────────────────────────────────────────

    private static CustomerContextLabelDto Dto(PreferenceKind kind, string label, string status = "Confirmed",
        string? value = null, string evidence = "ev", DateTime? expiresAt = null)
        => new()
        {
            Id = Guid.NewGuid(), Kind = kind.ToString(), Label = label, Value = value,
            Evidence = evidence, Status = status, ProposedBy = "Staff",
            ConfirmedAt = DateTime.UtcNow, ExpiresAt = expiresAt ?? DateTime.UtcNow.AddMonths(6)
        };

    [Fact(DisplayName = "T1: empty input → empty cards")]
    public void T1_EmptyInput_NoCards()
    {
        var cards = PriorityGuidanceRuleEngine.Build(new PriorityGuidanceInput(
            Array.Empty<CustomerContextLabelDto>(), null));
        Assert.Empty(cards);
    }

    [Fact(DisplayName = "T2: confirmed preference + evidence → preference card deterministic")]
    public void T2_ConfirmedPreference_Card()
    {
        var cards = PriorityGuidanceRuleEngine.Build(new PriorityGuidanceInput(
            new[] { Dto(PreferenceKind.Like, "Ít đường", evidence: "order note") }, null));
        var card = Assert.Single(cards, c => c.Type == "preference");
        Assert.False(string.IsNullOrWhiteSpace(card.Title));
        Assert.False(string.IsNullOrWhiteSpace(card.Body));
        Assert.False(string.IsNullOrWhiteSpace(card.Reason));
        Assert.Equal("info", card.Severity);
    }

    [Fact(DisplayName = "T3: Proposed/Rejected/expired labels bị loại kể cả khi caller truyền nhầm")]
    public void T3_NonConfirmed_Filtered()
    {
        var cards = PriorityGuidanceRuleEngine.Build(new PriorityGuidanceInput(
            new[]
            {
                Dto(PreferenceKind.Like, "Proposed label", status: "Proposed"),
                Dto(PreferenceKind.Like, "Rejected label", status: "Rejected"),
                Dto(PreferenceKind.Like, "Expired label", expiresAt: DateTime.UtcNow.AddDays(-1)),
                Dto(PreferenceKind.Like, "Ok label")
            }, null));
        Assert.Single(cards, c => c.Type == "preference" && c.Body.Contains("Ok label"));
        Assert.DoesNotContain(cards, c => c.Body.Contains("Proposed label") || c.Body.Contains("Rejected label") || c.Body.Contains("Expired label"));
    }

    [Fact(DisplayName = "T4: constraint luôn sort trước preference/repeat order")]
    public void T4_Constraint_First()
    {
        var cards = PriorityGuidanceRuleEngine.Build(new PriorityGuidanceInput(
            new[] { Dto(PreferenceKind.Like, "Ngọt ít"), Dto(PreferenceKind.Constraint, "Dị ứng đậu phộng") },
            new CustomerContextOrderDto { ItemSummaries = { "Trà ×1" } }));
        Assert.Equal("constraint", cards[0].Type);
    }

    [Fact(DisplayName = "T5: constraint severity critical khi từ khoá sức khoẻ; không nằm trong upsell")]
    public void T5_Constraint_Health_Critical()
    {
        var cards = PriorityGuidanceRuleEngine.Build(new PriorityGuidanceInput(
            new[] { Dto(PreferenceKind.Constraint, "dị ứng hải sản") }, null));
        var c = Assert.Single(cards, x => x.Type == "constraint");
        Assert.Equal("critical", c.Severity);
        Assert.DoesNotContain(cards, x => x.Type == "preference" && x.Body.Contains("dị ứng"));
    }

    [Fact(DisplayName = "T6: tối đa 3 preference + 3 constraint; không duplicate")]
    public void T6_Caps()
    {
        var labels = Enumerable.Range(0, 5).Select(i => Dto(PreferenceKind.Like, $"pref{i}"))
            .Concat(Enumerable.Range(0, 5).Select(i => Dto(PreferenceKind.Constraint, $"con{i}")))
            .ToArray();
        var cards = PriorityGuidanceRuleEngine.Build(new PriorityGuidanceInput(labels, null));
        Assert.Equal(3, cards.Count(c => c.Type == "preference"));
        Assert.Equal(3, cards.Count(c => c.Type == "constraint"));
        Assert.Equal(cards.Count, cards.Select(c => c.Body).Distinct().Count());
    }

    [Fact(DisplayName = "T7: repeat order có item summary + reason; không giá tiền")]
    public void T7_RepeatOrder_NoPrice()
    {
        var order = new CustomerContextOrderDto
        {
            CreatedAt = T0.AddDays(-2),
            ItemSummaries = { "Trà sữa ×2", "Bánh ×1" },
            TotalAmount = 90000m
        };
        var cards = PriorityGuidanceRuleEngine.Build(new PriorityGuidanceInput(
            new[] { Dto(PreferenceKind.Like, "Ít đá") }, order));
        var card = Assert.Single(cards, c => c.Type == "repeat_order");
        Assert.Contains("Trà sữa", card.Body);
        Assert.False(string.IsNullOrWhiteSpace(card.Reason));
        Assert.DoesNotContain("90000", card.Body + card.Reason);
        Assert.DoesNotContain("đ", card.Body);
    }

    [Fact(DisplayName = "T8: có preference → service_sequence card; input rỗng → không có")]
    public void T8_ServiceSequence()
    {
        var cards = PriorityGuidanceRuleEngine.Build(new PriorityGuidanceInput(
            new[] { Dto(PreferenceKind.Like, "Ít đá") }, null));
        Assert.Contains(cards, c => c.Type == "service_sequence");

        var empty = PriorityGuidanceRuleEngine.Build(new PriorityGuidanceInput(
            Array.Empty<CustomerContextLabelDto>(), null));
        Assert.DoesNotContain(empty, c => c.Type == "service_sequence");
    }

    [Fact(DisplayName = "T9: không suy diễn y khoa/tài sản/thu nhập trong output")]
    public void T9_NoInference()
    {
        var cards = PriorityGuidanceRuleEngine.Build(new PriorityGuidanceInput(
            new[] { Dto(PreferenceKind.Like, "Trà detox") }, null));
        var all = string.Join(" ", cards.Select(c => c.Title + " " + c.Body + " " + c.Reason));
        foreach (var banned in new[] { "bệnh", "chẩn đoán", "thu nhập", "giàu", "nghèo", "sức khỏe yếu" })
            Assert.DoesNotContain(banned, all, StringComparison.OrdinalIgnoreCase);
    }

    // ── T10–T11: consent checker HTTP client ─────────────────────────────────

    private sealed class StubHandler(HttpStatusCode status, object? body = null) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var msg = new HttpResponseMessage(status);
            if (body is not null)
                msg.Content = JsonContent.Create(body);
            return Task.FromResult(msg);
        }
    }

    private sealed class StubFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler) { BaseAddress = new Uri("http://gateway") };
    }

    [Fact(DisplayName = "T10: consent 200 allowed=true → Allowed; false + reason map đúng")]
    public async Task T10_ConsentClient_MapsResponse()
    {
        var ok = new PriorityConsentGatewayClient(
            new StubFactory(new StubHandler(HttpStatusCode.OK, new { allowed = true, denyReason = (string?)null })),
            NullLogger<PriorityConsentGatewayClient>.Instance);
        var d1 = await ok.CheckGuidanceConsentAsync(TenantA, CustomerX);
        Assert.True(d1.Allowed);

        var deny = new PriorityConsentGatewayClient(
            new StubFactory(new StubHandler(HttpStatusCode.OK, new { allowed = false, denyReason = "missing_personalization" })),
            NullLogger<PriorityConsentGatewayClient>.Instance);
        var d2 = await deny.CheckGuidanceConsentAsync(TenantA, CustomerX);
        Assert.False(d2.Allowed);
        Assert.Equal("missing_personalization", d2.DenyReason);
    }

    [Fact(DisplayName = "T11: timeout/5xx → fail-closed unavailable, không throw")]
    public async Task T11_ConsentClient_FailClosed()
    {
        var s5xx = new PriorityConsentGatewayClient(
            new StubFactory(new StubHandler(HttpStatusCode.InternalServerError)),
            NullLogger<PriorityConsentGatewayClient>.Instance);
        var d = await s5xx.CheckGuidanceConsentAsync(TenantA, CustomerX);
        Assert.False(d.Allowed);
        Assert.Equal("unavailable", d.DenyReason);

        var broken = new PriorityConsentGatewayClient(
            new StubFactory(new StubHandler(HttpStatusCode.OK) { }),
            NullLogger<PriorityConsentGatewayClient>.Instance);
        // handler returns 200 with no body → parse fail → unavailable
        var d2 = await broken.CheckGuidanceConsentAsync(TenantA, CustomerX);
        Assert.False(d2.Allowed);
    }

    // ── T12–T14: Gateway-side consent service (CoreHub) ──────────────────────

    [Fact(DisplayName = "T13: missing PreferenceSharing → false; missing Personalization → false; cả hai → true")]
    public async Task T13_GatewayConsent_BothPurposes()
    {
        using var scope = _sp.CreateScope();
        var consents = (FakeConsentService)scope.ServiceProvider.GetRequiredService<IConsentService>();
        var svc = scope.ServiceProvider.GetRequiredService<IPriorityGuidanceConsentService>();

        var none = await svc.CheckAsync(TenantA, CustomerX, CancellationToken.None);
        Assert.False(none.Allowed);
        Assert.Equal("missing_preference_sharing", none.DenyReason);

        consents.Grants.Add((CustomerX, ConsentPurposeKind.PreferenceSharing, TenantA));
        var one = await svc.CheckAsync(TenantA, CustomerX, CancellationToken.None);
        Assert.False(one.Allowed);
        Assert.Equal("missing_personalization", one.DenyReason);

        consents.Grants.Add((CustomerX, ConsentPurposeKind.Personalization, TenantA));
        var both = await svc.CheckAsync(TenantA, CustomerX, CancellationToken.None);
        Assert.True(both.Allowed);
    }

    [Fact(DisplayName = "T14: revoke → request kế tiếp false (không positive cache)")]
    public async Task T14_GatewayConsent_NoCache()
    {
        using var scope = _sp.CreateScope();
        var consents = (FakeConsentService)scope.ServiceProvider.GetRequiredService<IConsentService>();
        consents.Grants.Add((CustomerX, ConsentPurposeKind.PreferenceSharing, TenantA));
        consents.Grants.Add((CustomerX, ConsentPurposeKind.Personalization, TenantA));
        var svc = scope.ServiceProvider.GetRequiredService<IPriorityGuidanceConsentService>();

        Assert.True((await svc.CheckAsync(TenantA, CustomerX, CancellationToken.None)).Allowed);
        consents.Grants.Remove((CustomerX, ConsentPurposeKind.Personalization, TenantA));
        var after = await svc.CheckAsync(TenantA, CustomerX, CancellationToken.None);
        Assert.False(after.Allowed);
        Assert.Equal("missing_personalization", after.DenyReason);
    }

    [Fact(DisplayName = "T31: IsAiGuidanceEnabled — ambient tenant ≠ config tenant vẫn đọc được (internal call, no JWT claim)")]
    public async Task T31_AiGuidanceFlag_AmbientTenantEmpty()
    {
        // Gateway internal endpoint (InternalApiKey, không JWT) → ambient tenant rỗng/khác
        // → global filter ẩn config nếu thiếu IgnoreQueryFilters (bug fee-preview ab7de6b4).
        using var scope = _sp.CreateScope();
        var db = Db(scope);
        var cfg = TenantPriorityConfig.Create(
            new TenantId(TenantB), ServiceFeeMode.None, null, null,
            DateTime.UtcNow.AddMinutes(-5), 1, null, null);
        cfg.SetAiGuidanceEnabled(true, null);
        db.TenantPriorityConfigs.Add(cfg);
        await db.SaveChangesAsync();

        var svc = scope.ServiceProvider.GetRequiredService<IPriorityGuidanceConsentService>();
        Assert.True(await svc.IsAiGuidanceEnabledAsync(TenantB, CancellationToken.None));
        Assert.False(await svc.IsAiGuidanceEnabledAsync(TenantA, CancellationToken.None));
    }

    // ── T15–T19: guidance service orchestration ──────────────────────────────

    private async Task<Guid> SeedSessionAsync(Guid tenantId = default, Guid? customerId = null, bool open = true)
    {
        tenantId = tenantId == default ? TenantA : tenantId;
        using var scope = _sp.CreateScope();
        var db = Db(scope);
        var s = MakeSession(tenantId, customerId ?? CustomerX, open);
        db.PriorityVisitSessions.Add(s);
        await db.SaveChangesAsync();
        return s.Id;
    }

    private async Task SeedLabelAsync(Guid tenantId, PreferenceKind kind, string label)
    {
        using var scope = _sp.CreateScope();
        var db = Db(scope);
        db.CustomerPreferenceLabels.Add(MakeLabel(tenantId, kind, label));
        await db.SaveChangesAsync();
    }

    [Fact(DisplayName = "T15: consent deny → không load labels/orders (service không chạm db.CustomerPreferenceLabels)")]
    public async Task T15_DenyConsent_NoLabelRead()
    {
        var sessionId = await SeedSessionAsync();
        var consent = new FakeConsentChecker { Next = new PriorityConsentDecision(false, "missing_personalization") };
        using var scope = _sp.CreateScope();
        var svc = Svc(scope, consent: consent);

        var r = await svc.GetForStaffAsync(StaffUser, TenantA, sessionId, includeAi: false, CancellationToken.None);
        Assert.False(r.Ok);
        Assert.Equal("missing_personalization", r.ErrorCode);
        Assert.Null(r.Response);
        Assert.Equal(1, consent.Calls);
    }

    [Fact(DisplayName = "T16: staff validator deny → không gọi consent Gateway")]
    public async Task T16_IneligibleStaff_NoConsentCall()
    {
        var sessionId = await SeedSessionAsync();
        var consent = new FakeConsentChecker();
        using var scope = _sp.CreateScope();
        var svc = Svc(scope, consent: consent, elig: new FakeEligibility(false));

        var r = await svc.GetForStaffAsync(StaffUser, TenantA, sessionId, false, CancellationToken.None);
        Assert.False(r.Ok);
        Assert.Equal("forbidden", r.ErrorCode);
        Assert.Equal(0, consent.Calls);
    }

    [Fact(DisplayName = "T17: happy path → cards, không customer PII fields trong response")]
    public async Task T17_HappyPath_NoPii()
    {
        var sessionId = await SeedSessionAsync();
        await SeedLabelAsync(TenantA, PreferenceKind.Like, "Ít đường");
        await SeedLabelAsync(TenantA, PreferenceKind.Constraint, "dị ứng sữa");
        using var scope = _sp.CreateScope();
        await SeedOrderAsync(Db(scope), TenantA, CustomerX, "Trà sữa");
        var svc = Svc(scope);

        var r = await svc.GetForStaffAsync(StaffUser, TenantA, sessionId, false, CancellationToken.None);
        Assert.True(r.Ok, r.ErrorCode);
        var resp = r.Response!;
        Assert.Equal(sessionId, resp.PrioritySessionId);
        Assert.Equal("priority-guidance-v1", resp.GuidanceVersion);
        Assert.Contains(resp.RuleCards, c => c.Type == "constraint");
        Assert.Contains(resp.RuleCards, c => c.Type == "preference");

        var json = JsonSerializer.Serialize(resp, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });
        foreach (var banned in new[] { "customerId", "phone", "email", "fullName", "staffNote" })
            Assert.DoesNotContain(banned, json, StringComparison.OrdinalIgnoreCase);
    }

    [Fact(DisplayName = "T18: order tenant khác/customer khác không dùng làm repeat order")]
    public async Task T18_OrderIsolation()
    {
        var sessionId = await SeedSessionAsync();
        using var scope = _sp.CreateScope();
        var db = Db(scope);
        // Order của customer khác cùng tenant + order tenant khác cùng customer
        await SeedOrderAsync(db, TenantA, Guid.Parse("99999999-9999-9999-9999-999999999999"), "Sai người");
        await SeedOrderAsync(db, TenantB, CustomerX, "Sai tenant");
        var svc = Svc(scope);

        var r = await svc.GetForStaffAsync(StaffUser, TenantA, sessionId, false, CancellationToken.None);
        Assert.True(r.Ok, r.ErrorCode);
        Assert.DoesNotContain(r.Response!.RuleCards, c => c.Type == "repeat_order");
    }

    [Fact(DisplayName = "T19: includeAi=false hoặc AI off → AI client không được gọi")]
    public async Task T19_AiOff_NoCall()
    {
        var sessionId = await SeedSessionAsync();
        await SeedLabelAsync(TenantA, PreferenceKind.Like, "Ít đá");
        var ai = new FakeAiClient();
        using var scope = _sp.CreateScope();
        var svc = Svc(scope, ai: ai);

        var r = await svc.GetForStaffAsync(StaffUser, TenantA, sessionId, includeAi: false, CancellationToken.None);
        Assert.True(r.Ok, r.ErrorCode);
        Assert.Equal(0, ai.Calls);
        Assert.Null(r.Response!.AiAssist);
    }

    [Fact(DisplayName = "T19b: session ended → deny session_invalid; tenant mismatch → tenant_mismatch")]
    public async Task T19b_SessionStates()
    {
        var closedId = await SeedSessionAsync(open: false);
        var otherTenantId = await SeedSessionAsync(tenantId: TenantB);
        using var scope = _sp.CreateScope();
        var svc = Svc(scope);

        var closed = await svc.GetForStaffAsync(StaffUser, TenantA, closedId, false, CancellationToken.None);
        Assert.False(closed.Ok);
        Assert.Equal("session_invalid", closed.ErrorCode);

        var mismatched = await svc.GetForStaffAsync(StaffUser, TenantA, otherTenantId, false, CancellationToken.None);
        Assert.False(mismatched.Ok);
        Assert.Equal("tenant_mismatch", mismatched.ErrorCode);
    }

    [Fact(DisplayName = "T19c: AI on + upstream unavailable → rule cards + status unavailable")]
    public async Task T19c_AiDegraded()
    {
        var sessionId = await SeedSessionAsync();
        await SeedLabelAsync(TenantA, PreferenceKind.Like, "Ít đá");
        var ai = new FakeAiClient { Next = new PriorityAiGuidanceResult("unavailable", null, null) };
        using var scope = _sp.CreateScope();
        var svc = Svc(scope, ai: ai);

        var r = await svc.GetForStaffAsync(StaffUser, TenantA, sessionId, includeAi: true, CancellationToken.None);
        Assert.True(r.Ok, r.ErrorCode);
        Assert.NotEmpty(r.Response!.RuleCards);
        Assert.Equal("unavailable", r.Response.AiAssist!.Status);
        Assert.Equal(1, ai.Calls);
    }

    // ── T27/T28: staff endpoint ──────────────────────────────────────────────

    private PriorityGuidanceController Ctrl(IServiceScope scope, IPriorityGuidanceService svc, Guid tenant, Guid staff)
    {
        var ctrl = new PriorityGuidanceController(svc);
        ctrl.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity(new[]
                {
                    new Claim("tenant_id", tenant.ToString()),
                    new Claim("sub", staff.ToString()),
                    new Claim(ClaimTypes.Role, "Staff")
                }, "test"))
            }
        };
        return ctrl;
    }

    private sealed class StubGuidanceService(PriorityGuidanceResult result) : IPriorityGuidanceService
    {
        public Task<PriorityGuidanceResult> GetForStaffAsync(Guid staffUserId, Guid tenantId, Guid sessionId, bool includeAi, CancellationToken ct)
            => Task.FromResult(result);
    }

    [Fact(DisplayName = "T27: claims thiếu → 401; service deny → status map đúng")]
    public async Task T27_Controller_ClaimsAndMapping()
    {
        using var scope = _sp.CreateScope();
        var noClaims = new PriorityGuidanceController(new StubGuidanceService(
            new PriorityGuidanceResult(false, "forbidden", null)))
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity()) }
            }
        };
        var unauth = await noClaims.Get(Guid.NewGuid(), false, CancellationToken.None);
        Assert.IsType<UnauthorizedResult>(unauth);

        var ctrl = Ctrl(scope, new StubGuidanceService(new PriorityGuidanceResult(false, "forbidden", null)), TenantA, StaffUser);
        var deny = await ctrl.Get(Guid.NewGuid(), false, CancellationToken.None);
        var obj = Assert.IsType<ObjectResult>(deny);
        Assert.Equal(403, obj.StatusCode);

        var nf = Ctrl(scope, new StubGuidanceService(new PriorityGuidanceResult(false, "session_invalid", null)), TenantA, StaffUser);
        var r = await nf.Get(Guid.NewGuid(), false, CancellationToken.None);
        Assert.Equal(404, (Assert.IsAssignableFrom<ObjectResult>(r)).StatusCode);
    }

    [Fact(DisplayName = "T28: response schema không chứa identity fields")]
    public async Task T28_ResponseSchema_NoIdentity()
    {
        var resp = new PriorityGuidanceResponse(Guid.NewGuid(),
            new[] { new PriorityGuidanceCard("preference", "t", "b", "info", "r", 1) }, null, "priority-guidance-v1");
        using var scope = _sp.CreateScope();
        var ctrl = Ctrl(scope, new StubGuidanceService(new PriorityGuidanceResult(true, null, resp)), TenantA, StaffUser);
        var ok = Assert.IsType<OkObjectResult>(await ctrl.Get(Guid.NewGuid(), false, CancellationToken.None));
        var json = JsonSerializer.Serialize(ok.Value, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });
        foreach (var banned in new[] { "customerId", "phone", "email", "fullName", "staffNote", "deviceId" })
            Assert.DoesNotContain(banned, json, StringComparison.OrdinalIgnoreCase);
    }
}
