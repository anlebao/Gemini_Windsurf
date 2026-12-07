using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using VanAn.CoreHub.Infrastructure.Entities;
using VanAn.CoreHub.Infrastructure.Messaging;
using VanAn.CoreHub.Repositories;
using VanAn.CoreHub.Services;
using VanAn.Shared.Domain;
using VanAn.Shared.Services;
using Xunit;
using IOrderAccountingService = VanAn.CoreHub.Services.IAccountingService;

namespace VanAn.Core.Tests.Services;

/// <summary>
/// PA-11: Accounting posting toggle (per-tenant ShopFeatureSettings.Accounting_Sync_Enabled —
/// canonical flag cho "cho phép dữ liệu đẩy qua accounting"). OFF → order/payment events
/// vẫn ghi nhận (status Paid, payment row, outbox sync) nhưng posting strategy skip →
/// 0 AccountingEntry mới. Gate đặt TRONG GenerateForPaymentAsync +
/// GenerateAccountingEntriesAsync → mọi caller (POS confirm, PaymentConfirmedSubscriber,
/// WalletService, AccountingPostingIntentWorker) đều bị chặn — kể cả intent replay
/// (no retro-post policy: backlog không bù khi bật lại).
/// </summary>
public class OrderServicePostingGateTests
{
    private static readonly TenantId Tenant = new(Guid.Parse("dddddddd-dddd-dddd-dddd-dddddddddddd"));

    private readonly Mock<IOrderRepository> _orderRepo = new();
    private readonly Mock<IOrderAccountingService> _acct = new();
    private readonly Mock<IHKDBookRepository> _hkd = new();
    private readonly Mock<IAccountingEntryRepository> _entryRepo = new();
    private readonly Mock<IOutboxRepository> _outbox = new();
    private readonly Mock<IShopFeatureSettingsService> _settings = new();

    private OrderService BuildService(bool accountingEnabled)
    {
        _settings.Setup(s => s.IsEnabledAsync(
                It.IsAny<Guid>(), nameof(ShopFeatureSettingsDto.Accounting_Sync_Enabled), It.IsAny<CancellationToken>()))
            .ReturnsAsync(accountingEnabled);
        return new OrderService(
            _orderRepo.Object, _acct.Object, _hkd.Object, _entryRepo.Object,
            NullLogger<OrderService>.Instance,
            shopFeatureSettingsService: _settings.Object,
            outboxRepository: _outbox.Object);
    }

    private static Order NewOrder()
    {
        Guid orderId = Guid.NewGuid();
        OrderItem item = OrderItem.Create(Guid.NewGuid(), Tenant, orderId, Guid.NewGuid(), quantity: 1, unitPrice: 100m);
        return Order.Create(orderId, Tenant, null, [item]);
    }

    private void VerifyNoEntries() => _acct.Verify(a => a.CreateRevenueEntryAsync(
        It.IsAny<TenantId>(), It.IsAny<AccountingPeriod>(), It.IsAny<decimal>(), It.IsAny<string>(),
        It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<IndustrySector?>(), It.IsAny<DateTime?>(),
        It.IsAny<string?>(), It.IsAny<string?>()), Times.Never);

    private void VerifySomeEntries() => _acct.Verify(a => a.CreateRevenueEntryAsync(
        It.IsAny<TenantId>(), It.IsAny<AccountingPeriod>(), It.IsAny<decimal>(), It.IsAny<string>(),
        It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<IndustrySector?>(), It.IsAny<DateTime?>(),
        It.IsAny<string?>(), It.IsAny<string?>()), Times.AtLeastOnce);

    [Fact(DisplayName = "PA-11: flag OFF → GenerateForPaymentAsync không sinh entry")]
    public async Task GenerateForPayment_FlagOff_SkipsPosting()
    {
        var svc = BuildService(accountingEnabled: false);
        Order order = NewOrder();
        var payment = new OrderPaymentEntity(Tenant, order.Id, 110m, "CASH", "TXN-G1");

        await svc.GenerateForPaymentAsync(order, payment, Tenant);

        VerifyNoEntries();
    }

