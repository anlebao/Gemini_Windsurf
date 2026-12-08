using System.Net;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using VanAn.CoreHub.Infrastructure;
using VanAn.CoreHub.Infrastructure.Messaging;
using VanAn.CoreHub.Services;
using VanAn.CoreHub.Services.Payments;
using VanAn.CoreHub.Services.Providers.Payments;
using VanAn.CoreHub.Tests.TestInfrastructure;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Aggregates.PaymentAggregate;
using Xunit;
using TenantAggregate = VanAn.Shared.Domain.Aggregates.TenantAggregate.Tenant;

namespace VanAn.Core.Tests.Payments;

/// <summary>
/// A3 Phase B (task_p1_payment_gateway §8 — Tingee pivot): TDD cho Tingee adapter +
/// webhook lifecycle. Model D: credentials platform env, per-tenant chỉ merchant/shop/VA.
/// Webhook auto-confirm tái dùng IWalletService.ConfirmExternalPaymentAsync (đã có
/// FOR UPDATE lock + VietQR_TransactionId dedup). Idempotent bắt buộc (Tingee 5-retry).
/// </summary>
public class PaymentGatewayTests
{
    private const string Secret = "test-tingee-secret-0123456789";

    private static TingeeGatewayOptions Opts() => new()
    {
        ClientId = "test-client-id",
        ClientSecret = Secret,
        WebhookSecret = Secret,
        BaseUrl = "https://uat-open-api.tingee.vn"
    };

    // ══════════════ TingeeProvider — signature + link (mock HttpClient) ══════════════

    /// <summary>Tingee webhook body chuẩn + headers ts/sig đúng protocol HMAC-SHA512.</summary>
    private static (string Body, string Ts, string Sig) BuildSignedWebhook(
        string orderRef, decimal amount, string secret = Secret, string status = "success")
    {
        var body = $$"""{"orderId":"{{orderRef}}","status":"{{status}}","paidAmount":{{(long)amount}},"transactionCode":"TXN{{orderRef}}"}""";
        var ts = TingeeGatewaySignature.TimestampUtc7(DateTime.UtcNow);
        return (body, ts, TingeeGatewaySignature.Sign(ts, body, secret));
    }

    [Fact]
    public void Tingee_VerifyWebhook_Valid_Parses()
    {
        var provider = new TingeeProvider(new HttpClient(), Opts(), NullLogger<TingeeProvider>.Instance);
        var (body, ts, sig) = BuildSignedWebhook("GPabc", 165_000m);

        var ok = provider.TryVerifyAndParseWebhook(body, ts, sig, Secret, out var evt);

        Assert.True(ok);
        Assert.NotNull(evt);
        Assert.Equal("GPabc", evt!.OrderRef);
        Assert.True(evt.IsSuccess);
        Assert.Equal(165_000m, evt.PaidAmount);
        Assert.Equal("TXNGPabc", evt.ProviderTransactionCode);
    }

    [Fact]
    public void Tingee_VerifyWebhook_TamperedAmount_Fails()
    {
        var provider = new TingeeProvider(new HttpClient(), Opts(), NullLogger<TingeeProvider>.Instance);
        var (body, ts, sig) = BuildSignedWebhook("GPabc", 165_000m);
        body = body.Replace("165000", "165001"); // tamper, signature giữ nguyên

        var ok = provider.TryVerifyAndParseWebhook(body, ts, sig, Secret, out _);

        Assert.False(ok);
    }

    [Fact]
    public void Tingee_VerifyWebhook_WrongSecret_Fails()
    {
        var provider = new TingeeProvider(new HttpClient(), Opts(), NullLogger<TingeeProvider>.Instance);
        var (body, ts, sig) = BuildSignedWebhook("GPabc", 165_000m);

        var ok = provider.TryVerifyAndParseWebhook(body, ts, sig, "other-secret", out _);

        Assert.False(ok);
    }

    [Fact]
    public void Tingee_VerifyWebhook_NonSuccess_Parses_ButNotSuccess()
    {
        var provider = new TingeeProvider(new HttpClient(), Opts(), NullLogger<TingeeProvider>.Instance);
        var (body, ts, sig) = BuildSignedWebhook("GPabc", 165_000m, status: "expired");

        var ok = provider.TryVerifyAndParseWebhook(body, ts, sig, Secret, out var evt);

        Assert.True(ok);
        Assert.False(evt!.IsSuccess);
    }

