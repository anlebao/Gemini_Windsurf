using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Caching.Memory;
using VanAn.Gateway.Services;
using VanAn.Shared.Domain.Common;

namespace VanAn.Gateway.Controllers;

/// <summary>
/// Interaction Ecosystem I3 (2026-11-29) — platform AI concierge, cross-tenant "find me X".
///
/// POST /api/public/concierge/chat            — concierge chat (anonymous + concierge-public)
/// GET  /api/public/concierge/widget-config   — platform widget config (no tenant bound)
/// GET  /api/public/concierge/sessions/{sid}/messages — concierge session resume
///
/// Design (task_i3_concierge_handoff_bridge):
/// - Platform-scope — deliberately does NOT resolve a tenant from Host/client (T-I12:
///   Directory SSR host is not a KhachLinkInstance). Candidates come from the public
///   search services verbatim (anti-drift: no bespoke matcher).
/// - The candidates are the ONLY facts sent upstream (T-I1/T-I8); tenant-controlled
///   text is sanitized before the prompt (concierge service sanitizes again).
/// - Metering/attribution: platform pseudo-tenant (Q-I3-2) — NEVER the recommended
///   tenant (unfair billing + gaming incentive). `concierge.chat` MeterOnly here;
///   vanan-ai meters ai.chat.message/degraded under the same platform tenant.
/// - Degrade: forwarder off/upstream fail → deterministic template answer + the same
///   structured results — concierge stays useful without the LLM (T-I7).
/// </summary>
[ApiController]
[Route("api/public/concierge")]
[EnableRateLimiting("concierge-public")]
public class ConciergeController(
    ITenantSearchService tenantSearch,
    IFeaturedProductSearchService productSearch,
    TenantAiForwarder forwarder,
    IMemoryCache memoryCache,
    IConfiguration configuration,
    ILogger<ConciergeController> logger,
    IMeteringClient? metering = null) : ControllerBase
{
    /// <summary>I3/Q2: well-known platform pseudo-tenant — concierge sessions/messages/
    /// metering are attributed here, never to the recommended tenant. NOT the
    /// "global feature-settings" sentinel (000...001) used by ShopFeatureSettings.</summary>
    internal static readonly Guid PlatformTenantId = Guid.Parse("00000000-0000-0000-0000-00000000c1e1");

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private bool ConciergeEnabled => configuration.GetValue("Concierge:Enabled", true);
    private int SessionCap => configuration.GetValue("Concierge:SessionCap", 20);

    /// <summary>Concierge chat — deterministic candidates → upstream LLM orchestration
    /// (or template fallback). Session cap mirrors the tenant-ai chat (default 20/h).</summary>
    [HttpPost("chat")]
    [AllowAnonymous]
    public async Task<IActionResult> Chat([FromBody] ConciergeChatRequest request, CancellationToken ct = default)
    {
        if (request is null || string.IsNullOrWhiteSpace(request.SessionId) || request.SessionId.Length > 64
            || string.IsNullOrWhiteSpace(request.MessageId) || request.MessageId.Length > 56
            || string.IsNullOrWhiteSpace(request.Text) || request.Text.Length > 2000)
            return BadRequest(new { aiEnabled = false, message = "Tin nhắn không hợp lệ." });

        if (!ConciergeEnabled)
            return Ok(new { aiEnabled = false, message = "Trợ lý đang tạm nghỉ." });

        if (!TryAcquireSessionSlot(request.SessionId))
            return StatusCode(StatusCodes.Status429TooManyRequests,
                new { aiEnabled = false, message = "Bạn đã gửi quá nhiều tin nhắn trong giờ này. Vui lòng thử lại sau." });

        var keyword = request.Text.Trim();

        // Deterministic candidates — reuse the public search services verbatim.
        // Product hits contribute their OWNER stores (GetStoreInfoMapAsync batch, no N+1)
        // so "tìm trà sữa" surfaces the shops that actually sell it.
        var storeResult = await tenantSearch.SearchAsync(keyword, null, null, ct);
        var productResult = await productSearch.SearchAsync(keyword, ct);

        var stores = storeResult.Results.Take(5).ToList();
        var products = productResult.Products.Take(5).ToList();

        var ownerIds = products.Select(p => p.TenantId.Value).Distinct()
            .Where(id => stores.All(s => s.Id != id)).ToList();
        if (ownerIds.Count > 0)
        {
            var owners = await tenantSearch.GetStoreInfoMapAsync(ownerIds, ct);
            foreach (var id in ownerIds)
            {
                if (owners.TryGetValue(id, out var owner) && stores.Count < 6)
                    stores.Add(owner);
            }
        }

        var storeItems = stores
            .Select(s => new ConciergeStoreItem(s.Id, Sanitize(s.Name, 120), s.Slug,
                Sanitize(s.Address, 160), s.LogoUrl))
            .ToList();

        var context = storeItems
            .Select(s => new ConciergeContextWireItem("store", s.Name,
                string.IsNullOrEmpty(s.Address) ? null : s.Address))
            .Concat(products.Select(p =>
            {
                var ownerName = stores.FirstOrDefault(s => s.Id == p.TenantId.Value)?.Name;
                var detail = $"{(p.DisplayPrice > 0 ? $"{p.DisplayPrice:N0}đ" : "")}"
                    + (ownerName is { Length: > 0 } ? $" · {Sanitize(ownerName, 80)}" : "");
                return new ConciergeContextWireItem("product", Sanitize(p.DisplayName, 120),
                    detail.Trim().TrimStart('·').Trim());
            }))
            .ToList();

        string answer;
        var degraded = false;
        if (_forwarder.IsEnabled)
        {
            var result = await _forwarder.ConciergeChatAsync(
                PlatformTenantId, request.SessionId.Trim(), request.MessageId.Trim(),
                request.Text, context, ct);
            if (result?.StatusCode is >= 200 and < 300 && result.Body is not null)
            {
                var parsed = JsonSerializer.Deserialize<ConciergeUpstreamResponse>(result.Body, Json);
                answer = !string.IsNullOrWhiteSpace(parsed?.Answer) ? parsed!.Answer! : FallbackAnswer(context.Count);
                degraded = parsed?.Degraded ?? true;
            }
            else
            {
                if (result != null)
                    logger.LogWarning("Concierge upstream {Status}", result.StatusCode);
                degraded = true;
                answer = FallbackAnswer(context.Count);
            }
        }
        else
        {
            degraded = true;
            answer = FallbackAnswer(context.Count);
        }

        // KPI concierge.chat (i0_kpi_mapping) — MeterOnly, hashed sessionRef, platform tenant.
        if (metering is not null)
        {
            var sessionRef = Convert.ToHexString(
                SHA256.HashData(Encoding.UTF8.GetBytes(request.SessionId.Trim())))[..16];
            var channel = NormalizeChannel(request.Channel) ?? "concierge";
            _ = metering.RecordUsageBatchAsync([
                new MeteringUsageEvent(PlatformTenantId, "concierge.chat", 1, "message", DateTime.UtcNow,
                    $"concierge:{request.SessionId.Trim()}:{request.MessageId.Trim()}",
                    TaskRef: request.MessageId.Trim(),
                    MetadataJson: $"{{\"channel\":\"{channel}\",\"sessionRef\":\"{sessionRef}\"}}")
            ], ct: CancellationToken.None);
        }

        return Ok(new
        {
            answer,
            degraded,
            stores = storeItems,
            matchStrategy = storeResult.MatchStrategy,
            didYouMean = storeResult.DidYouMean
        });
    }

    /// <summary>Platform widget config — 200 always; aiEnabled=false hides the widget
    /// (same contract as the tenant surface: feature off ≠ error).</summary>
    [HttpGet("widget-config")]
    [AllowAnonymous]
    public IActionResult GetWidgetConfig()
    {
        if (!ConciergeEnabled)
            return Ok(new { aiEnabled = false });
        return Ok(new
        {
            aiEnabled = true,
            aiName = "Trợ lý Vạn An",
            greeting = "Chào bạn! Mình có thể giúp tìm cửa hàng, món ăn hay dịch vụ phù hợp — bạn đang cần gì?",
            suggestions = new[]
            {
                "Tìm quán cà phê gần đây",
                "Cửa hàng nào đang mở cửa?",
                "Tìm món ăn vặt"
            }
        });
    }

    /// <summary>Concierge session resume — platform ctx; vanan-ai enforces session-tenant match.</summary>
    [HttpGet("sessions/{sessionId}/messages")]
    [AllowAnonymous]
    public async Task<IActionResult> GetSessionMessages(string sessionId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(sessionId) || sessionId.Length > 64)
            return BadRequest(new { message = "Session không hợp lệ." });
        if (!_forwarder.IsEnabled)
            return StatusCode(StatusCodes.Status503ServiceUnavailable,
                new { aiEnabled = false, message = "Trợ lý tạm nghỉ." });

        var result = await _forwarder.GetSessionMessagesAsync(PlatformTenantId, sessionId, ct);
        if (result is null)
            return StatusCode(StatusCodes.Status503ServiceUnavailable,
                new { aiEnabled = false, message = "Trợ lý tạm nghỉ." });
        if (result.StatusCode is >= 200 and < 300 && result.Body is not null)
            return Content(result.Body, "application/json");
        return StatusCode(StatusCodes.Status503ServiceUnavailable,
            new { aiEnabled = false, message = "Trợ lý tạm nghỉ." });
    }

    private static string FallbackAnswer(int contextCount)
        => contextCount > 0
            ? "Mình tìm thấy một số kết quả phù hợp bên dưới — bạn có thể nhắn trực tiếp cửa hàng để hỏi thêm nhé."
            : "Mình chưa tìm thấy kết quả phù hợp — bạn thử mô tả cụ thể hơn (món ăn, khu vực, dịch vụ cần tìm) nhé.";

    /// <summary>T-I8 mirror — tenant-controlled text bound for the wire/prompt: drop control
    /// + structural chars, cap length (upstream sanitizes again before the LLM sees it).</summary>
    private static string Sanitize(string? value, int max)
    {
        if (string.IsNullOrWhiteSpace(value)) return string.Empty;
        var v = value.Trim();
        if (v.Length > max) v = v[..max];
        var sb = new StringBuilder(v.Length);
        foreach (var c in v)
        {
            if (char.IsControl(c) || c is '<' or '>' or '{' or '}' or '[' or ']' or '|' or '`')
                sb.Append(' ');
            else
                sb.Append(c);
        }
        return string.Join(' ', sb.ToString().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    }

    /// <summary>Surface attribution for concierge.chat metadata — allowlist, else null.</summary>
    private static string? NormalizeChannel(string? channel)
        => channel is "khachlink_home" or "directory_concierge" ? channel : null;

    /// <summary>Session cap: fixed window per session, 1h — same shape as TenantAi:SessionCap.</summary>
    private bool TryAcquireSessionSlot(string sessionId)
    {
        var key = $"concierge:cap:{sessionId}";
        var count = memoryCache.GetOrCreate(key, entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = TimeSpan.FromHours(1);
            return 0;
        });
        if (count >= SessionCap) return false;
        memoryCache.Set(key, count + 1, TimeSpan.FromHours(1));
        return true;
    }

    private readonly ITenantSearchService _tenantSearch = tenantSearch;
    private readonly IFeaturedProductSearchService _productSearch = productSearch;
    private readonly TenantAiForwarder _forwarder = forwarder;

    private sealed record ConciergeUpstreamResponse(string? Answer, bool Degraded);
    private sealed record ConciergeStoreItem(Guid TenantId, string Name, string? Slug, string? Address, string? LogoUrl);
}

/// <summary>I3 — concierge chat request (anonymous; sessionId/messageId client-generated,
/// messageId is the end-to-end idempotency key).</summary>
public class ConciergeChatRequest
{
    public string? SessionId { get; set; }
    public string? MessageId { get; set; }
    public string? Text { get; set; }
    /// <summary>Surface attribution: khachlink_home | directory_concierge (allowlist).</summary>
    public string? Channel { get; set; }
}
