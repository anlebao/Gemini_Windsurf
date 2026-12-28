using System.Net.Http.Json;

namespace VanAn.KhachLink.Services.Http;

/// <summary>
/// PR-B (magic QR onboarding): consume bootstrap token + subscribe plan sau auto-login.
/// Consume là anonymous (bootstrap token là proof-of-possession); subscribe-plan cần
/// X-Customer-Token vừa nhận được từ consume.
/// </summary>
public class PriorityMagicHttpService(IHttpClientFactory httpClientFactory, ILogger<PriorityMagicHttpService> logger)
{
    private readonly HttpClient _httpClient = httpClientFactory.CreateClient("gateway");
    private readonly ILogger<PriorityMagicHttpService> _logger = logger;

    public sealed record ConsumeResult(
        bool Success,
        string? Error,
        string? CustomerToken,
        Guid CustomerId,
        string? PlanCode);

    public sealed record SubscribeResult(
        bool Success,
        string? Error,
        string? CheckoutUrl);

    /// <summary>POST /api/v1/priority/bootstrap/consume — anonymous.</summary>
    public async Task<ConsumeResult> ConsumeAsync(Guid tenantId, string token, CancellationToken ct = default)
    {
        try
        {
            var resp = await _httpClient.PostAsJsonAsync("/api/v1/priority/bootstrap/consume",
                new { tenantId, token }, ct);
            var body = await resp.Content.ReadFromJsonAsync<ConsumeWire>(cancellationToken: ct);
            if (!resp.IsSuccessStatusCode)
                return new ConsumeResult(false, body?.Error ?? "token_invalid", null, Guid.Empty, null);
            if (string.IsNullOrWhiteSpace(body?.CustomerToken))
                return new ConsumeResult(false, "token_invalid", null, Guid.Empty, null);
            return new ConsumeResult(true, null, body.CustomerToken, body.CustomerId, body.PlanCode);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Magic consume failed");
            return new ConsumeResult(false, "network_error", null, Guid.Empty, null);
        }
    }

    /// <summary>POST /api/v1/priority/membership/subscribe-plan — với customer token vừa consume.</summary>
    public async Task<SubscribeResult> SubscribeAsync(string planCode, string customerToken, string? returnUrl, CancellationToken ct = default)
    {
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, "/api/v1/priority/membership/subscribe-plan");
            req.Headers.Add("X-Customer-Token", customerToken);
            req.Content = JsonContent.Create(new { planCode, returnUrl });
            var resp = await _httpClient.SendAsync(req, ct);
            var body = await resp.Content.ReadFromJsonAsync<SubscribeWire>(cancellationToken: ct);
            if (resp.StatusCode == System.Net.HttpStatusCode.Conflict)
                return new SubscribeResult(false, "already_subscribed", null);
            if (!resp.IsSuccessStatusCode)
                return new SubscribeResult(false, body?.Error ?? "subscribe_failed", null);
            return new SubscribeResult(true, null, body?.CheckoutUrl);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Magic subscribe failed");
            return new SubscribeResult(false, "network_error", null);
        }
    }

    /// <summary>POST /api/v1/priority/opt-in — grant 3 required consents + enable priority.</summary>
    public async Task OptInAsync(Guid tenantId, string customerToken, CancellationToken ct = default)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, "/api/v1/priority/opt-in");
        req.Headers.Add("X-Customer-Token", customerToken);
        req.Content = JsonContent.Create(new
        {
            tenantId,
            grants = new[]
            {
                new { purpose = "IdentityProcessing", accepted = true },
                new { purpose = "Presence", accepted = true },
                new { purpose = "ProfileSharing", accepted = true }
            },
            idempotencyKey = $"magic-optin:{tenantId:N}:{Guid.NewGuid():N}",
            evidenceReference = "magic-qr-counter:v1"
        });
        var resp = await _httpClient.SendAsync(req, ct);
        if (!resp.IsSuccessStatusCode)
            _logger.LogWarning("Magic opt-in non-success: {Status}", resp.StatusCode);
    }

    private sealed class ConsumeWire
    {
        public string? CustomerToken { get; set; }
        public Guid CustomerId { get; set; }
        public string? PlanCode { get; set; }
        public string? Error { get; set; }
    }

    private sealed class SubscribeWire
    {
        public string? CheckoutUrl { get; set; }
        public string? Error { get; set; }
    }
}
