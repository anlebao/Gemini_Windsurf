using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.Text.Json;
using VanAn.CoreHub.Services.Priority;
using VanAn.Gateway.Filters;
using VanAn.Gateway.Services;

namespace VanAn.Gateway.Controllers;

/// <summary>
/// PR4B (task_pr4b §4.2+§4.6): internal consent + AI-assist surface.
/// Service-to-service only — [InternalApiKey] (X-Internal-Api-Key), never browser-reachable.
///
/// Sessions live on ShopERP SQLite (canonical) — ShopERP validates session/staff trước,
/// Gateway chỉ trả lời consent authoritative (PR1B trên PG). check-guidance payload
/// = {tenantId, customerId}; guidance/assist re-check consent + EnableAiGuidance +
/// forward sanitized payload (KHÔNG kèm customerId) sang TenantAI.
/// </summary>
[ApiController]
[Route("api/internal/priority")]
[AllowAnonymous]
[InternalApiKey]
public class InternalPriorityConsentController(
    IPriorityGuidanceConsentService consentService,
    TenantAiForwarder? aiForwarder = null) : ControllerBase
{
    public sealed record ConsentCheckRequest(Guid TenantId, Guid CustomerId);

    /// <summary>POST /api/internal/priority/consent/check-guidance → {allowed, denyReason}</summary>
    [HttpPost("consent/check-guidance")]
    public async Task<IActionResult> CheckGuidance([FromBody] ConsentCheckRequest req, CancellationToken ct)
    {
        Response.Headers.CacheControl = "no-store";
        if (req.TenantId == Guid.Empty || req.CustomerId == Guid.Empty)
            return Ok(new { allowed = false, denyReason = "tenant_mismatch" });

        var decision = await consentService.CheckAsync(req.TenantId, req.CustomerId, ct);
        return Ok(new { allowed = decision.Allowed, denyReason = decision.DenyReason });
    }

    // ── AI assist ────────────────────────────────────────────────────────────

    public sealed record AssistLabelInput(string Kind, string Text);
    public sealed record AssistRequest(
        Guid TenantId,
        Guid CustomerId,
        Guid SessionRef,
        IReadOnlyList<AssistLabelInput>? Labels,
        IReadOnlyList<string>? ConstraintTexts,
        IReadOnlyList<string>? RuleSummaries,
        string? Locale);

    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web);

    /// <summary>
    /// POST /api/internal/priority/guidance/assist — re-check consent + EnableAiGuidance,
    /// strip identity trước khi forward (G-6). Upstream fail → 200 degraded (G-8).
    /// </summary>
    [HttpPost("guidance/assist")]
    public async Task<IActionResult> Assist([FromBody] AssistRequest req, CancellationToken ct)
    {
        Response.Headers.CacheControl = "no-store";
        if (req.TenantId == Guid.Empty || req.CustomerId == Guid.Empty || req.SessionRef == Guid.Empty)
            return Ok(new { status = "unavailable", text = (string?)null, cautions = Array.Empty<string>() });

        // 1. Re-check consent (revoke giữa 2 call phải chặn — G-4 không cache).
        var consent = await consentService.CheckAsync(req.TenantId, req.CustomerId, ct);
        if (!consent.Allowed)
            return Ok(new { status = "refused", text = (string?)null, cautions = new[] { consent.DenyReason ?? "consent" } });

        // 2. Tenant opt-in (G-7 default OFF).
        if (!await consentService.IsAiGuidanceEnabledAsync(req.TenantId, ct)
            || aiForwarder is null || !aiForwarder.PriorityGuidanceConfigured)
            return Ok(new { status = "disabled", text = (string?)null, cautions = Array.Empty<string>() });

        // 3. Sanitize caps lần hai — CustomerId KHÔNG forward sang TenantAI.
        var labels = (req.Labels ?? Array.Empty<AssistLabelInput>())
            .Take(8)
            .Select(l => new { kind = Trunc(l.Kind, 24), text = Trunc(l.Text, 120) })
            .ToList();
        var constraints = (req.ConstraintTexts ?? Array.Empty<string>()).Take(8).Select(t => Trunc(t, 120)).ToList();
        var summaries = (req.RuleSummaries ?? Array.Empty<string>()).Take(8).Select(t => Trunc(t, 120)).ToList();

        var upstream = await aiForwarder.PriorityGuidanceAssistAsync(
            req.TenantId,
            $"pg-{req.SessionRef:N}-{DateTime.UtcNow:yyyyMMddHHmm}",
            new
            {
                requestId = $"pg-{req.SessionRef:N}-{DateTime.UtcNow:HHmmss}",
                locale = string.IsNullOrWhiteSpace(req.Locale) ? "vi-VN" : Trunc(req.Locale, 16),
                labels,
                constraintTexts = constraints,
                ruleSummaries = summaries
            }, ct);

        // 4. Upstream fail → 200 degraded; parse TenantAI contract response.
        if (upstream is null || upstream.StatusCode is < 200 or >= 300 || string.IsNullOrWhiteSpace(upstream.Body))
            return Ok(new { status = "unavailable", text = (string?)null, cautions = Array.Empty<string>() });

        try
        {
            using var doc = JsonDocument.Parse(upstream.Body);
            var root = doc.RootElement;
            var status = root.TryGetProperty("status", out var s) ? s.GetString() ?? "unavailable" : "unavailable";
            var text = root.TryGetProperty("text", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString() : null;
            var cautions = root.TryGetProperty("cautions", out var c) && c.ValueKind == JsonValueKind.Array
                ? c.EnumerateArray().Select(e => e.GetString() ?? "").Where(x => x.Length > 0).Take(8).ToArray()
                : Array.Empty<string>();
            return Ok(new { status, text, cautions });
        }
        catch (JsonException)
        {
            return Ok(new { status = "unavailable", text = (string?)null, cautions = Array.Empty<string>() });
        }
    }

    private static string Trunc(string? s, int max)
        => s is null ? string.Empty : (s.Length <= max ? s : s[..max]);
}
