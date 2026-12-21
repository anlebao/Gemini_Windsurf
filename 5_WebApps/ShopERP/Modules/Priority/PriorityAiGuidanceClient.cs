using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace VanAn.ShopERP.Modules.Priority;

/// <summary>PR4B G-6: payload ShopERP → Gateway cho AI assist — labels dạng text tối đa.</summary>
public sealed record PriorityGuidanceLabelInput(string Kind, string Text);

/// <summary>
/// Call args cho AI assist. CustomerId đi tới Gateway internal (re-check consent) nhưng
/// KHÔNG BAO GIỜ được forward sang TenantAI — boundary strip ở Gateway controller.
/// </summary>
public sealed record PriorityAiGuidanceAssistCall(
    Guid TenantId,
    Guid CustomerId,
    Guid SessionRef,
    IReadOnlyList<PriorityGuidanceLabelInput> Labels,
    IReadOnlyList<string> ConstraintTexts,
    IReadOnlyList<string> RuleSummaries,
    string Locale);

/// <summary>AI assist result — Status: unavailable | disabled | ready | refused.</summary>
public sealed record PriorityAiGuidanceResult(
    string Status,
    string? Text,
    IReadOnlyList<string>? Cautions);

/// <summary>
/// PR4B §4.3/G-8: AI assist qua Gateway internal endpoint. Outage/timeout → null
/// (caller trả rule cards + status unavailable). Không gọi /v1/chat (G-5).
/// </summary>
public interface IPriorityAiGuidanceClient
{
    Task<PriorityAiGuidanceResult?> AssistAsync(PriorityAiGuidanceAssistCall call, CancellationToken ct = default);
}

public sealed class PriorityAiGuidanceClient(
    IHttpClientFactory httpClientFactory,
    ILogger<PriorityAiGuidanceClient>? logger = null) : IPriorityAiGuidanceClient
{
    private static readonly JsonSerializerOptions JsonOpts = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    public async Task<PriorityAiGuidanceResult?> AssistAsync(PriorityAiGuidanceAssistCall call, CancellationToken ct = default)
    {
        try
        {
            var client = httpClientFactory.CreateClient("GatewayInternal");
            var resp = await client.PostAsJsonAsync(
                "/api/internal/priority/guidance/assist",
                new
                {
                    tenantId = call.TenantId,
                    customerId = call.CustomerId,
                    sessionRef = call.SessionRef,
                    labels = call.Labels,
                    constraintTexts = call.ConstraintTexts,
                    ruleSummaries = call.RuleSummaries,
                    locale = call.Locale
                }, JsonOpts, ct);
            if (!resp.IsSuccessStatusCode)
            {
                logger?.LogDebug("AI guidance assist HTTP {Status} (tenant {TenantId})", (int)resp.StatusCode, call.TenantId);
                return new PriorityAiGuidanceResult("unavailable", null, null);
            }

            var dto = await resp.Content.ReadFromJsonAsync<AssistDto>(JsonOpts, ct);
            return dto is null
                ? new PriorityAiGuidanceResult("unavailable", null, null)
                : new PriorityAiGuidanceResult(dto.Status ?? "unavailable", dto.Text, dto.Cautions);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            logger?.LogWarning(ex, "AI guidance assist transport error — degraded");
            return new PriorityAiGuidanceResult("unavailable", null, null);
        }
    }

    private sealed record AssistDto(string? Status, string? Text, IReadOnlyList<string>? Cautions);
}
