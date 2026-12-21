using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using VanAn.CoreHub.Services;
using VanAn.CoreHub.Services.Priority;
using VanAn.CoreHub.Tests.TestInfrastructure;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Aggregates.PriorityConsentAggregate;
using VanAn.Shared.Services;
using Xunit;

namespace VanAn.Core.Tests.Priority;

/// <summary>
/// PR4A T1–T16 (task_pr4a §7.1): domain + service tests cho PriorityConciergeCallGrant
/// và PriorityConciergeCallService. Viết TRƯỚC implementation (TDD).
/// </summary>
public class PriorityConciergeCallTests
{
    private static readonly Guid TenantG = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001");
    private static readonly Guid CustomerG = Guid.Parse("bbbbbbbb-0000-0000-0000-000000000001");
    private static readonly Guid StaffG = Guid.Parse("cccccccc-0000-0000-0000-000000000001");
    private static readonly Guid ManagerG = Guid.Parse("dddddddd-0000-0000-0000-000000000001");
    private static readonly Guid SessionG = Guid.Parse("eeeeeeee-0000-0000-0000-000000000001");
    private static readonly Guid ConversationG = Guid.Parse("ffffffff-0000-0000-0000-000000000001");

    // ─────────────────────────── T1–T2: domain ───────────────────────────

    [Fact(DisplayName = "T1: Create validates ids/ttl/escalation; IsUsable before/after expiry")]
    public void T1_Create_Validates()
    {
        var now = DateTime.UtcNow;
        var tid = new TenantId(TenantG);

        Assert.Throws<ArgumentException>(() => PriorityConciergeCallGrant.Create(
            tid, Guid.Empty, ConversationG, CustomerG, CustomerG, StaffG,
            PriorityConciergeCallDirection.CustomerToStaff, PriorityConciergeCallMedia.Audio,
            0, "assigned_staff", 10, now));
        Assert.Throws<ArgumentException>(() => PriorityConciergeCallGrant.Create(
            tid, SessionG, ConversationG, CustomerG, CustomerG, Guid.Empty,
            PriorityConciergeCallDirection.CustomerToStaff, PriorityConciergeCallMedia.Audio,
            0, "assigned_staff", 10, now));
        Assert.Throws<ArgumentOutOfRangeException>(() => PriorityConciergeCallGrant.Create(
            tid, SessionG, ConversationG, CustomerG, CustomerG, StaffG,
            PriorityConciergeCallDirection.CustomerToStaff, PriorityConciergeCallMedia.Audio,
            0, "assigned_staff", 1, now)); // ttl < min
        Assert.Throws<ArgumentOutOfRangeException>(() => PriorityConciergeCallGrant.Create(
            tid, SessionG, ConversationG, CustomerG, CustomerG, StaffG,
            PriorityConciergeCallDirection.CustomerToStaff, PriorityConciergeCallMedia.Audio,
            0, "assigned_staff", 31, now)); // ttl > max
        Assert.Throws<ArgumentOutOfRangeException>(() => PriorityConciergeCallGrant.Create(
            tid, SessionG, ConversationG, CustomerG, CustomerG, StaffG,
            PriorityConciergeCallDirection.CustomerToStaff, PriorityConciergeCallMedia.Audio,
            -1, "assigned_staff", 10, now)); // escalation < 0

        var grant = PriorityConciergeCallGrant.Create(
            tid, SessionG, ConversationG, CustomerG, CustomerG, StaffG,
            PriorityConciergeCallDirection.CustomerToStaff, PriorityConciergeCallMedia.Video,
            2, "manager_owner", 10, now);

        Assert.Equal(PriorityConciergeCallGrantStatus.Active, grant.Status);
        Assert.Equal(now.AddMinutes(10), grant.ExpiresAt);
        Assert.True(grant.IsUsable(now.AddMinutes(9)));
        Assert.False(grant.IsUsable(now.AddMinutes(11)));
    }