    [Fact(DisplayName = "PA-11: flag OFF → GenerateAccountingEntriesAsync không sinh entry")]
    public async Task GenerateAccountingEntries_FlagOff_SkipsPosting()
    {
        var svc = BuildService(accountingEnabled: false);
        Order order = NewOrder();

        await svc.GenerateAccountingEntriesAsync(order, Tenant);

        VerifyNoEntries();
    }

    [Fact(DisplayName = "PA-11: flag ON → GenerateForPaymentAsync sinh entry như hiện trạng")]
    public async Task GenerateForPayment_FlagOn_Posts()
    {
        var svc = BuildService(accountingEnabled: true);
        Order order = NewOrder();
        var payment = new OrderPaymentEntity(Tenant, order.Id, 110m, "CASH", "TXN-G2");

        await svc.GenerateForPaymentAsync(order, payment, Tenant);

        VerifySomeEntries();
    }

    [Fact(DisplayName = "PA-11: flag OFF → ConfirmPaymentAsync vẫn Paid + sync event, 0 entry")]
    public async Task ConfirmPayment_FlagOff_OrderStillPaid_NoEntries()
    {
        var svc = BuildService(accountingEnabled: false);
        Guid orderId = Guid.NewGuid();
        OrderItem item = OrderItem.Create(Guid.NewGuid(), Tenant, orderId, Guid.NewGuid(), quantity: 1, unitPrice: 100m);
        Order order = Order.Create(orderId, Tenant, null, [item]);
        _ = _orderRepo.Setup(x => x.GetByIdAsync(It.IsAny<OrderId>(), It.IsAny<TenantId>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(order);
        _ = _orderRepo.Setup(x => x.GetByIdWithIncludesAsync(orderId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(order);

        await svc.ConfirmPaymentAsync(orderId, Tenant.Value, "TXN-G3");

        Assert.Equal("Paid", order.PaymentStatus);
        _outbox.Verify(x => x.EnqueueAsync(
            It.Is<OutboxEvent>(e => e.EventType == "OrderPaymentStatusChanged"),
            It.IsAny<CancellationToken>()), Times.Once);
        VerifyNoEntries();
    }

    [Fact(DisplayName = "PA-11: flag OFF → GenerateForPaymentAsync cho reseller path cũng bị chặn")]
    public async Task GenerateForPayment_FlagOff_ResellerAlsoSkipped()
    {
        var svc = BuildService(accountingEnabled: false);
        Guid orderId = Guid.NewGuid();
        OrderItem item = OrderItem.Create(Guid.NewGuid(), Tenant, orderId, Guid.NewGuid(), quantity: 1, unitPrice: 100m);
        Order order = Order.Create(orderId, Tenant, null, [item]);
        order.SetResellerPricing(80m, 100m, 10m, 0m, 0.05m, 0.01m);
        var payment = new OrderPaymentEntity(Tenant, order.Id, 110m, "COD", "TXN-G4");

        await svc.GenerateForPaymentAsync(order, payment, Tenant);

        VerifyNoEntries();
    }

    [Fact(DisplayName = "PA-11: không có settings service (legacy ctor) → default ON, sinh entry")]
    public async Task GenerateForPayment_NoSettingsService_DefaultsOn()
    {
        var svc = new OrderService(
            _orderRepo.Object, _acct.Object, _hkd.Object, _entryRepo.Object,
            NullLogger<OrderService>.Instance);
        Order order = NewOrder();
        var payment = new OrderPaymentEntity(Tenant, order.Id, 110m, "CASH", "TXN-G5");

        await svc.GenerateForPaymentAsync(order, payment, Tenant);

        VerifySomeEntries();
    }
}
