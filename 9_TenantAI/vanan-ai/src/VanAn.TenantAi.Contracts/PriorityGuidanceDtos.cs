namespace VanAn.TenantAi.Contracts;

/// <summary>
/// PR4B (task_pr4b §4.5, G-6): priority guidance assist — completion-only, no persistence.
/// Payload đã sanitize tại Gateway (customerId/name/phone KHÔNG có trong schema).
/// </summary>
public sealed record PriorityGuidanceLabelInput(string Kind, string Text);

public sealed record PriorityGuidanceAssistRequest(
    string RequestId,
    string Locale,
    IReadOnlyList<PriorityGuidanceLabelInput> Labels,
    IReadOnlyList<string> ConstraintTexts,
    IReadOnlyList<string> RuleSummaries);

/// <summary>Status: ready | unavailable | refused. Degraded=true khi LLM off/error/malformed.</summary>
public sealed record PriorityGuidanceAssistResponse(
    string Status,
    string? Text,
    IReadOnlyList<string> Cautions,
    bool Degraded);
