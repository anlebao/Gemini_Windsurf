namespace VanAn.GuardApp.Services.Offline;

public enum LocalSessionStatus
{
    Issued = 0,
    CheckedOut = 1,
    Voided = 2
}

public enum LocalSyncStatus
{
    Pending = 0,
    Synced = 1,
    Conflict = 2,
    Failed = 3
}

public sealed class LocalPhoto
{
    public string Slot { get; set; } = "plate";
    public string Base64Data { get; set; } = string.Empty;
    public string ContentType { get; set; } = "image/jpeg";
}

public sealed class LocalSession
{
    public Guid ClientSessionId { get; set; }
    public Guid? TokenId { get; set; }
    public string Token { get; set; } = string.Empty;
    public string ShortCode { get; set; } = string.Empty;
    public string? PlateNumber { get; set; }
    public DateTime IssuedAtLocal { get; set; }
    public long ClockOffsetMs { get; set; }
    public LocalSessionStatus Status { get; set; } = LocalSessionStatus.Issued;
    public LocalSyncStatus SyncStatus { get; set; } = LocalSyncStatus.Pending;
    public DateTime? CheckedOutAtLocal { get; set; }
    public Guid? ServerSessionId { get; set; }
    public string QrPayload { get; set; } = string.Empty;
    public bool IsTemporary { get; set; }
    public List<LocalPhoto> Photos { get; set; } = new();
}

public sealed class LocalToken
{
    public Guid TokenId { get; set; }
    public string Token { get; set; } = string.Empty;
    public string ShortCode { get; set; } = string.Empty;
    public DateTime ForDate { get; set; }
}

public sealed record IssueOutcome(LocalSession Session, int Remaining, bool Temporary);

public sealed record SyncReport(int Attempted, int Synced, int Conflicts, int Failed, int Pending)
{
    public static SyncReport Empty(int pending = 0) => new(0, 0, 0, 0, pending);
}
