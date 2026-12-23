using VanAn.Shared.Domain;

namespace VanAn.CoreHub.Services.Priority;

/// <summary>
/// PR6A (SRS v2.1 D-TGL1): gate 2 cấp cho mọi priority mechanism.
/// Resolution: <c>active = global[mechanism] AND tenant[tenant, mechanism]</c>
/// — global OFF là kill-switch toàn platform (SystemAdmin), tenant phải chủ động opt-in
/// (fail-closed). Platform-level mechanisms (Subscription/VipTicket) chỉ gate global.
///
/// Storage: global → SystemSetting PG key "Priority:Global:{Mechanism}:Enabled" (D-TGL2);
/// tenant → ShopFeatureSettings additive columns (nullable, null = default D-TGL3).
/// Cached 30s — propagation delay tối đa 30s sau khi admin đổi (AC-2.1.8).
/// </summary>
public interface IPriorityMechanismGate
{
    /// <summary>Check mechanism active. tenantId bắt buộc cho tenant-scoped mechanisms;
    /// bị ignore cho platform-level (Subscription/VipTicket).</summary>
    Task<bool> IsActiveAsync(PriorityMechanism mechanism, Guid? tenantId = null, CancellationToken ct = default);

    /// <summary>Snapshot toàn bộ mechanisms cho admin UI — global state + tenant state (nullable = chưa set)
    /// + effective state. tenantId null → chỉ global view (platform mechanisms).</summary>
    Task<IReadOnlyList<PriorityMechanismStateDto>> GetStatesAsync(Guid? tenantId = null, CancellationToken ct = default);

    /// <summary>SystemAdmin set global toggle — upsert SystemSetting + audit fields (UpdatedBy/At).
    /// Invalidate cache ngay (không chờ TTL).</summary>
    Task SetGlobalAsync(PriorityMechanism mechanism, bool enabled, Guid updatedBy, CancellationToken ct = default);
}

/// <summary>State của 1 mechanism — phục vụ admin UI 2 cấp.</summary>
public sealed record PriorityMechanismStateDto(
    PriorityMechanism Mechanism,
    bool IsPlatformLevel,
    bool GlobalEnabled,
    bool GlobalIsDefault,
    bool? TenantEnabled,
    bool TenantDefault,
    bool EffectiveActive,
    DateTime? GlobalUpdatedAt,
    Guid? GlobalUpdatedBy);
