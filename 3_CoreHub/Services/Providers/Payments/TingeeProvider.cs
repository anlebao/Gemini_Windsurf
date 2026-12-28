using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using VanAn.Shared.Domain.Aggregates.PaymentAggregate;

namespace VanAn.CoreHub.Services.Providers.Payments;

/// <summary>
/// Tingee platform credentials — section "Tingee" (env Tingee__*, chung với metering).
/// ClientId/ClientSecret = Master Merchant; per-tenant merchant/shop nằm trong
/// PaymentProviderConfig. WebhookSecret fallback ClientSecret.
/// </summary>
public sealed class TingeeGatewayOptions
{
    public string? ClientId { get; set; }
    public string? ClientSecret { get; set; }
    public string BaseUrl { get; set; } = "https://uat-open-api.tingee.vn";
    public string? WebhookSecret { get; set; }
    public string? ReturnUrl { get; set; }
    public int ExpireInMinute { get; set; } = 30;

    public bool IsEnabled => !string.IsNullOrWhiteSpace(ClientId) && !string.IsNullOrWhiteSpace(ClientSecret);
    public string VerifySecret => WebhookSecret ?? ClientSecret ?? string.Empty;

    public static TingeeGatewayOptions From(IConfiguration config)
    {
        var s = config.GetSection("Tingee");
        return new TingeeGatewayOptions
        {
            ClientId = s["ClientId"],
            ClientSecret = s["ClientSecret"],
            BaseUrl = s["BaseUrl"] ?? "https://uat-open-api.tingee.vn",
            WebhookSecret = s["WebhookSecret"],
            ReturnUrl = s["ReturnUrl"],
            ExpireInMinute = int.TryParse(s["ExpireInMinute"], out var m) ? m : 30
        };
    }
}

/// <summary>HMAC-SHA512 hex lowercase — protocol Tingee (x-signature).</summary>
public static class TingeeGatewaySignature
{
    /// <summary>Timestamp format Tingee: UTC+7, yyyyMMddHHmmssfff.</summary>
    public static string TimestampUtc7(DateTime utcNow)
        => utcNow.AddHours(7).ToString("yyyyMMddHHmmssfff", CultureInfo.InvariantCulture);

    public static string Sign(string timestamp, string body, string secret)
    {
        using var hmac = new HMACSHA512(Encoding.UTF8.GetBytes(secret));
        return Convert.ToHexString(hmac.ComputeHash(Encoding.UTF8.GetBytes($"{timestamp}:{body}"))).ToLowerInvariant();
    }

    public static bool Verify(string timestamp, string rawBody, string? signature, string secret)
    {
        if (string.IsNullOrEmpty(signature) || string.IsNullOrEmpty(secret)) return false;
        var expected = Sign(timestamp, rawBody, secret);
        return CryptographicOperations.FixedTimeEquals(
            Encoding.ASCII.GetBytes(expected),
            Encoding.ASCII.GetBytes(signature.Trim().ToLowerInvariant()));
    }

    /// <summary>url-validation challenge: encryptedToken = HMAC-SHA256(plainToken, verifySecret).</summary>
    public static string EncryptedToken(string plainToken, string secret)
    {
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(secret));
        return Convert.ToHexString(hmac.ComputeHash(Encoding.UTF8.GetBytes(plainToken))).ToLowerInvariant();
    }
}

