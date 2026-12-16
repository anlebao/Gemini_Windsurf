using System.Text.Json.Serialization;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Logging;
using VanAn.CoreHub.Hubs;

namespace VanAn.ShopERP.Modules.Priority;

/// <summary>
/// PR2B (task card §4.1/B4): ping tối thiểu tới group `priority_tenant_{tenantId}`.
/// CHỈ identifiers + timestamps — KHÔNG name/customerId/phone/preferences qua hub.
/// Inbox nhận ping → tự reload qua API bảo vệ.
/// Wire format camelCase pinned qua JsonPropertyName — payload key là public contract.
/// </summary>
public sealed record PrioritySessionChangedPayload(
    [property: JsonPropertyName("sessionId")] Guid SessionId,
    [property: JsonPropertyName("tenantId")] Guid TenantId,
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("changedAtUtc")] DateTime ChangedAtUtc);

public interface IPriorityRealtimeNotifier
{
    /// <summary>Gửi "PrioritySessionChanged" tới priority group của tenant. Best-effort — không ném.</summary>
    Task NotifySessionChangedAsync(PrioritySessionChangedPayload payload, CancellationToken ct = default);
}

/// <summary>No-op cho tests/bối cảnh không có SignalR.</summary>
public sealed class NullPriorityRealtimeNotifier : IPriorityRealtimeNotifier
{
    public Task NotifySessionChangedAsync(PrioritySessionChangedPayload payload, CancellationToken ct = default)
        => Task.CompletedTask;
}

/// <summary>
/// Reuse hạ tầng /orderHub (infrastructure only — KHÔNG copy Clients.All của
/// VisitNotifier). Gửi đúng group `priority_tenant_{tenantId}`: membership đã auth
/// qua realtime token nên ping chỉ cần tenant-scoped, không per-user.
/// </summary>
public sealed class PriorityRealtimeNotifier(
    IHubContext<OrderHub> hubContext,
    ILogger<PriorityRealtimeNotifier> logger) : IPriorityRealtimeNotifier
{
    public const string EventName = "PrioritySessionChanged";

    public static string GroupName(Guid tenantId) => $"priority_tenant_{tenantId}";

    public async Task NotifySessionChangedAsync(PrioritySessionChangedPayload payload, CancellationToken ct = default)
    {
        try
        {
            await hubContext.Clients
                .Group(GroupName(payload.TenantId))
                .SendAsync(EventName, payload, ct);
            logger.LogDebug("PrioritySessionChanged → {Group}: session={SessionId} status={Status}",
                GroupName(payload.TenantId), payload.SessionId, payload.Status);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "PriorityRealtimeNotifier: send failed for session {SessionId}", payload.SessionId);
        }
    }
}
