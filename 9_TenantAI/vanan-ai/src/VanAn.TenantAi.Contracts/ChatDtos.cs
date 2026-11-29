namespace VanAn.TenantAi.Contracts;

/// <summary>SRS v1.1 §6.1 — public chat wire DTOs (caller `gateway`, scope public-chat).</summary>
public sealed record ChatRequest(
    string SessionId,
    string MessageId,
    string Text,
    string? Locale = null,
    /// <summary>Surface attribution (ai_link | khachlink_storefront | website_widget |
    /// extension | android). Sanitized server-side; lands on ConversationSession.Channel
    /// and Metering usage MetadataJson.</summary>
    string? Channel = null);

public sealed record ChatProductDto(
    Guid ProductId,
    string Name,
    decimal Price,
    string? ImageUrl);

public sealed record ChatResponse(
    string Answer,
    IReadOnlyList<ChatProductDto> Products,
    IReadOnlyList<string> SourceIds,
    double Confidence,
    bool Refused,
    string? RefuseReason,
    bool StaleData,
    bool Degraded,
    /// <summary>W3e "did you mean" — corrected term/question when retrieval found
    /// nothing but a near-match exists in the tenant vocabulary. Null otherwise.</summary>
    string? Suggestion = null,
    /// <summary>True when the tenant corpus had no verified data for the question —
    /// the widget shows the "chat với chủ quán" handoff chip so the customer can
    /// reach the shop directly instead of hitting a dead end.</summary>
    bool OfferHandoff = false);

/// <summary>SRS v1.1 §6.1 — session history (GET /v1/chat/sessions/{sid}/messages).</summary>
public sealed record SessionMessageDto(
    string Role,
    string Content,
    IReadOnlyList<ChatProductDto> Products,
    DateTime CreatedAtUtc);

public sealed record SessionMessagesResponse(
    string SessionId,
    IReadOnlyList<SessionMessageDto> Messages);

/// <summary>Interaction Ecosystem I3 — platform concierge wire DTOs (POST /v1/concierge/chat).
/// Cross-tenant "find me X" — the pipeline reads ONLY the context items below; it never
/// touches tenant knowledge or free-form queries (T-I1).</summary>
public sealed record ConciergeContextItem(
    /// <summary>"store" | "product".</summary>
    string Kind,
    string Name,
    string? Detail = null);

public sealed record ConciergeChatRequest(
    string SessionId,
    string MessageId,
    string Text,
    string? Locale = null,
    /// <summary>Deterministic candidates the Gateway verified — the sole facts the concierge
    /// may cite (T-I8: fields are sanitized again server-side before entering the prompt).</summary>
    IReadOnlyList<ConciergeContextItem>? Context = null);

public sealed record ConciergeChatResponse(string Answer, bool Degraded);

/// <summary>SRS v1.1 §6.1 — GET /v1/config/widget. aiEnabled=false → client hides the widget.</summary>
public sealed record WidgetConfigResponse(
    bool AiEnabled,
    string? AiName,
    string? Greeting,
    IReadOnlyList<string>? Suggestions);