    [Fact]
    public async Task Tingee_CreateLink_SendsSignedRequest_WithMerchant()
    {
        HttpRequestMessage? captured = null;
        var handler = new StubHandler(req =>
        {
            captured = new HttpRequestMessage(req.Method, req.RequestUri);
            foreach (var h in req.Headers)
                captured.Headers.TryAddWithoutValidation(h.Key, h.Value);
            captured.Content = new StringContent(
                req.Content!.ReadAsStringAsync().GetAwaiter().GetResult());
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    """{"code":"00","data":"https://pay.tingee.vn/checkout/abc"}""",
                    Encoding.UTF8, "application/json")
            };
        });
        var provider = new TingeeProvider(new HttpClient(handler), Opts(), NullLogger<TingeeProvider>.Instance);
        var cfg = SeedConfig(new TenantId(Guid.NewGuid()));

        var result = await provider.CreatePaymentLinkAsync(
            cfg, "GPabc", 165_000m, "DH test", "https://app/ok");

        Assert.Equal("https://pay.tingee.vn/checkout/abc", result.CheckoutUrl);
        Assert.NotNull(captured);
        var sent = await captured!.Content!.ReadAsStringAsync();
        Assert.Contains("\"orderId\":\"GPabc\"", sent);
        Assert.Contains("\"merchantId\":\"m-1\"", sent);
        Assert.Equal("test-client-id", captured.Headers.GetValues("x-client-id").Single());
        Assert.True(captured.Headers.Contains("x-request-timestamp"));
        Assert.True(captured.Headers.Contains("x-signature"));
    }

    // ══════════════ PaymentGatewayService — lifecycle ══════════════

    private static PaymentProviderConfig SeedConfig(TenantId tid) =>
        new(tid, "tingee", "m-1", "s-1");

    private static async Task<(VanAnDbContext db, TenantId tid, Order order, PaymentProviderConfig cfg)>
        SeedResellerOrderAsync(TestContextScope scope, decimal sell = 150_000m, decimal fee = 15_000m)
    {
        var db = scope.Context;
        var tid = new TenantId(Guid.NewGuid());
        db.Tenants.Add(TenantAggregate.CreateCompany(tid, "Shop A"));
        var cfg = SeedConfig(tid);
        db.PaymentProviderConfigs.Add(cfg);
        var order = Order.Create(Guid.NewGuid(), tid, null, new List<OrderItem>());
        order.SetResellerPricing(100_000m, sell, sell - 100_000m, fee, 0.05m, 0.02m);
        db.Orders.Add(order);
        await db.SaveChangesAsync();
        return (db, tid, order, cfg);
    }

    private static PaymentGatewayService NewSvc(
        VanAnDbContext db, IPaymentProvider? provider = null)
    {
        var wallet = new WalletService(db, new TestTenantProvider(), NullLogger<WalletService>.Instance,
            Mock.Of<IOrderService>(), Mock.Of<IOutboxRepository>());
        return new PaymentGatewayService(
            db,
            new[] { provider ?? new TingeeProvider(new HttpClient(), Opts(), NullLogger<TingeeProvider>.Instance) },
            wallet,
            Opts(),
            NullLogger<PaymentGatewayService>.Instance);
    }

    private sealed class FakeProvider : IPaymentProvider
    {
        public string ProviderId => "tingee";

        public Task<PaymentLinkResult> CreatePaymentLinkAsync(
            PaymentProviderConfig config, string orderRef, decimal amountVnd,
            string description, string? returnUrl, CancellationToken ct = default)
            => Task.FromResult(PaymentLinkResult.Ok(orderRef,
                $"https://pay.tingee.vn/checkout/{orderRef}"));

        public bool TryVerifyAndParseWebhook(string rawBody, string? timestamp, string? signature,
            string secret, out PaymentWebhookEvent? evt)
        {
            var real = new TingeeProvider(new HttpClient(), Opts(), NullLogger<TingeeProvider>.Instance);
            return real.TryVerifyAndParseWebhook(rawBody, timestamp, signature, secret, out evt);
        }
    }

    private static string RefOf(Guid orderId) => $"GP{orderId:N}";

    [Fact]
    public async Task CreateLink_Saves_Pending()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var (db, tid, order, _) = await SeedResellerOrderAsync(scope);
        var svc = NewSvc(db, new FakeProvider());

        var gp = await svc.CreateLinkAsync(tid.Value, order.Id, "https://app/ok");

        Assert.NotEmpty(gp.CheckoutUrl);
        var saved = await db.GatewayPayments.IgnoreQueryFilters().SingleAsync();
        Assert.Equal(order.Id, saved.OrderId);
        Assert.Equal(GatewayPaymentStatus.Pending, saved.Status);
        Assert.Equal(RefOf(order.Id), saved.ProviderOrderRef);
        Assert.Equal(165_000m, saved.Amount); // sellPrice + deliveryFee
    }

    [Fact]
    public async Task CreateLink_Replay_Returns_Same_Pending()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var (db, tid, order, _) = await SeedResellerOrderAsync(scope);
        var svc = NewSvc(db, new FakeProvider());

        var first = await svc.CreateLinkAsync(tid.Value, order.Id, "https://a");
        var second = await svc.CreateLinkAsync(tid.Value, order.Id, "https://a");

        Assert.Equal(first.Id, second.Id);
        Assert.Equal(1, await db.GatewayPayments.IgnoreQueryFilters().CountAsync());
    }

    [Fact]
    public async Task CreateLink_NoConfig_Throws()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var (db, tid, order, _) = await SeedResellerOrderAsync(scope);
        db.PaymentProviderConfigs.RemoveRange(db.PaymentProviderConfigs.IgnoreQueryFilters());
        await db.SaveChangesAsync();
        var svc = NewSvc(db, new FakeProvider());

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            svc.CreateLinkAsync(tid.Value, order.Id, "https://a"));
    }

    [Fact]
    public async Task Webhook_Happy_Confirms_And_MarksPaid()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var (db, tid, order, _) = await SeedResellerOrderAsync(scope);
        var svc = NewSvc(db, new FakeProvider());
        await svc.CreateLinkAsync(tid.Value, order.Id, "https://a");
        var (body, ts, sig) = BuildSignedWebhook(RefOf(order.Id), 165_000m);

        var result = await svc.HandleTingeeWebhookAsync(body, ts, sig);

        Assert.Equal(WebhookResult.Success, result);
        var gp = await db.GatewayPayments.IgnoreQueryFilters().SingleAsync();
        Assert.Equal(GatewayPaymentStatus.Paid, gp.Status);
        var txs = await db.WalletTransactions.IgnoreQueryFilters()
            .Where(t => t.RelatedOrderId == order.Id).ToListAsync();
        Assert.Contains(txs, t => t.Type == WalletTransactionType.ExternalPayment);
    }

    [Fact]
    public async Task Webhook_Replay_NoDouble()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var (db, tid, order, _) = await SeedResellerOrderAsync(scope);
        var svc = NewSvc(db, new FakeProvider());
        await svc.CreateLinkAsync(tid.Value, order.Id, "https://a");
        var (body, ts, sig) = BuildSignedWebhook(RefOf(order.Id), 165_000m);

        await svc.HandleTingeeWebhookAsync(body, ts, sig);
        var second = await svc.HandleTingeeWebhookAsync(body, ts, sig); // replay

        Assert.Equal(WebhookResult.AlreadyProcessed, second);
        var txCount = await db.WalletTransactions.IgnoreQueryFilters()
            .CountAsync(t => t.RelatedOrderId == order.Id
                && t.Type == WalletTransactionType.ExternalPayment);
        Assert.Equal(1, txCount);
    }

    [Fact]
    public async Task Webhook_BadSignature_Rejected()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var (db, tid, order, _) = await SeedResellerOrderAsync(scope);
        var svc = NewSvc(db, new FakeProvider());
        await svc.CreateLinkAsync(tid.Value, order.Id, "https://a");
        var (body, ts, sig) = BuildSignedWebhook(RefOf(order.Id), 165_000m, secret: "wrong-key");

        var result = await svc.HandleTingeeWebhookAsync(body, ts, sig);

        Assert.Equal(WebhookResult.InvalidSignature, result);
        var gp = await db.GatewayPayments.IgnoreQueryFilters().SingleAsync();
        Assert.Equal(GatewayPaymentStatus.Pending, gp.Status);
    }

    [Fact]
    public async Task Webhook_UnknownOrderRef_Rejected()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var (db, _, _, _) = await SeedResellerOrderAsync(scope);
        var svc = NewSvc(db, new FakeProvider());
        var (body, ts, sig) = BuildSignedWebhook("GPunknown00000000000000000000000", 165_000m);

        var result = await svc.HandleTingeeWebhookAsync(body, ts, sig);

        Assert.Equal(WebhookResult.UnknownOrder, result);
    }

    [Fact]
    public async Task Webhook_AmountMismatch_Rejected()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var (db, tid, order, _) = await SeedResellerOrderAsync(scope);
        var svc = NewSvc(db, new FakeProvider());
        await svc.CreateLinkAsync(tid.Value, order.Id, "https://a");
        var (body, ts, sig) = BuildSignedWebhook(RefOf(order.Id), 100m); // đúng sig, sai tiền

        var result = await svc.HandleTingeeWebhookAsync(body, ts, sig);

        Assert.Equal(WebhookResult.AmountMismatch, result);
        var gp = await db.GatewayPayments.IgnoreQueryFilters().SingleAsync();
        Assert.Equal(GatewayPaymentStatus.Pending, gp.Status);
    }

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> responder)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(responder(request));
    }
}
