using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Logging;
using VanAn.CoreHub.Hubs;
using VanAn.Shared.Domain;

namespace VanAn.ShopERP.Modules.CustomerContext;

/// <summary>
/// CC-W4: tín hiệu "khách vừa ghé" đẩy realtime tới quầy — tái dùng /orderHub
/// (pattern OrderSyncSubscriber → OrderCreated → kitchen Display).
/// </summary>
public sealed record CustomerArrivedDto(
    Guid VisitId,
    Guid? CustomerId,
    string? PlateNormalized,
    string Source,
    string Confidence,
    DateTime OccurredAtUtc);

public interface IVisitNotifier
{
    /// <summary>Broadcast CustomerArrived sau khi visit được ghi/gán. Best-effort — không ném lỗi.</summary>
    Task NotifyArrivedAsync(CustomerArrivedDto payload, CancellationToken ct = default);
}

/// <summary>No-op cho tests/bối cảnh không có SignalR.</summary>
public sealed class NullVisitNotifier : IVisitNotifier
{
    public Task NotifyArrivedAsync(CustomerArrivedDto payload, CancellationToken ct = default)
        => Task.CompletedTask;
}

/// <summary>
/// Clients.All (không group) — một instance ShopERP phục vụ một tenant,
/// cùng precedent với ShopErpOrderNotificationService (không rò cross-tenant).
/// </summary>
public sealed class VisitNotifier(
    IHubContext<OrderHub> hubContext,
    ILogger<VisitNotifier> logger) : IVisitNotifier
{
    public async Task NotifyArrivedAsync(CustomerArrivedDto payload, CancellationToken ct = default)
    {
        try
        {
            await hubContext.Clients.All.SendAsync("CustomerArrived", payload, ct);
            logger.LogDebug("Broadcast CustomerArrived: visit {VisitId} plate={Plate} source={Source}",
                payload.VisitId, payload.PlateNormalized, payload.Source);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "VisitNotifier: broadcast failed for visit {VisitId}", payload.VisitId);
        }
    }
}
