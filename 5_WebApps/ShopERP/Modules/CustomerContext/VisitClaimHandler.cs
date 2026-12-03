using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Common;
using VanAn.ShopERP.Infrastructure;

namespace VanAn.ShopERP.Modules.CustomerContext;

/// <summary>Sự kiện khách claim phiên giữ xe (publish từ Gateway GuardService.ClaimAsync).</summary>
public sealed record VehicleClaimedEvent(
    Guid TenantId,
    Guid VehicleSessionId,
    Guid CustomerId,
    string? PlateNumber,
    DateTime IssuedAtUtc,
    DateTime ClaimedAtUtc);

/// <summary>
/// CC-claim (SRS FR-VS-4, D16): khi khách claim QR giữ xe, gắn CustomerId vào visit
/// đã ghi lúc issue — nhân viên không cần bấm [Gán khách] tay.
/// Thứ tự khớp: 1) theo VehicleSessionId · 2) theo biển số trong cửa sổ dedupe 4h ·
/// 3) không có visit nào → tạo visit Confirmed mới (source=Qr).
/// Idempotent: cùng customerId gán lại = no-op; customerId khác → bỏ qua, log cảnh báo.
/// </summary>
public interface IVisitClaimHandler
{
    /// <summary>Trả true khi claim được áp vào (gán hoặc tạo visit), false khi bỏ qua.</summary>
    Task<bool> HandleAsync(VehicleClaimedEvent evt, CancellationToken ct = default);
}

public class VisitClaimHandler(
    ShopERPDbContext db,
    IVisitRecorder recorder,
    IVisitNotifier notifier,
    ILogger<VisitClaimHandler> logger) : IVisitClaimHandler
{
    public async Task<bool> HandleAsync(VehicleClaimedEvent evt, CancellationToken ct = default)
    {
        if (evt.TenantId == Guid.Empty || evt.CustomerId == Guid.Empty)
            return false;

        var tenantId = new TenantId(evt.TenantId);
        var issuedAt = evt.IssuedAtUtc.ToUniversalTime();

        // 1) Khớp theo VehicleSessionId (visit ghi lúc issue luôn mang sessionId).
        var bySession = await db.StoreVisitEvents
            .IgnoreQueryFilters()
            .Where(v => v.TenantId == tenantId && v.VehicleSessionId == evt.VehicleSessionId)
            .FirstOrDefaultAsync(ct);

        if (bySession is not null)
            return TryAssign(bySession, evt.CustomerId, "session");

        // 2) Khớp theo biển số trong cùng cửa sổ dedupe 4h quanh IssuedAt.
        var plateNormalized = PlateNormalizer.Normalize(evt.PlateNumber);
        if (plateNormalized is not null)
        {
            var window = issuedAt.AddHours(-4);
            var byPlate = await db.StoreVisitEvents
                .IgnoreQueryFilters()
                .Where(v => v.TenantId == tenantId
                    && v.PlateNormalized == plateNormalized
                    && v.CustomerId == null
                    && v.OccurredAt >= window
                    && v.OccurredAt <= issuedAt.AddHours(4))
                .OrderBy(v => v.OccurredAt)
                .FirstOrDefaultAsync(ct);

            if (byPlate is not null)
            {
                var ok = TryAssign(byPlate, evt.CustomerId, "plate");
                if (ok)
                    return true;
                // Đã gán cho khách khác → vẫn tạo visit mới bên dưới.
            }
        }

        // 3) Không có visit nào → tạo visit Confirmed (source=Qr, thời điểm issue).
        var created = await recorder.RecordAsync(
            evt.TenantId, VisitSource.Qr, VisitConfidence.Confirmed,
            customerId: evt.CustomerId,
            vehicleSessionId: evt.VehicleSessionId,
            plate: evt.PlateNumber,
            occurredAtUtc: issuedAt,
            ct: ct);

        if (created)
        {
            logger.LogInformation(
                "VisitClaimHandler: created confirmed visit for customer {CustomerId} session {SessionId} (tenant {TenantId})",
                evt.CustomerId, evt.VehicleSessionId, evt.TenantId);
            // CC-W4: RecordAsync truyen occurredAtUtc (skip broadcast) -> notify tay.
            _ = notifier.NotifyArrivedAsync(new CustomerArrivedDto(
                Guid.Empty, evt.CustomerId, PlateNormalizer.Normalize(evt.PlateNumber),
                VisitSource.Qr.ToString(), VisitConfidence.Confirmed.ToString(), issuedAt));
        }

        return created;
    }

    private bool TryAssign(StoreVisitEvent visit, Guid customerId, string via)
    {
        try
        {
            visit.AssignCustomer(customerId);
        }
        catch (InvalidOperationException)
        {
            logger.LogWarning(
                "VisitClaimHandler: visit {VisitId} đã gán khách khác — bỏ qua claim {CustomerId} (via {Via})",
                visit.Id, customerId, via);
            return false;
        }

        db.SaveChanges();
        logger.LogInformation(
            "VisitClaimHandler: assigned customer {CustomerId} to visit {VisitId} (via {Via})",
            customerId, visit.Id, via);
        // CC-W4: claim realtime -> bao quay (khach vua quet QR o cua hang).
        _ = notifier.NotifyArrivedAsync(new CustomerArrivedDto(
            visit.Id, customerId, visit.PlateNormalized,
            visit.Source.ToString(), visit.Confidence.ToString(), visit.OccurredAt));
        return true;
    }
}
