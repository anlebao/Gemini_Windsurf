using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using VanAn.CoreHub.Infrastructure;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Aggregates.PriorityConsentAggregate;
using VanAn.Shared.Services;

namespace VanAn.CoreHub.Services.Priority;

/// <summary>PR4A §4.3: intent response — opaque ids only, no PII.</summary>
public sealed record PriorityConciergeIntentDto(
    Guid GrantId,
    Guid TargetUserId,
    string Media,
    DateTime ExpiresAt,
    Guid ConversationId,
    string SubjectType,
    Guid SubjectId,
    Guid PeerId,
    string VoiceContextType,
    string VoiceContextReference);

public enum PriorityConciergeIntentError
{
    None = 0,
    FeatureDisabled = 1,
    SessionNotFound = 2,
    SessionInactive = 3,
    Forbidden = 4,
    NoEligibleStaff = 5,
    InvalidRequest = 6,
    Unavailable = 7
}

public sealed record PriorityConciergeIntentResult(
    bool Success, PriorityConciergeIntentError Error, PriorityConciergeIntentDto? Intent);

public sealed record CreatePriorityCallIntentRequest(
    Guid TenantId, Guid PrioritySessionId, string Media, int EscalationLevel = 0,
    string? IdempotencyKey = null);

/// <summary>Staff intent — TenantId lấy từ JWT claim (anti-spoof), không tin body.</summary>
public sealed record CreatePriorityStaffCallIntentRequest(
    Guid PrioritySessionId, string Media, string? IdempotencyKey = null);

/// <summary>
/// Route response từ ShopERP internal endpoint (session validate + routing decision).
/// customerId trả về để set grant server-side (internal boundary).
/// </summary>
public sealed record ConciergeRouteResult(
    bool Found, bool Active, Guid? CustomerId, Guid? TargetStaffUserId,
    string? RouteReason, bool IsManagerEscalation, bool StaffEligible);

/// <summary>
/// Gateway-side HTTP client — forward tới ShopERP internal concierge-route endpoint.
/// Impl ở 2_Gateway (reuse ShopInstance routing + InternalApiKey như PrioritySessionGatewayService).
/// </summary>
public interface IPriorityShopInternalClient
{
    /// <summary>customerId != null → direction=customer; staffUserId != null → direction=staff.</summary>
    Task<ConciergeRouteResult?> ResolveRouteAsync(
        Guid tenantId, Guid sessionId, Guid? customerId, Guid? staffUserId,
        int escalationLevel, CancellationToken ct);
}

public interface IPriorityConciergeCallService
{
    Task<PriorityConciergeIntentResult> CreateCustomerIntentAsync(
        Guid customerId, CreatePriorityCallIntentRequest request, CancellationToken ct);

    Task<PriorityConciergeIntentResult> CreateStaffIntentAsync(
        Guid staffUserId, Guid tenantId, CreatePriorityStaffCallIntentRequest request, CancellationToken ct);

    Task<bool> RevokeAsync(Guid grantId, Guid actorUserId, string? reason, CancellationToken ct);

    Task<int> RevokeForSessionEndAsync(Guid tenantId, Guid prioritySessionId, string reason, CancellationToken ct);

    Task<int> RevokeForCustomerConsentAsync(Guid customerId, ConsentPurposeKind purpose, string reason, CancellationToken ct);
}

