namespace VanAn.CoreHub.Services.Guard;

// F2 (SRS_Guard_Offline_First §8): DTOs cho device pairing + token reserve + batch sync.

public record GuardDeviceCreated(Guid DeviceId, string Name, string PairingKey);

public record GuardDeviceSummary(
    Guid DeviceId,
    string Name,
    bool IsEnabled,
    DateTime PairedAt,
    DateTime? LastSeenAt,
    DateTime? LastSyncAt);

public record GuardDeviceToken(string Token, DateTime ExpiresAt);

public record ReservedGuardToken(Guid TokenId, string Token, string ShortCode);

public record GuardTokenReservation(Guid BatchId, DateTime ForDate, IReadOnlyList<ReservedGuardToken> Tokens);

public record GuardSyncPhoto(string Slot, string Base64Data, string ContentType);

public record GuardSyncItem(
    Guid ClientSessionId,
    Guid TokenId,
    string Token,
    string? PlateNumber,
    DateTime IssuedAtLocal,
    int ClockOffsetMs,
    bool Checkout,
    DateTime? CheckedOutAtLocal,
    IReadOnlyList<GuardSyncPhoto>? Photos);

public enum GuardSyncItemStatus
{
    Created = 0,
    Duplicate = 1,
    TokenConflict = 2,
    InvalidToken = 3,
    Expired = 4
}

public record GuardSyncItemResult(
    Guid ClientSessionId,
    GuardSyncItemStatus Status,
    Guid? SessionId,
    string? ErrorCode);

public record GuardSyncResult(IReadOnlyList<GuardSyncItemResult> Items);

public static class GuardSyncErrorCodes
{
    public const string InvalidToken = "INVALID_TOKEN";
    public const string TokenConflict = "TOKEN_CONFLICT";
    public const string TokenExpired = "TOKEN_EXPIRED";
    public const string BatchTooLarge = "BATCH_TOO_LARGE";
}
