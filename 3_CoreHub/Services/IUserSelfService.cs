namespace VanAn.CoreHub.Services;

/// <summary>PA-9: self-service password change result.</summary>
public enum ChangeOwnPasswordResult
{
    Success,
    UserNotFound,
    InvalidCurrentPassword,
    WeakPassword
}

/// <summary>
/// PA-9 — offline-capable self-service user operations.
/// Reads/writes via IVanAnDbContext → SQLite on cell, PG on gateway: the same
/// code path serves both online and WAN-down logins.
/// </summary>
public interface IUserSelfService
{
    /// <summary>
    /// Verify current password (BCrypt vs local store), set the new hash locally,
    /// then propagate: UserPasswordChanged outbox event (cell → central over the
    /// PA-7 resend-until-ACK path) AND direct vanan.cloud.user.upserted publish
    /// (local mirror refresh on cell; down-sync to cells when running on gateway).
    /// </summary>
    Task<ChangeOwnPasswordResult> ChangeOwnPasswordAsync(
        Guid userId, string currentPassword, string newPassword,
        CancellationToken ct = default);
}
