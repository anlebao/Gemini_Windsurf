using VanAn.Shared.Domain.Common;

namespace VanAn.Shared.Domain.Aggregates.PaymentAggregate;

/// <summary>
/// A3 Phase B (Tingee pivot — task card §8): cấu hình cổng thanh toán **per tenant**
/// theo Model D. Credentials chỉ ở platform-level env (Tingee__ClientId/ClientSecret —
/// chung với metering); mỗi tenant lưu định danh merchant con Tingee của họ:
/// MerchantId (sub-merchant do Master Merchant tạo) + ShopId + VA nhận tiền.
/// Tiền về thẳng TK ngân hàng thật của shop/HTX → platform không đứng giữa dòng tiền.
/// Không lưu secret ở đây → không cần EncryptedStringConverter.
/// </summary>
public class PaymentProviderConfig : BaseEntity, IMustHaveTenant
{
    /// <summary>Mã provider — "tingee". Dành chỗ cho provider khác khi scale.</summary>
    public string Provider { get; private set; } = string.Empty;
    /// <summary>ID merchant con trên Tingee (Master Merchant tạo). Null = merchant gốc platform.</summary>
    public string? MerchantId { get; private set; }
    /// <summary>ID cửa hàng trong merchant (Tingee shopId). Null khi merchant 1 shop.</summary>
    public string? ShopId { get; private set; }
    /// <summary>VA Tingee cấp cho tenant nhận tiền (dynamic QR). Null khi chỉ dùng payment link.</summary>
    public string? VaAccountNumber { get; private set; }
    /// <summary>BIN ngân hàng nhận của VA (vd 970422 = MB). Bắt buộc khi có VA.</summary>
    public string? VaBankBin { get; private set; }
    public bool IsActive { get; private set; } = true;

    protected PaymentProviderConfig() { }

    public PaymentProviderConfig(TenantId tenantId, string provider,
        string? merchantId, string? shopId = null,
        string? vaAccountNumber = null, string? vaBankBin = null)
        : base(tenantId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(provider);
        if (vaAccountNumber != null && vaBankBin == null)
            throw new ArgumentException("VaBankBin is required when VaAccountNumber is set", nameof(vaBankBin));

        Provider = provider.ToLowerInvariant();
        MerchantId = merchantId;
        ShopId = shopId;
        VaAccountNumber = vaAccountNumber;
        VaBankBin = vaBankBin;
        IsActive = true;
    }

    public void Update(string? merchantId, string? shopId, string? vaAccountNumber, string? vaBankBin)
    {
        if (vaAccountNumber != null && vaBankBin == null)
            throw new ArgumentException("VaBankBin is required when VaAccountNumber is set", nameof(vaBankBin));
        MerchantId = merchantId;
        ShopId = shopId;
        VaAccountNumber = vaAccountNumber;
        VaBankBin = vaBankBin;
        UpdateAudit();
    }

    public void SetActive(bool active)
    {
        IsActive = active;
        UpdateAudit();
    }
}

/// <summary>Trạng thái vòng đời link thanh toán.</summary>
public enum GatewayPaymentStatus
{
    Pending = 1,
    Paid = 2,
    Expired = 3,
    Failed = 4
}

/// <summary>
/// A3 Phase B: 1 payment link (Tingee orderId) gắn với 1 Order.
/// (Provider, ProviderOrderRef) = điểm idempotency cho webhook retry —
/// Tingee retry tối đa 5 lần, replay phải no-op.
/// Status chuyển một chiều Pending→Paid/Failed/Expired.
/// </summary>
public class GatewayPayment : BaseEntity, IMustHaveTenant
{
    public Guid OrderId { get; private set; }
    /// <summary>
    /// PR3B (additive): loại chủ thể thanh toán — null/"order" = reseller order (legacy rows);
    /// "priority-subscription" = membership payment (OrderId=Empty, ReferenceId=subscriptionId).
    /// </summary>
    public string? ReferenceType { get; private set; }
    /// <summary>PR3B: subscription id khi ReferenceType=priority-subscription.</summary>
    public Guid? ReferenceId { get; private set; }
    public string Provider { get; private set; } = string.Empty;
    /// <summary>orderId gửi Tingee khi tạo link — webhook match key (string, dạng "GP{orderId:N}" hoặc "PS{subscriptionId:N}").</summary>
    public string ProviderOrderRef { get; private set; } = string.Empty;
    public decimal Amount { get; private set; }
    public string CheckoutUrl { get; private set; } = string.Empty;
    public string? QrCodeContent { get; private set; }
    public GatewayPaymentStatus Status { get; private set; }
    public DateTime? PaidAt { get; private set; }
    /// <summary>providerTransactionCode Tingee trả về — đối soát ngân hàng.</summary>
    public string? ProviderReference { get; private set; }

    protected GatewayPayment() { }

