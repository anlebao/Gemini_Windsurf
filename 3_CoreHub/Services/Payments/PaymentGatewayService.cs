using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using VanAn.CoreHub.Infrastructure;
using VanAn.CoreHub.Services.Providers.Payments;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Aggregates.PaymentAggregate;

namespace VanAn.CoreHub.Services.Payments;

/// <summary>Kết quả xử lý 1 webhook provider — controller map sang HTTP status.</summary>
public enum WebhookResult
{
    Success = 1,
    AlreadyProcessed = 2,
    InvalidSignature = 3,
    UnknownOrder = 4,
    AmountMismatch = 5,
    Ignored = 6,
    ProviderError = 7
}

/// <summary>
/// A3 Phase B (Tingee): orchestration cổng thanh toán cho đơn Reseller.
/// - CreateLink: tenant phải có PaymentProviderConfig active → provider tạo link →
///   lưu GatewayPayment Pending (idempotent: tái dùng Pending cùng order+provider).
/// - Webhook: verify signature → match GatewayPayment theo ProviderOrderRef →
///   amount check → MarkPaid + IWalletService.ConfirmExternalPaymentAsync
///   (đã có FOR UPDATE lock + VietQR_TransactionId dedup + 5-split legs).
/// Mọi query IgnoreQueryFilters: webhook không có tenant context.
/// </summary>
public sealed class PaymentGatewayService
{
    private readonly IVanAnDbContext _db;
    private readonly IEnumerable<IPaymentProvider> _providers;
    private readonly IWalletService _wallet;
    private readonly TingeeGatewayOptions _opt;
    private readonly ILogger<PaymentGatewayService> _logger;

    public PaymentGatewayService(
        IVanAnDbContext db,
        IEnumerable<IPaymentProvider> providers,
        IWalletService wallet,
        TingeeGatewayOptions options,
        ILogger<PaymentGatewayService> logger)
    {
        _db = db;
        _providers = providers;
        _wallet = wallet;
        _opt = options;
        _logger = logger;
    }

    /// <summary>Tạo payment link cho đơn Reseller. Trả GatewayPayment (CheckoutUrl để redirect).</summary>
    public async Task<GatewayPayment> CreateLinkAsync(
        Guid tenantId, Guid orderId, string? returnUrl = null, CancellationToken ct = default)
    {
        var tid = new TenantId(tenantId);
        var cfg = await _db.PaymentProviderConfigs.IgnoreQueryFilters()
            .Where(c => c.TenantId == tid && c.IsActive)
            .FirstOrDefaultAsync(ct);
        if (cfg == null)
            throw new InvalidOperationException($"Tenant {tenantId} has no active payment provider config.");

        var order = await _db.Orders.IgnoreQueryFilters()
            .FirstOrDefaultAsync(o => o.Id == orderId && o.TenantId == tid, ct);
        if (order == null)
            throw new InvalidOperationException($"Order {orderId} not found for tenant {tenantId}.");
        if (order.CommerceMode != CommerceMode.Reseller)
            throw new InvalidOperationException($"Order {orderId} is not Reseller — gateway payment only applies to Reseller.");

        var amount = (order.SellPrice ?? 0m) + (order.DeliveryFee ?? 0m);
        if (amount <= 0)
            throw new InvalidOperationException($"Order {orderId} has no positive SellPrice+DeliveryFee to collect.");

        var existing = await _db.GatewayPayments.IgnoreQueryFilters()
            .Where(g => g.OrderId == orderId && g.Provider == cfg.Provider
                && g.Status == GatewayPaymentStatus.Pending && g.Amount == amount)
            .FirstOrDefaultAsync(ct);
        if (existing != null) return existing;

        var provider = ResolveProvider(cfg.Provider);
        var orderRef = $"GP{orderId:N}";
        var link = await provider.CreatePaymentLinkAsync(
            cfg, orderRef, amount, $"Thanh toan don hang {orderRef}", returnUrl, ct);
        if (!link.Success || string.IsNullOrWhiteSpace(link.CheckoutUrl))
            throw new InvalidOperationException($"Payment provider error: {link.ErrorCode} {link.ErrorMessage}");

        var gp = GatewayPayment.Create(tid, orderId, cfg.Provider, orderRef,
            amount, link.CheckoutUrl, link.QrContent);
        _db.GatewayPayments.Add(gp);
        await _db.SaveChangesAsync(ct);
        return gp;
    }

    /// <summary>
    /// Xử lý Tingee webhook (payment-gateway event). Headers caller truyền:
    /// x-request-timestamp + x-signature. Idempotent: replay → AlreadyProcessed.
    /// </summary>
    public async Task<WebhookResult> HandleTingeeWebhookAsync(
        string rawBody, string? timestamp, string? signature, CancellationToken ct = default)
    {
        var provider = ResolveProvider("tingee");
        if (!provider.TryVerifyAndParseWebhook(rawBody, timestamp, signature, _opt.VerifySecret, out var evt)
            || evt == null)
        {
            _logger.LogWarning("Tingee webhook rejected: invalid signature or payload");
            return WebhookResult.InvalidSignature;
        }

        if (!evt.IsSuccess)
        {
            _logger.LogInformation("Tingee webhook non-success ignored: ref={Ref}", evt.OrderRef);
            return WebhookResult.Ignored;
        }

        var gp = await _db.GatewayPayments.IgnoreQueryFilters()
            .FirstOrDefaultAsync(g => g.Provider == "tingee" && g.ProviderOrderRef == evt.OrderRef, ct);
        if (gp == null)
        {
            _logger.LogWarning("Tingee webhook unknown orderRef: {Ref}", evt.OrderRef);
            return WebhookResult.UnknownOrder;
        }
        if (gp.Status == GatewayPaymentStatus.Paid) return WebhookResult.AlreadyProcessed;
        if (evt.PaidAmount != gp.Amount)
        {
            _logger.LogWarning("Tingee webhook amount mismatch: ref={Ref} paid={Paid} expected={Exp}",
                evt.OrderRef, evt.PaidAmount, gp.Amount);
            return WebhookResult.AmountMismatch;
        }

        try
        {
            gp.MarkPaid(evt.ProviderTransactionCode);
            await _wallet.ConfirmExternalPaymentAsync(
                gp.OrderId, gp.Amount, evt.ProviderTransactionCode ?? evt.OrderRef);
            await _db.SaveChangesAsync(ct);
        }
        catch (InvalidOperationException ex)
        {
            // Order đã confirm bởi kênh khác (VietQR thủ công) — coi như replay an toàn.
            _logger.LogWarning(ex, "Tingee webhook confirm failed for ref={Ref}", evt.OrderRef);
            return WebhookResult.AlreadyProcessed;
        }
        return WebhookResult.Success;
    }

    private IPaymentProvider ResolveProvider(string providerId)
        => _providers.FirstOrDefault(p => p.ProviderId == providerId)
            ?? throw new InvalidOperationException($"No payment provider registered for '{providerId}'.");
}
