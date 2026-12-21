using VanAn.Shared.Domain.Aggregates.PriorityConsentAggregate;

namespace VanAn.CoreHub.Services.Priority;

/// <summary>
/// PR4B §4.2: kết quả consent check — fail-closed contract giữa Gateway (authoritative)
/// và ShopERP caller. DenyReason: missing_preference_sharing | missing_personalization |
/// unavailable | tenant_mismatch | session_invalid (hai cái cuối do ShopERP-side emit).
/// </summary>
public sealed record PriorityConsentDecision(bool Allowed, string? DenyReason);

/// <summary>
/// Gateway-side consent gate cho contextual guidance (G-3): yêu cầu ĐỒNG THỜI
/// PreferenceSharing + Personalization còn hiệu lực cho customer×tenant. Không cache
/// positive (G-4) — revoke hiệu lực ngay ở lần đọc tiếp theo.
/// </summary>
public interface IPriorityGuidanceConsentService
{
    /// <summary>Check cả hai purposes cho customer×tenant. Trả boolean + reason, không PII.</summary>
    Task<PriorityConsentDecision> CheckAsync(Guid tenantId, Guid customerId, CancellationToken ct = default);

    /// <summary>G-7: AI guidance assist opt-in của tenant — default OFF khi thiếu config.</summary>
    Task<bool> IsAiGuidanceEnabledAsync(Guid tenantId, CancellationToken ct = default);
}
