namespace VanAn.TenantAi.Contracts;

/// <summary>
/// I5 — well-known platform pseudo-tenant GUID, local copy (vanan-ai là service
/// độc lập — SRS [D1] KHÔNG reference 1_Shared). PHẢI khớp byte-với-byte
/// <c>VanAn.Shared.Domain.Common.PlatformIds.PlatformTenant</c>. KHÔNG ĐƯỢC ĐỔI.
/// Scope: concierge/platform sessions, platform corpus, platform wallet,
/// platform admin context — KHÔNG phải Tenant row thật trong Gateway PG.
/// </summary>
public static class PlatformIds
{
    public static readonly Guid PlatformTenant = Guid.Parse("00000000-0000-0000-0000-00000000c1e1");
}
