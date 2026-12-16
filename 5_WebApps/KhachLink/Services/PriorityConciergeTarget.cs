namespace VanAn.KhachLink.Services;

/// <summary>
/// PR2C §4.6 (T29): concierge tenant resolution — deterministic, KHÔNG cross-tenant
/// query. Active session tenant wins (khách đang được phục vụ ở shop đó); không có
/// session → dùng tenant context hiện tại (store đang browse); cả hai null → picker CTA.
/// </summary>
public static class PriorityConciergeTarget
{
    public static Guid? Resolve(Guid? activeSessionTenantId, Guid? contextTenantId)
    {
        if (activeSessionTenantId is { } s && s != Guid.Empty)
            return s;
        if (contextTenantId is { } c && c != Guid.Empty)
            return c;
        return null;
    }
}