/// <summary>
/// A3 Phase B: Tingee adapter (Master Merchant). Replicate protocol của metering
/// TingeePaymentClient — KHÔNG call metering service (boundary: metering chỉ phục
/// vụ phí nền tảng). Request: POST v1/payment-gateway/create-link với
/// x-client-id + x-request-timestamp + x-signature=HMAC-SHA512(ts:body).
/// merchantId/shopId truyền khi config có (sub-merchant flow).
/// </summary>
public sealed class TingeeProvider : IPaymentProvider
{
    // QC F15: Tingee canonicalize body (parse + re-stringify raw unicode như JSON.stringify)
    // trước khi verify signature — escape \uXXXX mặc định của .NET làm lệch bytes → mọi
    // payload có ký tự non-ASCII (mô tả tiếng Việt, em-dash) bị 97 invalid signature.
    // QC F15b: numbers cũng bị canonicalize — decimal 50000.00m (scale từ DB decimal(18,2))
    // serialize "50000.00" nhưng canonical form là "50000" → cũng 97. Metering
    // TingeePaymentClient đã verify cả 2 rule này trên prod 2026-11-19.
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new CanonicalDecimalJsonConverter() }
    };
    private readonly HttpClient _http;
    private readonly TingeeGatewayOptions _opt;
    private readonly ILogger<TingeeProvider> _logger;

    public string ProviderId => "tingee";

    public TingeeProvider(HttpClient http, TingeeGatewayOptions options, ILogger<TingeeProvider> logger)
    {
        _http = http;
        _opt = options;
        _logger = logger;
        if (_http.BaseAddress == null && !string.IsNullOrWhiteSpace(_opt.BaseUrl))
            _http.BaseAddress = new Uri(_opt.BaseUrl.TrimEnd('/') + "/");
    }

    public async Task<PaymentLinkResult> CreatePaymentLinkAsync(
        PaymentProviderConfig config, string orderRef, decimal amountVnd,
        string description, string? returnUrl, CancellationToken ct = default)
    {
        if (!_opt.IsEnabled)
            return PaymentLinkResult.Fail(orderRef, "tingee_disabled", "Tingee payment is not configured.");
        if (amountVnd < 2000)
            return PaymentLinkResult.Fail(orderRef, "amount_too_low", "Minimum payment amount is 2,000 VND.");

        var payload = new Dictionary<string, object?>
        {
            ["requestId"] = Guid.NewGuid().ToString(),
            ["orderId"] = orderRef,
            ["amount"] = amountVnd,
            ["currency"] = "VND",
            ["expireInMinute"] = Math.Clamp(_opt.ExpireInMinute, 5, 30),
            ["description"] = Truncate(description, 200),
            ["returnUrl"] = returnUrl ?? _opt.ReturnUrl
        };
        if (!string.IsNullOrWhiteSpace(config.MerchantId))
            payload["merchantId"] = config.MerchantId;
        if (!string.IsNullOrWhiteSpace(config.ShopId))
            payload["shopId"] = config.ShopId;

        var body = JsonSerializer.Serialize(payload, Json);
        var timestamp = TingeeGatewaySignature.TimestampUtc7(DateTime.UtcNow);

        using var req = new HttpRequestMessage(HttpMethod.Post, "v1/payment-gateway/create-link")
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json")
        };
        req.Headers.TryAddWithoutValidation("x-client-id", _opt.ClientId);
        req.Headers.TryAddWithoutValidation("x-request-timestamp", timestamp);
        req.Headers.TryAddWithoutValidation("x-signature",
            TingeeGatewaySignature.Sign(timestamp, body, _opt.ClientSecret!));

        try
        {
            using var resp = await _http.SendAsync(req, ct);
            var text = await resp.Content.ReadAsStringAsync(ct);
            using var doc = JsonDocument.Parse(text);
            var root = doc.RootElement;
            var code = root.TryGetProperty("code", out var c) ? c.GetString() : null;
            if (code == "00" && root.TryGetProperty("data", out var d) && d.ValueKind == JsonValueKind.String)
                return PaymentLinkResult.Ok(orderRef, d.GetString()!);
            var msg = root.TryGetProperty("message", out var m) ? m.GetString() : null;
            _logger.LogWarning("Tingee create-link rejected: http={Http} code={Code} msg={Msg}",
                (int)resp.StatusCode, code, msg ?? text);
            return PaymentLinkResult.Fail(orderRef, "tingee_error",
                msg ?? $"Tingee API error (HTTP {(int)resp.StatusCode})");
        }
        catch (JsonException ex)
        {
            _logger.LogWarning(ex, "Tingee create-link returned non-JSON response");
            return PaymentLinkResult.Fail(orderRef, "tingee_bad_response", "Tingee returned a non-JSON response.");
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            _logger.LogWarning(ex, "Tingee create-link transport error");
            return PaymentLinkResult.Fail(orderRef, "tingee_unreachable", "Cannot reach Tingee API.");
        }
    }

    /// <summary>
    /// Verify HMAC-SHA512(timestamp:rawBody) rồi parse TingeePaymentEvent
    /// (orderId/status/paidAmount|amount/transactionCode). Status success khi
    /// status=="success" hoặc statusCode=="00" — giống metering webhook service.
    /// </summary>
    public bool TryVerifyAndParseWebhook(
        string rawBody, IReadOnlyDictionary<string, string> headers,
        out PaymentWebhookEvent? evt)
    {
        evt = null;
        headers.TryGetValue("x-request-timestamp", out var timestamp);
        headers.TryGetValue("x-signature", out var signature);
        if (string.IsNullOrEmpty(timestamp)
            || !TingeeGatewaySignature.Verify(timestamp, rawBody, signature, _opt.VerifySecret))
            return false;

        try
        {
            using var doc = JsonDocument.Parse(rawBody);
            var root = doc.RootElement;
            var orderId = root.TryGetProperty("orderId", out var o) ? o.GetString() : null;
            if (string.IsNullOrWhiteSpace(orderId)) return false;

            var status = root.TryGetProperty("status", out var s) ? s.GetString() : null;
            var statusCode = root.TryGetProperty("statusCode", out var sc) ? sc.GetString() : null;
            var isSuccess = string.Equals(status, "success", StringComparison.OrdinalIgnoreCase)
                            || statusCode == "00";

            decimal paid = 0m;
            if (root.TryGetProperty("paidAmount", out var pa) && pa.ValueKind == JsonValueKind.Number)
                paid = pa.GetDecimal();
            else if (root.TryGetProperty("amount", out var a) && a.ValueKind == JsonValueKind.Number)
                paid = a.GetDecimal();

            var txn = root.TryGetProperty("transactionCode", out var t) ? t.GetString()
                : root.TryGetProperty("providerTransactionCode", out var pt) ? pt.GetString() : null;

            evt = new PaymentWebhookEvent(orderId, isSuccess, paid, txn);
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary>
    /// Tingee url-validation handshake khi đăng ký webhook URL trên dashboard:
    /// nhận {plainToken} → trả {plainToken, encryptedToken=HMAC-SHA256(token, VerifySecret)}.
    /// Mirror TingeeWebhookService.HandleUrlValidation của metering.
    /// </summary>
    public bool TryHandleUrlValidation(string rawBody, out object? response)
    {
        response = null;
        string? plainToken = null;
        try
        {
            using var doc = JsonDocument.Parse(rawBody);
            plainToken = doc.RootElement.TryGetProperty("plainToken", out var p) ? p.GetString() : null;
        }
        catch (JsonException) { /* → false */ }
        if (string.IsNullOrEmpty(plainToken)) return false;

        response = new
        {
            plainToken,
            encryptedToken = TingeeGatewaySignature.EncryptedToken(plainToken, _opt.VerifySecret)
        };
        return true;
    }

    private static string Truncate(string? s, int max)
        => string.IsNullOrEmpty(s) ? string.Empty : (s.Length <= max ? s : s[..max]);

    /// <summary>
    /// Canonical decimal cho Tingee signature — strip trailing zeros, integral decimal
    /// ghi dạng integer ("50000" không phải "50000.00"). Port từ metering
    /// TingeePaymentClient.CanonicalDecimalJsonConverter (verified prod 2026-11-19).
    /// </summary>
    private sealed class CanonicalDecimalJsonConverter : JsonConverter<decimal>
    {
        public override decimal Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
            => reader.GetDecimal();

        public override void Write(Utf8JsonWriter writer, decimal value, JsonSerializerOptions options)
        {
            var s = value.ToString("0.############################", CultureInfo.InvariantCulture);
            if (s.Contains('.'))
                s = s.TrimEnd('0').TrimEnd('.');
            writer.WriteRawValue(s);
        }
    }
}
