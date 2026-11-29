namespace VanAn.UI.Platform.Components.Ai;

/// <summary>
/// Task AI-P4 / SRS v1.1 §6.1 — widget-facing contract for the tenant AI chat.
/// Implemented per host (KhachLink: TenantAiPublicHttpService → Gateway
/// /api/public/tenant-ai/*). Returns null on any transport error — the widget
/// treats null as "AI tạm nghỉ" (NFR-3: AI down ≠ storefront down).
/// </summary>
public interface IAiChatClient
{
    /// <summary>Widget config — aiEnabled=false hides the widget completely.</summary>
    Task<AiWidgetConfig?> GetWidgetConfigAsync(Guid tenantId, CancellationToken ct = default);

    /// <summary>Send one message; messageId is the end-to-end idempotency key.
    /// channel = surface attribution hint (ai_link | khachlink_storefront | website_widget |
    /// extension | android); Gateway validates against an allowlist, null → default.</summary>
    Task<AiChatResult?> SendChatAsync(Guid tenantId, string sessionId, string messageId,
        string text, string? locale = null, string? channel = null, CancellationToken ct = default);

    /// <summary>Session history for resume — newest last, may be empty.</summary>
    Task<IReadOnlyList<AiSessionMessage>?> GetSessionMessagesAsync(Guid tenantId,
        string sessionId, CancellationToken ct = default);

    /// <summary>
    /// SF-W2 (A2): storefront semantic search — one-shot grounded answer without an
    /// open chat session. Same fail-safe contract: null on any transport/upstream
    /// error → host hides the result block (NFR-3).
    /// </summary>
    Task<AiChatResult?> SearchAiAsync(Guid tenantId, string query, CancellationToken ct = default);
}

public sealed record AiWidgetConfig(
    bool AiEnabled,
    string? AiName,
    string? Greeting,
    IReadOnlyList<string>? Suggestions);

/// <summary>Product card rendered inside an assistant answer (FR-5: available + non-stale only).</summary>
public sealed record AiProductCardItem(Guid ProductId, string Name, decimal Price, string? ImageUrl);

/// <summary>I3 concierge — store card rendered inside a concierge answer (cross-tenant
/// recommendations; actions deep-link to the store's chat surfaces).
/// I4.5: HasBooking/BookingLink = dual-flow chip "Đặt lịch" (link resolve sẵn
/// server-side — cross-domain KL URL hoạt động cả trên Directory).</summary>
public sealed record AiStoreCardItem(
    Guid TenantId,
    string Name,
    string? Slug,
    string? Address,
    string? LogoUrl,
    bool HasBooking = false,
    string? BookingLink = null);

/// <summary>I4.5 concierge — service/offering hit cross-tenant (booking catalog).
/// Click → BookingLink vào booking flow của tenant sở hữu.</summary>
public sealed record AiOfferingCardItem(
    Guid OfferingId,
    Guid TenantId,
    string? TenantSlug,
    string TenantName,
    string DisplayName,
    decimal Price,
    int DurationMinutes,
    string? BookingLink);

public sealed record AiChatResult(
    string Answer,
    IReadOnlyList<AiProductCardItem> Products,
    IReadOnlyList<string> SourceIds,
    double Confidence,
    bool Refused,
    string? RefuseReason,
    bool StaleData,
    bool Degraded,
    /// <summary>W3e "did you mean" — corrected term when the question found no
    /// facts but fuzzy-matched the tenant vocabulary. Widget shows a tap-to-send chip.</summary>
    string? Suggestion = null,
    /// <summary>Corpus coverage (2026-11-26): server found no verified data → widget
    /// shows the "chat với chủ quán" handoff chip (chat/call the shop directly).</summary>
    bool OfferHandoff = false,
    /// <summary>I3 concierge — recommended stores (empty for tenant-scoped answers).</summary>
    IReadOnlyList<AiStoreCardItem>? Stores = null,
    /// <summary>I4.5 concierge — service/offering hits cross-tenant (booking-intent).</summary>
    IReadOnlyList<AiOfferingCardItem>? Offerings = null);

/// <summary>
/// Refused = assistant could not/would not answer (policy refuse, rate-limit, or local
/// transport fallback) — Task AI-P8 shows the "Hỏi chủ quán trực tiếp" handoff chip on it.
/// Server history payloads without `refused` deserialize to false (backward compatible).
/// </summary>
public sealed record AiSessionMessage(
    string Role,
    string Content,
    IReadOnlyList<AiProductCardItem> Products,
    DateTime CreatedAtUtc,
    bool Refused = false,
    string? Suggestion = null,
    /// <summary>Corpus had no data for this answer → handoff chip (same as Refused).</summary>
    bool OfferHandoff = false,
    /// <summary>I3 concierge — store cards on a live concierge answer (history payloads
    /// may omit it; treated as empty).</summary>
    IReadOnlyList<AiStoreCardItem>? Stores = null,
    /// <summary>I4.5 concierge — offering cards on a live answer (history payloads
    /// may omit it; treated as empty).</summary>
    IReadOnlyList<AiOfferingCardItem>? Offerings = null);
