using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using VanAn.CoreHub.Infrastructure;
using VanAn.CoreHub.Services.Providers.Payments;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Common;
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
    private readonly ILogger<PaymentGatewayService> _logger;
    private readonly IMeteringClient? _metering;
    private readonly INotificationCenterService? _notify;

    public PaymentGatewayService(
        IVanAnDbContext db,
        IEnumerable<IPaymentProvider> providers,
        IWalletService wallet,
        ILogger<PaymentGatewayService> logger,
        IMeteringClient? metering = null,
        INotificationCenterService? notify = null)
    {
        _db = db;
        _providers = providers;
        _wallet = wallet;
        _logger = logger;
        _metering = metering;
        _notify = notify;
    }

    /// <summary>
    /// Tạo payment link cho đơn Reseller. Trả GatewayPayment (CheckoutUrl để redirect).
    /// provider: chỉ định provider ("tingee", "payos"...) khi tenant có nhiều config active;
    /// null = dùng config active duy nhất (nhiều active mà không chỉ định → lỗi).
    /// </summary>
    public async Task<GatewayPayment> CreateLinkAsync(
        Guid tenantId, Guid orderId, string? returnUrl = null,
        string? provider = null, CancellationToken ct = default)
    {
        var tid = new TenantId(tenantId);
        var configs = await _db.PaymentProviderConfigs.IgnoreQueryFilters()
            .Where(c => c.TenantId == tid && c.IsActive)
            .ToListAsync(ct);
        var cfg = provider != null
            ? configs.FirstOrDefault(c => c.Provider == provider.ToLowerInvariant())
            : configs.Count > 1
                ? throw new InvalidOperationException(
                    $"Tenant {tenantId} has {configs.Count} active provider configs — specify 'provider'.")
                : configs.FirstOrDefault();
        if (cfg == null)
            throw new InvalidOperationException(
                $"Tenant {tenantId} has no active payment provider config"
                + (provider != null ? $" for '{provider}'." : "."));

        var order = await _db.Orders.IgnoreQueryFilters()
            .FirstOrDefaultAsync(o => o.Id == orderId && o.TenantId == tid, ct);
        if (order == null)
            throw new InvalidOperationException($"Order {orderId} not found for tenant {tenantId}.");
        if (order.CommerceMode != CommerceMode.Reseller)
            throw new InvalidOperationException($"Order {orderId} is not Reseller — gateway payment only applies to Reseller.");

        var amount = (order.SellPrice ?? 0m) + (order.DeliveryFee ?? 0m);
        if (amount <= 0)
            throw new InvalidOperationException($"Order {orderId} has no positive SellPrice+DeliveryFee to collect.");

        // Wallet gate: Tingee thu phí → tenant chỉ được tạo link khi ví nền tảng
        // còn dương. G9 fail-open: metering lỗi/trả null → cho qua, chỉ chặn khi
        // balance xác định ≤ 0.
        var walletInfo = _metering == null ? null : await _metering.GetWalletAsync(tenantId, ct);
        if (walletInfo != null && walletInfo.Balance <= 0)
            throw new InvalidOperationException(
                $"Tenant {tenantId} platform wallet balance is {walletInfo.Balance:0} — " +
                "top up phí nền tảng before creating payment links.");
        if (walletInfo == null && _metering != null)
            _logger.LogWarning("Metering wallet check returned null for tenant {Tenant} — allowing (fail-open)", tenantId);

        var existing = await _db.GatewayPayments.IgnoreQueryFilters()
            .Where(g => g.OrderId == orderId && g.Provider == cfg.Provider
                && g.Status == GatewayPaymentStatus.Pending && g.Amount == amount)
            .FirstOrDefaultAsync(ct);
        if (existing != null) return existing;

        var paymentProvider = ResolveProvider(cfg.Provider);
        var orderRef = $"GP{orderId:N}";
        var link = await paymentProvider.CreatePaymentLinkAsync(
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
    /// Xử lý webhook bất kỳ provider nào (route /api/payments/{provider}/webhook).
    /// providerId từ route — quyết định adapter nào verify+parse và lọc
    /// GatewayPayment theo cùng provider (2 provider cùng ref không đụng nhau).
    /// Idempotent: replay → AlreadyProcessed.
    /// </summary>
    public async Task<WebhookResult> HandleWebhookAsync(
        string providerId, string rawBody,
        IReadOnlyDictionary<string, string> headers, CancellationToken ct = default)
    {
        var pid = providerId.ToLowerInvariant();
        var provider = ResolveProvider(pid);
        if (!provider.TryVerifyAndParseWebhook(rawBody, headers, out var evt)
            || evt == null)
        {
            _logger.LogWarning("{Provider} webhook rejected: invalid signature or payload", pid);
            return WebhookResult.InvalidSignature;
        }

        if (!evt.IsSuccess)
        {
            _logger.LogInformation("{Provider} webhook non-success ignored: ref={Ref}", pid, evt.OrderRef);
            return WebhookResult.Ignored;
        }

        var gp = await _db.GatewayPayments.IgnoreQueryFilters()
            .FirstOrDefaultAsync(g => g.Provider == pid && g.ProviderOrderRef == evt.OrderRef, ct);
        if (gp == null)
        {
            _logger.LogWarning("{Provider} webhook unknown orderRef: {Ref}", pid, evt.OrderRef);
            return WebhookResult.UnknownOrder;
        }
        if (gp.Status == GatewayPaymentStatus.Paid) return WebhookResult.AlreadyProcessed;
        if (evt.PaidAmount != gp.Amount)
        {
            _logger.LogWarning("{Provider} webhook amount mismatch: ref={Ref} paid={Paid} expected={Exp}",
                pid, evt.OrderRef, evt.PaidAmount, gp.Amount);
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
            _logger.LogWarning(ex, "{Provider} webhook confirm failed for ref={Ref}", pid, evt.OrderRef);
            return WebhookResult.AlreadyProcessed;
        }

        // Thông báo owner "đã nhận tiền" — nguồn cho bell badge + TTS announce (ShopERP).
        // Idempotent tự nhiên: replay thoát sớm ở AlreadyProcessed phía trên;
        // CreateForOwnerAsync cũng dedupe theo (ReferenceType, ReferenceId).
        if (_notify != null)
        {
            try
            {
                var shortId = gp.OrderId.ToString()[..8];
                await _notify.CreateForOwnerAsync(
                    gp.TenantId,
                    NotificationCategory.Payment,
                    "Đã nhận thanh toán",
                    $"Đã nhận {gp.Amount:N0}đ qua {pid} — đơn #{shortId}",
                    $"/orders/{gp.OrderId}",
                    "GatewayPayment", gp.Id, ct: ct);
            }
            catch (Exception ex)
            {
                // Notify fail không được làm webhook trả 500 (Tingee sẽ retry → spam).
                _logger.LogWarning(ex, "Owner notification failed for GatewayPayment {Id}", gp.Id);
            }
        }
        return WebhookResult.Success;
    }

    /// <summary>Challenge handshake khi đăng ký webhook URL trên dashboard provider.</summary>
    public bool TryHandleUrlValidation(string providerId, string rawBody, out object? response)
    {
        response = null;
        try
        {
            return ResolveProvider(providerId.ToLowerInvariant()).TryHandleUrlValidation(rawBody, out response);
        }
        catch (InvalidOperationException) { return false; }
    }

    /// <summary>Payment link mới nhất của đơn — UI hiện QR/status.</summary>
    public async Task<GatewayPayment?> GetPaymentForOrderAsync(Guid orderId, CancellationToken ct = default)
        => await _db.GatewayPayments.IgnoreQueryFilters()
            .Where(g => g.OrderId == orderId)
            .OrderByDescending(g => g.CreatedAt)
            .FirstOrDefaultAsync(ct);

    /// <summary>Danh sách config provider của tenant — admin xem.</summary>
    public async Task<List<PaymentProviderConfig>> GetProviderConfigsAsync(
        Guid tenantId, CancellationToken ct = default)
        => await _db.PaymentProviderConfigs.IgnoreQueryFilters()
            .Where(c => c.TenantId == new TenantId(tenantId))
            .ToListAsync(ct);

    /// <summary>
    /// Tạo/cập nhật config provider cho tenant (ops onboarding — thay INSERT SQL tay).
    /// Cùng (tenant, provider) → update; khác provider → row mới (song song 2 provider được).
    /// </summary>
    public async Task<PaymentProviderConfig> UpsertProviderConfigAsync(
        Guid tenantId, string provider, string? merchantId, string? shopId,
        string? vaAccountNumber, string? vaBankBin, bool isActive,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(provider);
        var tid = new TenantId(tenantId);
        var pid = provider.ToLowerInvariant();

        var cfg = await _db.PaymentProviderConfigs.IgnoreQueryFilters()
            .FirstOrDefaultAsync(c => c.TenantId == tid && c.Provider == pid, ct);
        if (cfg == null)
        {
            cfg = new PaymentProviderConfig(tid, pid, merchantId, shopId, vaAccountNumber, vaBankBin);
            _db.PaymentProviderConfigs.Add(cfg);
        }
        else
        {
            cfg.Update(merchantId, shopId, vaAccountNumber, vaBankBin);
        }
        cfg.SetActive(isActive);
        await _db.SaveChangesAsync(ct);
        return cfg;
    }

    private IPaymentProvider ResolveProvider(string providerId)
        => _providers.FirstOrDefault(p => p.ProviderId == providerId)
            ?? throw new InvalidOperationException($"No payment provider registered for '{providerId}'.");
}
