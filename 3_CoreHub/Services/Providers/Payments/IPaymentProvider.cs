using VanAn.Shared.Domain.Aggregates.PaymentAggregate;

namespace VanAn.CoreHub.Services.Providers.Payments;

/// <summary>Kết quả tạo payment link từ provider.</summary>
public sealed record PaymentLinkResult(
    string OrderRef, string? CheckoutUrl, string? QrContent,
    string? ErrorCode = null, string? ErrorMessage = null)
{
    public bool Success => CheckoutUrl != null || QrContent != null;
    public static PaymentLinkResult Ok(string orderRef, string? checkoutUrl, string? qr = null)
        => new(orderRef, checkoutUrl, qr);
    public static PaymentLinkResult Fail(string orderRef, string code, string message)
        => new(orderRef, null, null, code, message);
}

/// <summary>Event thanh toán đã verify từ webhook provider.</summary>
public sealed record PaymentWebhookEvent(
    string OrderRef, bool IsSuccess, decimal PaidAmount, string? ProviderTransactionCode);

/// <summary>
/// A3 Phase B: adapter cổng thanh toán — mirror pattern IEInvoiceProvider.
/// Secrets KHÔNG nằm trong PaymentProviderConfig (per-tenant chỉ là merchant/shop/VA ids);
/// client credentials ở platform env, provider tự resolve qua options của nó.
/// </summary>
public interface IPaymentProvider
{
    /// <summary>Mã provider — khớp PaymentProviderConfig.Provider ("tingee").</summary>
    string ProviderId { get; }

    /// <summary>Tạo payment link/QR cho 1 đơn. orderRef do caller sinh (idempotent key).</summary>
    Task<PaymentLinkResult> CreatePaymentLinkAsync(
        PaymentProviderConfig config, string orderRef, decimal amountVnd,
        string description, string? returnUrl, CancellationToken ct = default);

    /// <summary>
    /// Verify signature + parse webhook. headers = full request headers (case-insensitive
    /// dict do controller dựng) — mỗi provider tự trích header nó cần (Tingee:
    /// x-request-timestamp + x-signature; payOS: signature nằm trong body). Webhook
    /// secret nằm trong options của chính provider — service không biết secret.
    /// Trả false khi signature sai hoặc payload không parse được.
    /// </summary>
    bool TryVerifyAndParseWebhook(
        string rawBody, IReadOnlyDictionary<string, string> headers,
        out PaymentWebhookEvent? evt);

    /// <summary>
    /// Challenge handshake khi đăng ký webhook trên dashboard provider
    /// (Tingee: webhook-type=url-validation, body {plainToken} → trả
    /// {plainToken, encryptedToken}). Default: provider không có challenge → false.
    /// </summary>
    bool TryHandleUrlValidation(string rawBody, out object? response)
    {
        response = null;
        return false;
    }
}
