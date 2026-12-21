using System.Net.Http.Json;
using System.Text.Json;

namespace VanAn.Gateway.Services;

/// <summary>Wire DTOs for the gateway → vanan-ai forward (SRS v1.1 §6.1, camelCase on the wire).</summary>
public sealed record TenantAiChatForwardRequest(
    string SessionId, string MessageId, string Text, string? Locale, string? Channel);

public sealed record TenantAiForwardResult(int StatusCode, string? Body);

/// <summary>I5-P2 — wire mirror của vanan-ai ProductKnowledgeItem (camelCase on the wire).</summary>
public sealed record PlatformCorpusItem(
    Guid ProductId, string Name, string? Description, decimal Price, int? Calories,
    IReadOnlyList<string>? Ingredients, IReadOnlyList<string>? Allergens,
    bool Available, string? CategoryName);

/// <summary>
/// Task AI-P4 — thin, fail-safe forwarder into the independent vanan-ai service.
/// Registered as a typed HttpClient (timeout 35s > LLM 30s; X-Caller-Id + X-Ai-Key default headers in DI).
/// Signs a fresh tenant context per request (HMAC-SHA256, TTL 2ph, requestId = caller-supplied id).
///
/// Guarantees: NEVER throws into business code — transport errors / timeout → return null
/// (controller maps to 503 graceful). Missing TenantAi:BaseUrl or CtxSigningSecret → self-disables
/// (IsEnabled=false) so staging/main-sln works without the AI service deployed.
/// </summary>
public sealed class TenantAiForwarder
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly HttpClient _http;
    private readonly ILogger<TenantAiForwarder> _logger;
    private readonly string? _signingSecret;
    private readonly string _callerId;
    private readonly string? _ingestCallerId;
    private readonly string? _ingestCallerKey;
    private readonly string? _priorityCallerId;
    private readonly string? _priorityCallerKey;

    public TenantAiForwarder(HttpClient http, IConfiguration config, ILogger<TenantAiForwarder> logger)
    {
        _http = http;
        // BaseAddress must end with "/" or relative "v1/..." paths drop the last segment.
        if (http.BaseAddress is { } b && !b.OriginalString.EndsWith('/'))
            http.BaseAddress = new Uri(b.OriginalString + "/");
        _logger = logger;
        _callerId = config["TenantAi:CallerId"] ?? "gateway";
        _signingSecret = config["TenantAi:CtxSigningSecret"];
        IsEnabled = http.BaseAddress is not null && !string.IsNullOrWhiteSpace(_signingSecret);
        if (!IsEnabled)
            logger.LogWarning("TenantAi forwarder disabled — TenantAi:BaseUrl/CtxSigningSecret not configured.");
        // I5-P2: dedicated ingest caller (gateway-ingest — scope "ingest", platform-tenant only).
        _ingestCallerId = config["TenantAi:PlatformIngestCallerId"];
        _ingestCallerKey = config["TenantAi:PlatformIngestCallerKey"];
        // PR4B: dedicated priority-guidance caller (scope "priority-guidance" — KHÔNG public-chat).
        _priorityCallerId = config["TenantAi:PriorityGuidanceCallerId"];
        _priorityCallerKey = config["TenantAi:PriorityGuidanceCallerKey"];
    }

    public bool IsEnabled { get; }

    /// <summary>I5-P2 — đủ config cho platform ingest caller (độc lập chat caller).</summary>
    public bool IngestConfigured => !string.IsNullOrWhiteSpace(_ingestCallerId) && !string.IsNullOrWhiteSpace(_ingestCallerKey);

    /// <summary>PR4B — đủ config cho priority-guidance caller (độc lập chat/ingest caller).</summary>
    public bool PriorityGuidanceConfigured => !string.IsNullOrWhiteSpace(_priorityCallerId) && !string.IsNullOrWhiteSpace(_priorityCallerKey);

    /// <summary>POST /v1/chat with a signed tenant ctx (requestId = messageId — dedupe key end-to-end).</summary>
    public Task<TenantAiForwardResult?> ChatAsync(
        Guid tenantId, string sessionId, string messageId, string text, string? locale,
        string? channel, CancellationToken ct)
        => SendAsync(HttpMethod.Post, "v1/chat", tenantId, messageId,
            JsonContent.Create(new TenantAiChatForwardRequest(sessionId, messageId, text, locale, channel), options: Json), ct);

    /// <summary>GET /v1/config/widget — widget enable gate + aiName/greeting/suggestions.</summary>
    public Task<TenantAiForwardResult?> GetWidgetConfigAsync(Guid tenantId, string requestId, CancellationToken ct)
        => SendAsync(HttpMethod.Get, "v1/config/widget", tenantId, requestId, content: null, ct);

    /// <summary>I5-P2 — POST /v1/knowledge/products:batch (fullSync) cho platform corpus.
    /// ctx tenant = PlatformTenant; caller headers override = gateway-ingest (scope ingest,
    /// allowlist platform tenant — không ghi được corpus tenant thật).</summary>
    public Task<TenantAiForwardResult?> IngestPlatformCorpusAsync(
        IReadOnlyList<PlatformCorpusItem> items, string sourceVersion, string idempotencyKey, CancellationToken ct)
        => SendAsync(HttpMethod.Post, "v1/knowledge/products:batch",
            VanAn.Shared.Domain.Common.PlatformIds.PlatformTenant, idempotencyKey,
            JsonContent.Create(new { fullSync = true, sourceVersion, items }, options: Json), ct,
            ingestCaller: true, idempotencyKeyHeader: idempotencyKey);

    /// <summary>PR4B — POST /v1/priority/guidance-assist (no-persistence completion).
    /// Payload đã sanitize phía ShopERP (không customerId); Gateway re-check consent trước khi gọi.</summary>
    public Task<TenantAiForwardResult?> PriorityGuidanceAssistAsync(
        Guid tenantId, string requestId, object body, CancellationToken ct)
        => SendAsync(HttpMethod.Post, "v1/priority/guidance-assist", tenantId, requestId,
            JsonContent.Create(body, options: Json), ct, priorityCaller: true);

    /// <summary>GET /v1/chat/sessions/{sid}/messages — session resume history.</summary>
    public Task<TenantAiForwardResult?> GetSessionMessagesAsync(Guid tenantId, string sessionId, CancellationToken ct)
        => SendAsync(HttpMethod.Get, $"v1/chat/sessions/{Uri.EscapeDataString(sessionId)}/messages",
            tenantId, $"hist-{sessionId}", content: null, ct);

    private async Task<TenantAiForwardResult?> SendAsync(
        HttpMethod method, string path, Guid tenantId, string requestId, HttpContent? content,
        CancellationToken ct, bool ingestCaller = false, bool priorityCaller = false, string? idempotencyKeyHeader = null)
    {
        if (!IsEnabled) return null;
        try
        {
            var callerId = ingestCaller ? _ingestCallerId!
                         : priorityCaller ? _priorityCallerId!
                         : _callerId;
            var (ctxHeader, sig) = TenantAiContextSigner.Sign(
                TenantAiContextSigner.CreatePayload(tenantId, callerId, requestId), _signingSecret!);
            using var req = new HttpRequestMessage(method, path);
            req.Headers.TryAddWithoutValidation("X-Tenant-Ctx", ctxHeader);
            req.Headers.TryAddWithoutValidation("X-Tenant-Ctx-Sig", sig);
            if (ingestCaller)
            {
                // Per-request headers override the typed client's defaults (gateway public-chat caller).
                req.Headers.TryAddWithoutValidation("X-Caller-Id", _ingestCallerId);
                req.Headers.TryAddWithoutValidation("X-Ai-Key", _ingestCallerKey);
            }
            if (priorityCaller)
            {
                req.Headers.TryAddWithoutValidation("X-Caller-Id", _priorityCallerId);
                req.Headers.TryAddWithoutValidation("X-Ai-Key", _priorityCallerKey);
            }
            if (idempotencyKeyHeader is not null)
                req.Headers.TryAddWithoutValidation("Idempotency-Key", idempotencyKeyHeader);
            req.Content = content;
            using var resp = await _http.SendAsync(req, ct);
            var body = resp.Content is null ? null : await resp.Content.ReadAsStringAsync(ct);
            return new TenantAiForwardResult((int)resp.StatusCode, body);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            _logger.LogWarning(ex, "TenantAi forward failed ({Method} {Path})", method, path);
            return null;
        }
    }
}
