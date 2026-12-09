namespace VanAn.Shared.Domain.Common
{
    /// <summary>
    /// Well-known platform pseudo-tenant GUIDs — shared constants (BR-1).
    /// Extracted from ConciergeController internal const (audit E1/C4).
    /// NOT real Tenant rows — used only as logical TenantId scope for
    /// platform-level entities/metering attribution.
    /// </summary>
    public static class PlatformIds
    {
        /// <summary>
        /// Platform pseudo-tenant — concierge sessions + BusinessRegistrationCase
        /// (pre-tenant cases, TenantId scope only). Same GUID as previous
        /// ConciergeController.PlatformTenantId — value MUST NOT change.
        /// NOT the "global feature-settings" sentinel (000...001) used by ShopFeatureSettings.
        /// </summary>
        public static readonly Guid PlatformTenant = Guid.Parse("00000000-0000-0000-0000-00000000c1e1");
    }
}
