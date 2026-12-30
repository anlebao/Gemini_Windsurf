using VanAn.Shared.Domain.Aggregates.KhachLinkAggregate;

namespace VanAn.KhachLink.Models;

/// <summary>
/// Client-side KhachLink instance config — fetched from Gateway by-domain endpoint.
/// Drives NavMenu + header icon visibility via KhachLinkNavFlagsDto.
/// All flags default to true (FullCommerce fallback when feature flag OFF or fetch fails).
/// </summary>
public sealed class KhachLinkInstanceConfig
{
    public KhachLinkProfile Profile { get; set; } = KhachLinkProfile.FullCommerce;
    /// <summary>Instance label (admin-editable tại /admin/khachlink-instances) — dùng làm page title portal.</summary>
    public string? Label { get; set; }
    public Guid? OwnerTenantId { get; set; }
    public KhachLinkNavFlagsDto NavFlags { get; set; } = new();
    /// <summary>#134: If false, the instance is disabled — KhachLinkLayout shows a "disabled" page.</summary>
    public bool IsActive { get; set; } = true;
    // Issue #143: style override fields (null = inherit from tenant ShopConfig)
    public string? Theme { get; set; }
    public string? LogoUrl { get; set; }
    public string? NavColor { get; set; }
    public string? HeaderColor { get; set; }
    public string? FooterColor { get; set; }
    // Icon app (PWA) (2026-10-15): URL tương đối tới icon endpoint (nginx proxy cùng origin).
    public string? IconUrl { get; set; }
    public DateTime? IconUpdatedAt { get; set; }
    /// <summary>Sprint 2 P2.1: Server-side UpdatedAt timestamp — used to detect profile change (compare with localStorage lastSeenProfileAt).</summary>
    public DateTime UpdatedAt { get; set; }
}

/// <summary>
/// 15 boolean UI toggles — mirrors server-side KhachLinkNavFlags.
/// Default all true (FullCommerce behavior) so feature-flag-OFF path is a no-op.
/// </summary>
public sealed class KhachLinkNavFlagsDto
{
    public bool ShowHome { get; set; } = true;
    public bool ShowCart { get; set; } = true;
    public bool ShowOrders { get; set; } = true;
    public bool ShowLoyaltyHistory { get; set; } = true;
    public bool ShowMissions { get; set; } = true;
    public bool ShowRewards { get; set; } = true;
    public bool ShowAllianceWallet { get; set; } = true;
    public bool ShowStores { get; set; } = true;
    public bool ShowCampaigns { get; set; } = true;
    public bool ShowScan { get; set; } = true;
    public bool ShowQrClaim { get; set; } = true;
    public bool ShowCommunity { get; set; } = true;
    public bool ShowJobs { get; set; } = false; // R3 — hidden in R1
    public bool ShowProfile { get; set; } = true;
    public bool ShowStaffDashboard { get; set; } = true;
    /// <summary>DV-1 (2026-12-12): gate section "Giấy tờ của tôi" trên /profile.</summary>
    public bool ShowIdentityDocs { get; set; } = true;
}
