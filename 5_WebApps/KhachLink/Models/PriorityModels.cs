namespace VanAn.KhachLink.Models;

/// <summary>PR2C §3.3: experience model từ GET /api/v1/priority/me/experience — no PII.</summary>
public sealed class PriorityExperienceModel
{
    public bool IsPriority { get; set; }
    public bool PriorityMode { get; set; }
    /// <summary>"PriorityPremium" | "None" — C3: PriorityMode=true alone drives elevation.</summary>
    public string Elevation { get; set; } = "None";
    public PriorityCapabilitiesModel Capabilities { get; set; } = new();
    /// <summary>Fail-open — null khi downstream lỗi hoặc không có session.</summary>
    public PriorityActiveSessionModel? ActiveSession { get; set; }
}

public sealed class PriorityCapabilitiesModel
{
    public bool CanUsePriorityHub { get; set; }
    public bool CanGeneratePresentationPass { get; set; }
    public bool CanUseConcierge { get; set; }
}

public sealed class PriorityActiveSessionModel
{
    public Guid SessionId { get; set; }
    public Guid TenantId { get; set; }
    public string? Status { get; set; }
    public string? CheckInMethod { get; set; }
    public DateTime CheckedInAtUtc { get; set; }
    public DateTime ExpiresAtUtc { get; set; }
}

/// <summary>PR2C §3.5: presentation pass response — opaque token + PNG data URI.</summary>
public sealed class PriorityPresentationPassModel
{
    public string PassToken { get; set; } = string.Empty;
    public string QrPayload { get; set; } = string.Empty;
    public string QrImageDataUri { get; set; } = string.Empty;
    public DateTime ExpiresAtUtc { get; set; }
    public int TtlSeconds { get; set; }
}

/// <summary>Self read model — additive greeting fields (§3.4) + tier/points cho member card.</summary>
public sealed class CustomerSelfModel
{
    public Guid CustomerId { get; set; }
    public string? FullName { get; set; }
    public string? Tier { get; set; }
    public int PointBalance { get; set; }
    public string? PreferredName { get; set; }
    public string? Salutation { get; set; }
    public string? GreetingDisplayName { get; set; }
}

/// <summary>
/// Scoped cache record — kết quả resolve elevation. IsAuthenticated=false khi chưa login;
/// HttpStatus=0 cho transport fail (T33 — neutral retry, không nhầm eligible).
/// </summary>
public sealed record PriorityElevationInfo(
    bool IsAuthenticated,
    int HttpStatus,
    PriorityExperienceModel? Experience);
