namespace VanAn.GuardApp.Services.Offline;

// F4: bản sao DTO sync phía client (WASM không reference CoreHub/EF).
// JSON shape khớp `GuardSyncItem`/`GuardSyncResult` của Gateway.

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
