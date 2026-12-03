using Microsoft.Extensions.Logging;
using VanAn.CoreHub.Repositories;
using VanAn.Shared.Domain;

namespace VanAn.CoreHub.Services.Guard;

public interface IGuardSyncService
{
    Task<GuardSyncResult> SyncAsync(Guid tenantId, Guid deviceId, IReadOnlyList<GuardSyncItem> items, CancellationToken ct = default);
}

/// <summary>
/// F2: batch sync offline sessions. Idempotency anchor = GuardToken (mỗi phiên offline
/// tiêu thụ đúng 1 token). Duplicate sync cùng token → Duplicate + session cũ.
/// </summary>
public class GuardSyncService(
    IGuardTokenRepository tokens,
    IVehicleSessionRepository sessions,
    IR2StorageService r2,
    ILogger<GuardSyncService> logger) : IGuardSyncService
{
    public const int MaxBatchSize = 50;
    private const string NoPhotoKey = "offline/no-photo";

    public async Task<GuardSyncResult> SyncAsync(
        Guid tenantId, Guid deviceId, IReadOnlyList<GuardSyncItem> items, CancellationToken ct = default)
    {
        if (items.Count > MaxBatchSize)
            throw new ArgumentException($"Batch size must be <= {MaxBatchSize}.", nameof(items));

        var results = new List<GuardSyncItemResult>(items.Count);
        var toAdd = new List<VehicleSession>();

        foreach (var item in items)
        {
            var token = await tokens.GetByIdAsync(item.TokenId, tenantId, ct);

            if (token is null || token.DeviceId != deviceId)
            {
                results.Add(new(item.ClientSessionId, GuardSyncItemStatus.InvalidToken, null,
                    GuardSyncErrorCodes.InvalidToken));
                continue;
            }

            if (!GuardCrypto.FixedTimeEquals(GuardCrypto.Hash(item.Token), token.TokenHash))
            {
                results.Add(new(item.ClientSessionId, GuardSyncItemStatus.InvalidToken, null,
                    GuardSyncErrorCodes.InvalidToken));
                continue;
            }

            if (token.Status == GuardTokenStatus.Consumed)
            {
                results.Add(new(item.ClientSessionId, GuardSyncItemStatus.Duplicate, token.SessionId, null));
                continue;
            }

            if (token.Status is GuardTokenStatus.Expired or GuardTokenStatus.Revoked)
            {
                results.Add(new(item.ClientSessionId, GuardSyncItemStatus.Expired, null,
                    GuardSyncErrorCodes.TokenExpired));
                continue;
            }

            var issuedAt = item.IssuedAtLocal.AddMilliseconds(-item.ClockOffsetMs);
            var (plateKey, customerKey) = await UploadPhotosAsync(tenantId, item.Photos, ct);

            try
            {
                var session = new VehicleSession(
                    new TenantId(tenantId),
                    item.PlateNumber,
                    plateKey,
                    customerKey,
                    deviceId,
                    token.TokenHash,
                    token.ShortCode);

                if (item.Checkout)
                    session.Checkout(deviceId);

                token.Consume(session.Id, issuedAt);
                toAdd.Add(session);
                results.Add(new(item.ClientSessionId, GuardSyncItemStatus.Created, session.Id, null));
            }
            catch (InvalidOperationException ex) when (ex.Message.Contains("expired", StringComparison.OrdinalIgnoreCase))
            {
                results.Add(new(item.ClientSessionId, GuardSyncItemStatus.Expired, null,
                    GuardSyncErrorCodes.TokenExpired));
            }
        }

        if (toAdd.Count > 0)
        {
            foreach (var session in toAdd)
                await sessions.AddAsync(session, ct);

            await sessions.SaveChangesAsync(ct);
        }

        logger.LogInformation(
            "Guard sync tenant {TenantId} device {DeviceId}: {Total} items, {Created} created",
            tenantId, deviceId, items.Count, toAdd.Count);

        return new GuardSyncResult(results);
    }

    private async Task<(string PlateKey, string CustomerKey)> UploadPhotosAsync(
        Guid tenantId, IReadOnlyList<GuardSyncPhoto>? photos, CancellationToken ct)
    {
        var plateKey = NoPhotoKey;
        var customerKey = string.Empty;

        if (photos is not { Count: > 0 })
            return (plateKey, customerKey);

        foreach (var photo in photos)
        {
            var prefix = photo.Slot == "plate" ? "plates" : "customers";
            var key = r2.GenerateKey(prefix, tenantId);

            if (!await r2.UploadObjectAsync(key, photo.Base64Data, photo.ContentType))
            {
                logger.LogWarning("Guard sync photo upload failed for slot {Slot} (tenant {TenantId})",
                    photo.Slot, tenantId);
                continue;
            }

            if (photo.Slot == "plate")
                plateKey = key;
            else
                customerKey = key;
        }

        return (plateKey, customerKey);
    }
}
