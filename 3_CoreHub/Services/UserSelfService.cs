using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using VanAn.CoreHub.Infrastructure;
using VanAn.CoreHub.Infrastructure.Messaging;
using VanAn.Shared.Domain;
using DemoUser = VanAn.Shared.Domain.Aggregates.UserAggregate.DemoUser;

namespace VanAn.CoreHub.Services;

/// <summary>
/// PA-9 — self-service user operations, offline-capable.
/// On cell (ShopERP): IVanAnDbContext = ShopERPDbContext (SQLite) — password change
/// works WAN-down; the outbox event rides the PA-7 resend-until-ACK path to central,
/// where DataSyncSubscriber updates PG + bumps TokenVersion + republishes
/// vanan.cloud.user.upserted so every cell mirror refreshes.
/// On gateway: IVanAnDbContext = VanAnDbContext (PG) — same method writes central
/// directly; the direct upserted publish covers cells without a round trip.
/// </summary>
public sealed class UserSelfService(
    IVanAnDbContext dbContext,
    IOutboxRepository? outboxRepository,
    INatsEventPublisher? natsPublisher,
    ILogger<UserSelfService> logger) : IUserSelfService
{
    public const int MinPasswordLength = 8;

    public async Task<ChangeOwnPasswordResult> ChangeOwnPasswordAsync(
        Guid userId, string currentPassword, string newPassword, CancellationToken ct = default)
    {
        if (userId == Guid.Empty)
            return ChangeOwnPasswordResult.UserNotFound;
        if (string.IsNullOrWhiteSpace(newPassword) || newPassword.Length < MinPasswordLength)
            return ChangeOwnPasswordResult.WeakPassword;

        var user = await dbContext.Users
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(u => u.Id == userId && u.IsActive && !u.IsDeleted, ct);
        if (user is null)
            return ChangeOwnPasswordResult.UserNotFound;

        if (!BCrypt.Net.BCrypt.Verify(currentPassword ?? string.Empty, user.PasswordHash))
            return ChangeOwnPasswordResult.InvalidCurrentPassword;

        user.ChangePassword(BCrypt.Net.BCrypt.HashPassword(newPassword, 12));
        await dbContext.SaveChangesAsync(ct);
        logger.LogInformation("PA-9: own password changed for user {UserId}", userId);

        await PropagatePasswordChangedAsync(user, ct);
        return ChangeOwnPasswordResult.Success;
    }

    /// <summary>
    /// Two propagation legs — both best-effort (local commit already happened):
    ///  1. Outbox UserPasswordChanged {UserId,TenantId,PasswordHash} — cell→central
    ///     durable path (vanan.shoperp.user.password.changed → DataSyncSubscriber).
    ///  2. Direct vanan.cloud.user.upserted — on gateway reaches every cell mirror;
    ///     on cell it refreshes the local mirror and is NOT exported upstream
    ///     (leaf only exports vanan.shoperp.*), so no loop.
    /// </summary>
    internal static async Task PropagatePasswordChangedAsync(
        DemoUser user, IOutboxRepository? outbox, INatsEventPublisher? publisher,
        ILogger logger, CancellationToken ct)
    {
        if (outbox is not null)
        {
            var payload = new
            {
                UserId = user.Id,
                TenantId = user.TenantId.Value,
                PasswordHash = user.PasswordHash,
                ChangedAtUtc = DateTime.UtcNow
            };
            await outbox.EnqueueAsync(new OutboxEvent(
                user.TenantId,
                new ElectronicInvoiceId(Guid.Empty),
                "UserPasswordChanged",
                JsonSerializer.Serialize(payload),
                correlationId: user.Id), ct);
        }

        if (publisher is not null)
        {
            try
            {
                var upsert = new
                {
                    UserId = user.Id,
                    TenantId = user.TenantId.Value,
                    Username = user.Username,
                    PasswordHash = user.PasswordHash,
                    DisplayName = user.DisplayName,
                    Role = (int)user.Role,
                    IsActive = user.IsActive,
                    TrustLevel = (int)user.TrustLevel,
                    MustChangePassword = user.MustChangePassword
                };
                await publisher.PublishAsync("vanan.cloud.user.upserted",
                    JsonSerializer.SerializeToUtf8Bytes(upsert), headers: null, ct);
            }
            catch (Exception ex)
            {
                // Local write already committed — publish failure is non-fatal:
                // the outbox leg still delivers the change to central.
                logger.LogWarning(ex, "PA-9: direct user.upserted publish failed for {UserId}", user.Id);
            }
        }
    }

    private Task PropagatePasswordChangedAsync(DemoUser user, CancellationToken ct)
        => PropagatePasswordChangedAsync(user, outboxRepository, natsPublisher, logger, ct);
}