    private GatewayPayment(TenantId tenantId, Guid orderId, string provider,
        string providerOrderRef, decimal amount, string checkoutUrl, string? qrCodeContent)
        : base(tenantId)
    {
        OrderId = orderId;
        Provider = provider.ToLowerInvariant();
        ProviderOrderRef = providerOrderRef;
        Amount = amount;
        CheckoutUrl = checkoutUrl;
        QrCodeContent = qrCodeContent;
        Status = GatewayPaymentStatus.Pending;
    }

    public static GatewayPayment Create(
        TenantId tenantId, Guid orderId, string provider, string providerOrderRef,
        decimal amount, string checkoutUrl, string? qrCodeContent = null)
    {
        if (orderId == Guid.Empty)
            throw new ArgumentException("OrderId cannot be empty", nameof(orderId));
        ArgumentException.ThrowIfNullOrWhiteSpace(provider);
        ArgumentException.ThrowIfNullOrWhiteSpace(providerOrderRef);
        ArgumentException.ThrowIfNullOrWhiteSpace(checkoutUrl);
        if (amount <= 0)
            throw new ArgumentOutOfRangeException(nameof(amount), "Amount must be positive");

        return new GatewayPayment(tenantId, orderId, provider, providerOrderRef,
            amount, checkoutUrl, qrCodeContent);
    }

    /// <summary>ReferenceType constants — "priority-subscription" cho membership payment (PR3B).</summary>
    public static class ReferenceTypes
    {
        public const string PrioritySubscription = "priority-subscription";
        public const string PriorityGift = "priority-gift";
    }

    /// <summary>
    /// PR3B: payment link cho subscription — cùng pipeline webhook/idempotency nhưng
    /// ReferenceType đánh dấu đây KHÔNG phải order; OrderId=Empty (không phải reseller order).
    /// tenantId = TenantId.Empty (platform-level — Vạn An là bên thu, xem card §4.4).
    /// </summary>
    public static GatewayPayment CreateForSubscription(
        TenantId tenantId, Guid subscriptionId, string provider, string providerOrderRef,
        decimal amount, string checkoutUrl, string? qrCodeContent = null)
    {
        if (subscriptionId == Guid.Empty)
            throw new ArgumentException("SubscriptionId cannot be empty", nameof(subscriptionId));
        ArgumentException.ThrowIfNullOrWhiteSpace(provider);
        ArgumentException.ThrowIfNullOrWhiteSpace(providerOrderRef);
        ArgumentException.ThrowIfNullOrWhiteSpace(checkoutUrl);
        if (amount <= 0)
            throw new ArgumentOutOfRangeException(nameof(amount), "Amount must be positive");
        var gp = new GatewayPayment(tenantId, Guid.Empty, provider, providerOrderRef,
            amount, checkoutUrl, qrCodeContent)
        {
            ReferenceType = ReferenceTypes.PrioritySubscription,
            ReferenceId = subscriptionId,
        };
        return gp;
    }

    /// <summary>
    /// PR6F (ONB-4): payment link cho gift VIP — ReferenceId = giftCode id. Webhook dispatch
    /// theo ReferenceType → gift handler (KHÔNG activate subscription cho người mua).
    /// </summary>
    public static GatewayPayment CreateForGift(
        TenantId tenantId, Guid giftCodeId, string provider, string providerOrderRef,
        decimal amount, string checkoutUrl, string? qrCodeContent = null)
    {
        if (giftCodeId == Guid.Empty)
            throw new ArgumentException("GiftCodeId cannot be empty", nameof(giftCodeId));
        ArgumentException.ThrowIfNullOrWhiteSpace(provider);
        ArgumentException.ThrowIfNullOrWhiteSpace(providerOrderRef);
        ArgumentException.ThrowIfNullOrWhiteSpace(checkoutUrl);
        if (amount <= 0)
            throw new ArgumentOutOfRangeException(nameof(amount), "Amount must be positive");
        var gp = new GatewayPayment(tenantId, Guid.Empty, provider, providerOrderRef,
            amount, checkoutUrl, qrCodeContent)
        {
            ReferenceType = ReferenceTypes.PriorityGift,
            ReferenceId = giftCodeId,
        };
        return gp;
    }

    /// <summary>Order link legacy → OrderId = guid thật; subscription link → OrderId = Empty.</summary>
    public bool IsSubscriptionPayment => ReferenceType == ReferenceTypes.PrioritySubscription;

    /// <summary>PR6F: gift payment → webhook route sang gift handler.</summary>
    public bool IsGiftPayment => ReferenceType == ReferenceTypes.PriorityGift;

    public void MarkPaid(string? providerReference)
    {
        if (Status != GatewayPaymentStatus.Pending)
            throw new InvalidOperationException($"Gateway payment {Id} is {Status} — only Pending can be marked paid.");
        Status = GatewayPaymentStatus.Paid;
        PaidAt = DateTime.UtcNow;
        ProviderReference = providerReference;
        UpdateAudit();
    }

    public void MarkFailed()
    {
        if (Status == GatewayPaymentStatus.Paid)
            throw new InvalidOperationException($"Gateway payment {Id} already Paid — cannot fail.");
        Status = GatewayPaymentStatus.Failed;
        UpdateAudit();
    }
}