    [Fact(DisplayName = "T2: Revoke Active→Revoked + reason; second revoke idempotent")]
    public void T2_Revoke_Idempotent()
    {
        var now = DateTime.UtcNow;
        var grant = PriorityConciergeCallGrant.Create(
            new TenantId(TenantG), SessionG, ConversationG, CustomerG, CustomerG, StaffG,
            PriorityConciergeCallDirection.CustomerToStaff, PriorityConciergeCallMedia.Audio,
            0, "on_shift", 10, now);

        grant.Revoke("user_cancel", now.AddMinutes(1));
        Assert.Equal(PriorityConciergeCallGrantStatus.Revoked, grant.Status);
        Assert.Equal("user_cancel", grant.RevokeReason);
        Assert.NotNull(grant.RevokedAt);

        var firstRevokedAt = grant.RevokedAt;
        grant.Revoke("other", now.AddMinutes(2)); // idempotent — no-op
        Assert.Equal("user_cancel", grant.RevokeReason);
        Assert.Equal(firstRevokedAt, grant.RevokedAt);
        Assert.False(grant.IsUsable(now));
    }

    // ─────────────────────── T3–T16: service ───────────────────────

    private static (PriorityConciergeCallService svc, TestContextScope scope,
        Mock<IPriorityShopInternalClient> shop, Mock<IConsentService> consents,
        Mock<IRealtimeMessagingService> messaging, Mock<IShopFeatureSettingsService> features)
        CreateService(bool priorityOn = true, bool voiceOn = true)
    {
        var scope = VanAnDbContextTestFactory.Create();
        var features = new Mock<IShopFeatureSettingsService>();
        features.Setup(f => f.IsEnabledAsync(TenantG, "Priority_Enabled", It.IsAny<CancellationToken>()))
            .ReturnsAsync(priorityOn);
        features.Setup(f => f.IsEnabledAsync(TenantG, "Voice_Call_Enabled", It.IsAny<CancellationToken>()))
            .ReturnsAsync(voiceOn);

        var consents = new Mock<IConsentService>();
        consents.Setup(c => c.CheckAsync(It.IsAny<Guid>(), It.IsAny<ConsentPurposeKind>(),
                It.IsAny<Guid?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ConsentDecision(true, "OK", null, null, DateTime.UtcNow));

        var messaging = new Mock<IRealtimeMessagingService>();
        var conversation = new Conversation(
            new TenantId(TenantG), RealtimeSubjectType.Shop, TenantG, CustomerG, TenantG);
        messaging.Setup(m => m.EnsureConversationAsync(
                It.IsAny<TenantId>(), RealtimeSubjectType.Shop, TenantG,
                It.IsAny<Guid>(), It.IsAny<Guid>(),
                It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string?>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(conversation);

        var shop = new Mock<IPriorityShopInternalClient>();
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            { ["Priority:ConciergeCallGrantTtlMinutes"] = "10" })
            .Build();

        var svc = new PriorityConciergeCallService(
            scope.Context, features.Object, consents.Object, messaging.Object,
            shop.Object, config, NullLogger<PriorityConciergeCallService>.Instance);
        return (svc, scope, shop, consents, messaging, features);
    }

    private static ConciergeRouteResult RouteOk(Guid? target = null, bool active = true)
        => new(Found: true, Active: active, CustomerId: CustomerG,
            TargetStaffUserId: target ?? StaffG, RouteReason: "assigned_staff",
            IsManagerEscalation: false, StaffEligible: true);

    [Fact(DisplayName = "T3: customer intent happy path → grant + conversation + participants")]
    public async Task T3_CustomerIntent_HappyPath()
    {
        var (svc, scope, shop, _, messaging, _) = CreateService();
        shop.Setup(s => s.ResolveRouteAsync(TenantG, SessionG, CustomerG, null, 0,
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(RouteOk());

        var result = await svc.CreateCustomerIntentAsync(CustomerG,
            new CreatePriorityCallIntentRequest(TenantG, SessionG, "audio", 0), default);

        Assert.True(result.Success);
        var dto = result.Intent!;
        Assert.Equal(StaffG, dto.TargetUserId);
        Assert.Equal("audio", dto.Media);
        Assert.Equal("priority", dto.VoiceContextType);
        Assert.Equal(dto.GrantId.ToString(), dto.VoiceContextReference);
        Assert.True(dto.ExpiresAt > DateTime.UtcNow.AddMinutes(9));

        var grant = await scope.Context.Set<PriorityConciergeCallGrant>()
            .IgnoreQueryFilters().SingleAsync();
        Assert.Equal(new TenantId(TenantG), grant.TenantId);
        Assert.Equal(SessionG, grant.PrioritySessionId);
        Assert.Equal(CustomerG, grant.CallerUserId);
        Assert.Equal(StaffG, grant.TargetUserId);
        Assert.Equal(PriorityConciergeCallDirection.CustomerToStaff, grant.Direction);
        Assert.Equal("assigned_staff", grant.RouteReason);

        messaging.Verify(m => m.EnsureParticipantAsync(
            It.IsAny<Conversation>(), StaffG, RealtimeParticipantRole.Shop,
            It.IsAny<CancellationToken>()), Times.Once);
        messaging.Verify(m => m.EnsureParticipantAsync(
            It.IsAny<Conversation>(), CustomerG, RealtimeParticipantRole.Customer,
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact(DisplayName = "T4: idempotency — same session/media/level → single grant")]
    public async Task T4_Idempotent_Grant()
    {
        var (svc, scope, shop, _, _, _) = CreateService();
        shop.Setup(s => s.ResolveRouteAsync(It.IsAny<Guid>(), It.IsAny<Guid>(),
                It.IsAny<Guid?>(), It.IsAny<Guid?>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(RouteOk());

        var req = new CreatePriorityCallIntentRequest(TenantG, SessionG, "audio", 0, "idem-1");
        var r1 = await svc.CreateCustomerIntentAsync(CustomerG, req, default);
        var r2 = await svc.CreateCustomerIntentAsync(CustomerG, req, default);

        Assert.True(r1.Success && r2.Success);
        Assert.Equal(r1.Intent!.GrantId, r2.Intent!.GrantId);
        Assert.Equal(1, await scope.Context.Set<PriorityConciergeCallGrant>()
            .IgnoreQueryFilters().CountAsync());
    }

    [Fact(DisplayName = "T5: concurrent intents same session → exactly 1 grant, same grantId")]
    public async Task T5_Concurrent_Single_Grant()
    {
        var (svc, scope, shop, _, _, _) = CreateService();
        shop.Setup(s => s.ResolveRouteAsync(It.IsAny<Guid>(), It.IsAny<Guid>(),
                It.IsAny<Guid?>(), It.IsAny<Guid?>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(RouteOk());

        var req = new CreatePriorityCallIntentRequest(TenantG, SessionG, "audio", 0);
        var results = await Task.WhenAll(
            svc.CreateCustomerIntentAsync(CustomerG, req, default),
            svc.CreateCustomerIntentAsync(CustomerG, req, default));

        Assert.True(results[0].Success && results[1].Success);
        Assert.Equal(results[0].Intent!.GrantId, results[1].Intent!.GrantId);
        Assert.Equal(1, await scope.Context.Set<PriorityConciergeCallGrant>()
            .IgnoreQueryFilters().CountAsync(g => g.Status == PriorityConciergeCallGrantStatus.Active));
    }

    [Fact(DisplayName = "T6: session owned by another customer → Forbidden, no grant")]
    public async Task T6_Wrong_Owner_Forbidden()
    {
        var (svc, scope, shop, _, _, _) = CreateService();
        shop.Setup(s => s.ResolveRouteAsync(It.IsAny<Guid>(), It.IsAny<Guid>(),
                It.IsAny<Guid?>(), It.IsAny<Guid?>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ConciergeRouteResult(false, false, null, null, null, false, false)); // ShopERP rejects ownership

        var result = await svc.CreateCustomerIntentAsync(Guid.NewGuid(),
            new CreatePriorityCallIntentRequest(TenantG, SessionG, "audio", 0), default);

        Assert.False(result.Success);
        Assert.Equal(PriorityConciergeIntentError.SessionNotFound, result.Error);
        Assert.Empty(await scope.Context.Set<PriorityConciergeCallGrant>()
            .IgnoreQueryFilters().ToListAsync());
    }

    [Fact(DisplayName = "T7: closed/expired session → SessionInactive, no grant")]
    public async Task T7_Session_Inactive()
    {
        var (svc, scope, shop, _, _, _) = CreateService();
        shop.Setup(s => s.ResolveRouteAsync(It.IsAny<Guid>(), It.IsAny<Guid>(),
                It.IsAny<Guid?>(), It.IsAny<Guid?>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ConciergeRouteResult(true, false, CustomerG, null, null, false, false));

        var result = await svc.CreateCustomerIntentAsync(CustomerG,
            new CreatePriorityCallIntentRequest(TenantG, SessionG, "audio", 0), default);

        Assert.False(result.Success);
        Assert.Equal(PriorityConciergeIntentError.SessionInactive, result.Error);
    }

    [Fact(DisplayName = "T8: routing returns null target → NoEligibleStaff, no arbitrary fallback")]
    public async Task T8_No_Eligible_Staff()
    {
        var (svc, scope, shop, _, _, _) = CreateService();
        shop.Setup(s => s.ResolveRouteAsync(It.IsAny<Guid>(), It.IsAny<Guid>(),
                It.IsAny<Guid?>(), It.IsAny<Guid?>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ConciergeRouteResult(true, true, CustomerG, null, null, false, false));

        var result = await svc.CreateCustomerIntentAsync(CustomerG,
            new CreatePriorityCallIntentRequest(TenantG, SessionG, "video", 0), default);

        Assert.False(result.Success);
        Assert.Equal(PriorityConciergeIntentError.NoEligibleStaff, result.Error);
        Assert.Empty(await scope.Context.Set<PriorityConciergeCallGrant>()
            .IgnoreQueryFilters().ToListAsync());
    }

    [Fact(DisplayName = "T9: escalation level forwarded to routing service verbatim")]
    public async Task T9_Escalation_Forwarded()
    {
        var (svc, _, shop, _, _, _) = CreateService();
        shop.Setup(s => s.ResolveRouteAsync(It.IsAny<Guid>(), It.IsAny<Guid>(),
                It.IsAny<Guid?>(), It.IsAny<Guid?>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ConciergeRouteResult(true, true, CustomerG, ManagerG,
                "manager_owner", true, true));

        await svc.CreateCustomerIntentAsync(CustomerG,
            new CreatePriorityCallIntentRequest(TenantG, SessionG, "audio", 2), default);

        shop.Verify(s => s.ResolveRouteAsync(TenantG, SessionG, CustomerG, null, 2,
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact(DisplayName = "T10: participants ensured — caller + target, no duplicates on retry")]
    public async Task T10_Participants_No_Duplicates()
    {
        var (svc, _, shop, _, messaging, _) = CreateService();
        shop.Setup(s => s.ResolveRouteAsync(It.IsAny<Guid>(), It.IsAny<Guid>(),
                It.IsAny<Guid?>(), It.IsAny<Guid?>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(RouteOk());

        var req = new CreatePriorityCallIntentRequest(TenantG, SessionG, "audio", 0);
        await svc.CreateCustomerIntentAsync(CustomerG, req, default);
        await svc.CreateCustomerIntentAsync(CustomerG, req, default); // idempotent → no re-ensure

        messaging.Verify(m => m.EnsureParticipantAsync(It.IsAny<Conversation>(), StaffG,
            RealtimeParticipantRole.Shop, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact(DisplayName = "T11: consent Presence revoked → Forbidden fail-closed")]
    public async Task T11_Consent_Revoked_Denied()
    {
        var (svc, scope, shop, consents, _, _) = CreateService();
        shop.Setup(s => s.ResolveRouteAsync(It.IsAny<Guid>(), It.IsAny<Guid>(),
                It.IsAny<Guid?>(), It.IsAny<Guid?>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(RouteOk());
        consents.Setup(c => c.CheckAsync(CustomerG, ConsentPurposeKind.Presence, TenantG,
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ConsentDecision(false, "CONSENT_REVOKED", null, null, DateTime.UtcNow));

        var result = await svc.CreateCustomerIntentAsync(CustomerG,
            new CreatePriorityCallIntentRequest(TenantG, SessionG, "audio", 0), default);

        Assert.False(result.Success);
        Assert.Equal(PriorityConciergeIntentError.Forbidden, result.Error);
        Assert.Empty(await scope.Context.Set<PriorityConciergeCallGrant>()
            .IgnoreQueryFilters().ToListAsync());
    }

    [Fact(DisplayName = "T12: staff intent happy path — target=customer, direction StaffToCustomer")]
    public async Task T12_StaffIntent_HappyPath()
    {
        var (svc, scope, shop, consents, messaging, _) = CreateService();
        shop.Setup(s => s.ResolveRouteAsync(TenantG, SessionG, null, StaffG, 0,
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ConciergeRouteResult(true, true, CustomerG, null, null, false, true));
        consents.Setup(c => c.CheckAsync(CustomerG, ConsentPurposeKind.ProactiveCommunications,
                TenantG, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ConsentDecision(true, "OK", null, null, DateTime.UtcNow));

        var result = await svc.CreateStaffIntentAsync(StaffG, TenantG,
            new CreatePriorityStaffCallIntentRequest(SessionG, "video"), default);

        Assert.True(result.Success);
        var grant = await scope.Context.Set<PriorityConciergeCallGrant>()
            .IgnoreQueryFilters().SingleAsync();
        Assert.Equal(PriorityConciergeCallDirection.StaffToCustomer, grant.Direction);
        Assert.Equal(StaffG, grant.CallerUserId);
        Assert.Equal(CustomerG, grant.TargetUserId);
        Assert.Equal(PriorityConciergeCallMedia.Video, grant.Media);
        Assert.Equal(0, grant.EscalationLevel);

        messaging.Verify(m => m.EnsureParticipantAsync(It.IsAny<Conversation>(), CustomerG,
            RealtimeParticipantRole.Customer, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact(DisplayName = "T13: staff intent without ProactiveCommunications → Forbidden")]
    public async Task T13_StaffIntent_No_Consent()
    {
        var (svc, scope, shop, consents, messaging, _) = CreateService();
        shop.Setup(s => s.ResolveRouteAsync(It.IsAny<Guid>(), It.IsAny<Guid>(),
                It.IsAny<Guid?>(), It.IsAny<Guid?>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ConciergeRouteResult(true, true, CustomerG, null, null, false, true));
        consents.Setup(c => c.CheckAsync(CustomerG, ConsentPurposeKind.ProactiveCommunications,
                TenantG, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ConsentDecision(false, "NO_CONSENT", null, null, DateTime.UtcNow));

        var result = await svc.CreateStaffIntentAsync(StaffG, TenantG,
            new CreatePriorityStaffCallIntentRequest(SessionG, "audio"), default);

        Assert.False(result.Success);
        Assert.Equal(PriorityConciergeIntentError.Forbidden, result.Error);
        Assert.Empty(await scope.Context.Set<PriorityConciergeCallGrant>()
            .IgnoreQueryFilters().ToListAsync());
        messaging.Verify(m => m.EnsureParticipantAsync(It.IsAny<Conversation>(),
            It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact(DisplayName = "T14: staff not eligible (off-shift/no permission) → Forbidden")]
    public async Task T14_Staff_Not_Eligible()
    {
        var (svc, _, shop, _, _, _) = CreateService();
        shop.Setup(s => s.ResolveRouteAsync(It.IsAny<Guid>(), It.IsAny<Guid>(),
                It.IsAny<Guid?>(), It.IsAny<Guid?>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ConciergeRouteResult(true, true, CustomerG, null, null, false, false));

        var result = await svc.CreateStaffIntentAsync(StaffG, TenantG,
            new CreatePriorityStaffCallIntentRequest(SessionG, "audio"), default);

        Assert.False(result.Success);
        Assert.Equal(PriorityConciergeIntentError.Forbidden, result.Error);
    }

    [Fact(DisplayName = "T15: session end → active grants revoked; repeat idempotent")]
    public async Task T15_Session_End_Revokes()
    {
        var (svc, scope, shop, _, _, _) = CreateService();
        shop.Setup(s => s.ResolveRouteAsync(It.IsAny<Guid>(), It.IsAny<Guid>(),
                It.IsAny<Guid?>(), It.IsAny<Guid?>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(RouteOk());

        await svc.CreateCustomerIntentAsync(CustomerG,
            new CreatePriorityCallIntentRequest(TenantG, SessionG, "audio", 0), default);

        var revoked = await svc.RevokeForSessionEndAsync(TenantG, SessionG, "session_ended", default);
        Assert.Equal(1, revoked);

        var grant = await scope.Context.Set<PriorityConciergeCallGrant>()
            .IgnoreQueryFilters().SingleAsync();
        Assert.Equal(PriorityConciergeCallGrantStatus.Revoked, grant.Status);
        Assert.Equal("session_ended", grant.RevokeReason);

        Assert.Equal(0, await svc.RevokeForSessionEndAsync(TenantG, SessionG, "session_ended", default));
    }

    [Fact(DisplayName = "T16: ConsentRevoked → grants revoked for that customer+purpose")]
    public async Task T16_Consent_Revoked_Revokes_Grants()
    {
        var (svc, scope, shop, consents, _, _) = CreateService();
        shop.Setup(s => s.ResolveRouteAsync(It.IsAny<Guid>(), It.IsAny<Guid>(),
                It.IsAny<Guid?>(), It.IsAny<Guid?>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(RouteOk());

        await svc.CreateCustomerIntentAsync(CustomerG,
            new CreatePriorityCallIntentRequest(TenantG, SessionG, "audio", 0), default);

        // Presence revoke → customer-initiated grants die.
        var n = await svc.RevokeForCustomerConsentAsync(CustomerG, ConsentPurposeKind.Presence,
            "consent_revoked", default);
        Assert.Equal(1, n);

        var grant = await scope.Context.Set<PriorityConciergeCallGrant>()
            .IgnoreQueryFilters().SingleAsync();
        Assert.Equal(PriorityConciergeCallGrantStatus.Revoked, grant.Status);

        // Idempotent retry → 0.
        Assert.Equal(0, await svc.RevokeForCustomerConsentAsync(
            CustomerG, ConsentPurposeKind.Presence, "consent_revoked", default));
    }

    [Fact(DisplayName = "T16b: feature flags OFF → FeatureDisabled (no endpoint behavior)")]
    public async Task T16b_Flags_Off()
    {
        var (svc, _, shop, _, _, _) = CreateService(priorityOn: false);
        var result = await svc.CreateCustomerIntentAsync(CustomerG,
            new CreatePriorityCallIntentRequest(TenantG, SessionG, "audio", 0), default);

        Assert.False(result.Success);
        Assert.Equal(PriorityConciergeIntentError.FeatureDisabled, result.Error);
        shop.Verify(s => s.ResolveRouteAsync(It.IsAny<Guid>(), It.IsAny<Guid>(),
            It.IsAny<Guid?>(), It.IsAny<Guid?>(), It.IsAny<int>(),
            It.IsAny<CancellationToken>()), Times.Never);
    }
}