/// <summary>
/// PR4A §4.2: concierge call grant orchestration (Gateway PG side).
/// Customer intent: flags → session+ownership+routing (ShopERP internal) → consent Presence →
/// conversation/participants → idempotent grant. Staff intent: + ProactiveCommunications consent.
/// Fail-closed everywhere; no PII in grant/DTO.
/// </summary>
public sealed class PriorityConciergeCallService(
    VanAnDbContext db,
    IShopFeatureSettingsService features,
    IConsentService consents,
    IRealtimeMessagingService messaging,
    IPriorityShopInternalClient shopClient,
    IConfiguration config,
    ILogger<PriorityConciergeCallService> logger) : IPriorityConciergeCallService
{
    public async Task<PriorityConciergeIntentResult> CreateCustomerIntentAsync(
        Guid customerId, CreatePriorityCallIntentRequest request, CancellationToken ct)
    {
        if (customerId == Guid.Empty || request.PrioritySessionId == Guid.Empty || request.TenantId == Guid.Empty)
            return Fail(PriorityConciergeIntentError.InvalidRequest);
        if (!TryParseMedia(request.Media, out var media))
            return Fail(PriorityConciergeIntentError.InvalidRequest);
        if (request.EscalationLevel < 0)
            return Fail(PriorityConciergeIntentError.InvalidRequest);

        if (!await FlagsOnAsync(request.TenantId, ct))
            return Fail(PriorityConciergeIntentError.FeatureDisabled);

        // Idempotent retry → grant còn active trả về ngay, không lặp route/ensure side-effect.
        var reusable = await FindReusableAsync(request.PrioritySessionId, customerId,
            PriorityConciergeCallDirection.CustomerToStaff, media, request.EscalationLevel, ct);
        if (reusable is not null)
            return Ok(ToDto(reusable));

        var route = await SafeRouteAsync(request.TenantId, request.PrioritySessionId,
            customerId, null, request.EscalationLevel, ct);
        if (route is null)
            return Fail(PriorityConciergeIntentError.Unavailable);
        if (!route.Found)
            return Fail(PriorityConciergeIntentError.SessionNotFound);
        if (!route.Active)
            return Fail(PriorityConciergeIntentError.SessionInactive);
        if (route.CustomerId is null || route.CustomerId != customerId)
            return Fail(PriorityConciergeIntentError.Forbidden);
        if (route.TargetStaffUserId is null || route.TargetStaffUserId == Guid.Empty)
            return Fail(PriorityConciergeIntentError.NoEligibleStaff);

        // Consent Presence (card §4.2 step 3): revoke → fail-closed.
        var consent = await consents.CheckAsync(customerId, ConsentPurposeKind.Presence, request.TenantId, ct);
        if (!consent.Allowed)
            return Fail(consent.ReasonCode is "CONSENT_CHECK_ERROR"
                ? PriorityConciergeIntentError.Unavailable
                : PriorityConciergeIntentError.Forbidden);

        var targetStaff = route.TargetStaffUserId!.Value;
        var conversation = await messaging.EnsureConversationAsync(
            new TenantId(request.TenantId), RealtimeSubjectType.Shop, request.TenantId,
            customerId, request.TenantId, RealtimeParticipantRole.Customer,
            RealtimeParticipantRole.Shop, ct: ct);
        if (conversation is null)
            return Fail(PriorityConciergeIntentError.Unavailable);

        await messaging.EnsureParticipantAsync(conversation, customerId, RealtimeParticipantRole.Customer, ct);
        await messaging.EnsureParticipantAsync(conversation, targetStaff, RealtimeParticipantRole.Shop, ct);

        return await CreateGrantAsync(
            request.TenantId, request.PrioritySessionId, conversation.Id, customerId,
            callerUserId: customerId, targetUserId: targetStaff,
            PriorityConciergeCallDirection.CustomerToStaff, media,
            request.EscalationLevel, route.RouteReason ?? "on_shift", ct);
    }

    public async Task<PriorityConciergeIntentResult> CreateStaffIntentAsync(
        Guid staffUserId, Guid tenantId, CreatePriorityStaffCallIntentRequest request, CancellationToken ct)
    {
        if (staffUserId == Guid.Empty || tenantId == Guid.Empty || request.PrioritySessionId == Guid.Empty)
            return Fail(PriorityConciergeIntentError.InvalidRequest);
        if (!TryParseMedia(request.Media, out var media))
            return Fail(PriorityConciergeIntentError.InvalidRequest);

        if (!await FlagsOnAsync(tenantId, ct))
            return Fail(PriorityConciergeIntentError.FeatureDisabled);

        var reusable = await FindReusableAsync(request.PrioritySessionId, staffUserId,
            PriorityConciergeCallDirection.StaffToCustomer, media, 0, ct);
        if (reusable is not null)
            return Ok(ToDto(reusable));

        var route = await SafeRouteAsync(tenantId, request.PrioritySessionId,
            null, staffUserId, 0, ct);
        if (route is null)
            return Fail(PriorityConciergeIntentError.Unavailable);
        if (!route.Found)
            return Fail(PriorityConciergeIntentError.SessionNotFound);
        if (!route.Active)
            return Fail(PriorityConciergeIntentError.SessionInactive);
        if (!route.StaffEligible || route.CustomerId is null || route.CustomerId == Guid.Empty)
            return Fail(PriorityConciergeIntentError.Forbidden);

        var customerId = route.CustomerId!.Value;

        // Staff → customer = outbound comms → ProactiveCommunications consent (card §4.2).
        var consent = await consents.CheckAsync(customerId, ConsentPurposeKind.ProactiveCommunications, tenantId, ct);
        if (!consent.Allowed)
            return Fail(consent.ReasonCode is "CONSENT_CHECK_ERROR"
                ? PriorityConciergeIntentError.Unavailable
                : PriorityConciergeIntentError.Forbidden);

        var conversation = await messaging.EnsureConversationAsync(
            new TenantId(tenantId), RealtimeSubjectType.Shop, tenantId,
            staffUserId, tenantId, RealtimeParticipantRole.Shop,
            RealtimeParticipantRole.Shop, ct: ct);
        if (conversation is null)
            return Fail(PriorityConciergeIntentError.Unavailable);

        await messaging.EnsureParticipantAsync(conversation, staffUserId, RealtimeParticipantRole.Shop, ct);
        await messaging.EnsureParticipantAsync(conversation, customerId, RealtimeParticipantRole.Customer, ct);

        return await CreateGrantAsync(
            tenantId, request.PrioritySessionId, conversation.Id, customerId,
            callerUserId: staffUserId, targetUserId: customerId,
            PriorityConciergeCallDirection.StaffToCustomer, media,
            0, "staff_callback", ct);
    }

    public async Task<bool> RevokeAsync(Guid grantId, Guid actorUserId, string? reason, CancellationToken ct)
    {
        var grant = await db.PriorityConciergeCallGrants
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(g => g.Id == grantId, ct);
        if (grant is null)
            return false;
        // Chỉ caller hoặc staff của tenant grant mới revoke được — staff-side check ở controller.
        if (grant.CallerUserId != actorUserId && grant.TargetUserId != actorUserId)
            return false;
        grant.Revoke(reason ?? "user_cancel", DateTime.UtcNow);
        await db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<int> RevokeForSessionEndAsync(Guid tenantId, Guid prioritySessionId, string reason, CancellationToken ct)
    {
        var grants = await db.PriorityConciergeCallGrants
            .IgnoreQueryFilters()
            .Where(g => g.PrioritySessionId == prioritySessionId
                     && g.TenantId == new TenantId(tenantId)
                     && g.Status == PriorityConciergeCallGrantStatus.Active)
            .ToListAsync(ct);
        var now = DateTime.UtcNow;
        foreach (var g in grants) g.Revoke(reason, now);
        if (grants.Count > 0) await db.SaveChangesAsync(ct);
        return grants.Count;
    }

    public async Task<int> RevokeForCustomerConsentAsync(Guid customerId, ConsentPurposeKind purpose, string reason, CancellationToken ct)
    {
        // Presence revoke → customer-initiated grants die; ProactiveCommunications revoke →
        // staff-initiated callbacks die. Other purposes don't gate calls.
        var direction = purpose switch
        {
            ConsentPurposeKind.Presence => PriorityConciergeCallDirection.CustomerToStaff,
            ConsentPurposeKind.ProactiveCommunications => PriorityConciergeCallDirection.StaffToCustomer,
            _ => (PriorityConciergeCallDirection?)null
        };
        if (direction is null) return 0;

        var grants = await db.PriorityConciergeCallGrants
            .IgnoreQueryFilters()
            .Where(g => g.CustomerId == customerId
                     && g.Direction == direction.Value
                     && g.Status == PriorityConciergeCallGrantStatus.Active)
            .ToListAsync(ct);
        var now = DateTime.UtcNow;
        foreach (var g in grants) g.Revoke(reason, now);
        if (grants.Count > 0) await db.SaveChangesAsync(ct);
        return grants.Count;
    }

    // ─────────────────────────── internals ───────────────────────────

    private async Task<PriorityConciergeCallGrant?> FindReusableAsync(
        Guid sessionId, Guid callerUserId, PriorityConciergeCallDirection direction,
        PriorityConciergeCallMedia media, int escalationLevel, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        return await db.PriorityConciergeCallGrants
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(g => g.PrioritySessionId == sessionId
                && g.CallerUserId == callerUserId
                && g.Direction == direction
                && g.Media == media
                && g.EscalationLevel == escalationLevel
                && g.Status == PriorityConciergeCallGrantStatus.Active
                && g.ExpiresAt > now, ct);
    }

    private async Task<PriorityConciergeIntentResult> CreateGrantAsync(
        Guid tenantId, Guid sessionId, Guid conversationId, Guid customerId,
        Guid callerUserId, Guid targetUserId,
        PriorityConciergeCallDirection direction, PriorityConciergeCallMedia media,
        int escalationLevel, string routeReason, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        // Race-safe re-check (early path đã check — giữ để tránh dup dưới concurrency).
        var existing = await db.PriorityConciergeCallGrants
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(g => g.PrioritySessionId == sessionId
                && g.CallerUserId == callerUserId
                && g.Direction == direction
                && g.Media == media
                && g.EscalationLevel == escalationLevel
                && g.Status == PriorityConciergeCallGrantStatus.Active, ct);
        if (existing is not null)
        {
            if (existing.IsUsable(now))
                return Ok(ToDto(existing));
            // Hết TTL mà Status vẫn Active → lazy-expire để nhả unique slot
            // (partial unique index WHERE Status=Active).
            existing.MarkExpired(now);
        }

        var ttl = TtlMinutes();
        var grant = PriorityConciergeCallGrant.Create(
            new TenantId(tenantId), sessionId, conversationId, customerId,
            callerUserId, targetUserId, direction, media, escalationLevel,
            routeReason, ttl, now);
        db.PriorityConciergeCallGrants.Add(grant);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // Race (T5): partial unique index bắn — đọc lại grant active duy nhất.
            db.Entry(grant).State = EntityState.Detached;
            var winner = await db.PriorityConciergeCallGrants
                .IgnoreQueryFilters()
                .FirstOrDefaultAsync(g => g.PrioritySessionId == sessionId
                    && g.CallerUserId == callerUserId
                    && g.Direction == direction
                    && g.Media == media
                    && g.EscalationLevel == escalationLevel
                    && g.Status == PriorityConciergeCallGrantStatus.Active
                    && g.ExpiresAt > DateTime.UtcNow, ct);
            if (winner is not null) return Ok(ToDto(winner));
            throw;
        }
        return Ok(ToDto(grant));
    }

    private int TtlMinutes()
    {
        var configured = config.GetValue("Priority:ConciergeCallGrantTtlMinutes", 10);
        return Math.Clamp(configured, PriorityConciergeCallGrant.MinTtlMinutes, PriorityConciergeCallGrant.MaxTtlMinutes);
    }

    private async Task<bool> FlagsOnAsync(Guid tenantId, CancellationToken ct)
        => await features.IsEnabledAsync(tenantId, nameof(ShopFeatureSettingsDto.Priority_Enabled), ct)
        && await features.IsEnabledAsync(tenantId, nameof(ShopFeatureSettingsDto.Voice_Call_Enabled), ct);

    private async Task<ConciergeRouteResult?> SafeRouteAsync(
        Guid tenantId, Guid sessionId, Guid? customerId, Guid? staffUserId, int level, CancellationToken ct)
    {
        try
        {
            return await shopClient.ResolveRouteAsync(tenantId, sessionId, customerId, staffUserId, level, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Concierge route resolve failed closed: tenant={TenantId} session={SessionId}", tenantId, sessionId);
            return null;
        }
    }

    private static bool TryParseMedia(string? media, out PriorityConciergeCallMedia parsed)
    {
        parsed = default;
        return Enum.TryParse(media, ignoreCase: true, out parsed) && Enum.IsDefined(parsed);
    }

    private static PriorityConciergeIntentDto ToDto(PriorityConciergeCallGrant g)
        => new(g.Id, g.TargetUserId, g.Media.ToString().ToLowerInvariant(), g.ExpiresAt,
            g.ConversationId, "Shop", g.TenantId.Value, g.TargetUserId,
            "priority", g.Id.ToString());

    private static PriorityConciergeIntentResult Ok(PriorityConciergeIntentDto dto)
        => new(true, PriorityConciergeIntentError.None, dto);

    private static PriorityConciergeIntentResult Fail(PriorityConciergeIntentError error)
        => new(false, error, null);
}
