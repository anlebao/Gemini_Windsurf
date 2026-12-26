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
using VanAn.Shared.Domain.Common;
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

    private static IReadOnlyDictionary<string, string> Headers(string ts, string sig) =>
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["x-request-timestamp"] = ts,
            ["x-signature"] = sig
        };

    // ══════════════ Tingee url-validation handshake (dashboard webhook registration) ══════════════

    /// <summary>Tingee gửi {plainToken} → phải trả {plainToken, encryptedToken=HMAC-SHA256}.</summary>
    [Fact]
    public void Tingee_UrlValidation_ReturnsEncryptedToken()
    {
        var provider = new TingeeProvider(new HttpClient(), Opts(), NullLogger<TingeeProvider>.Instance);

        var ok = provider.TryHandleUrlValidation("{\"plainToken\":\"challenge-abc\"}", out var resp);

        Assert.True(ok);
        var json = System.Text.Json.JsonSerializer.Serialize(resp);
        var expected = TingeeGatewaySignature.EncryptedToken("challenge-abc", Secret);
        Assert.Contains("challenge-abc", json);
        Assert.Contains(expected, json);
    }

    /// <summary>Thiếu plainToken → fail (controller map 400).</summary>
    [Fact]
    public void Tingee_UrlValidation_MissingToken_Fails()
    {
        var provider = new TingeeProvider(new HttpClient(), Opts(), NullLogger<TingeeProvider>.Instance);

        Assert.False(provider.TryHandleUrlValidation("{}", out _));
        Assert.False(provider.TryHandleUrlValidation("not-json", out _));
    }

    /// <summary>Provider không hỗ trợ challenge (payOS...) → false qua service.</summary>
    [Fact]
    public void UrlValidation_UnsupportedProvider_False()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var (db, _, _, _) = SeedResellerOrderAsync(scope).GetAwaiter().GetResult();
        var svc = NewSvc(db, new SecondFakeProvider());

        Assert.False(svc.TryHandleUrlValidation("payos", "{}", out _));
    }

    /// <summary>Service-level: tingee challenge route → response có encryptedToken.</summary>
    [Fact]
    public void UrlValidation_Tingee_ViaService_Ok()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var (db, _, _, _) = SeedResellerOrderAsync(scope).GetAwaiter().GetResult();
        var svc = NewSvc(db, new FakeProvider());

        var ok = svc.TryHandleUrlValidation("tingee", "{\"plainToken\":\"xyz\"}", out var resp);

        Assert.True(ok);
        Assert.Contains("xyz", System.Text.Json.JsonSerializer.Serialize(resp));
    }

    [Fact]
    public void Tingee_VerifyWebhook_Valid_Parses()
    {
        var provider = new TingeeProvider(new HttpClient(), Opts(), NullLogger<TingeeProvider>.Instance);
        var (body, ts, sig) = BuildSignedWebhook("GPabc", 165_000m);

        var ok = provider.TryVerifyAndParseWebhook(body, Headers(ts, sig), out var evt);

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

        var ok = provider.TryVerifyAndParseWebhook(body, Headers(ts, sig), out _);

        Assert.False(ok);
    }

    [Fact]
    public void Tingee_VerifyWebhook_MissingHeaders_Fails()
    {
        var provider = new TingeeProvider(new HttpClient(), Opts(), NullLogger<TingeeProvider>.Instance);
        var (body, _, _) = BuildSignedWebhook("GPabc", 165_000m);

        var ok = provider.TryVerifyAndParseWebhook(
            body, new Dictionary<string, string>(), out _);

        Assert.False(ok);
    }

    [Fact]
    public void Tingee_VerifyWebhook_WrongSecret_Fails()
    {
        var provider = new TingeeProvider(new HttpClient(),
            new TingeeGatewayOptions { ClientId = "x", ClientSecret = "other-secret", WebhookSecret = "other-secret" },
            NullLogger<TingeeProvider>.Instance);
        var (body, ts, sig) = BuildSignedWebhook("GPabc", 165_000m);

        var ok = provider.TryVerifyAndParseWebhook(body, Headers(ts, sig), out _);

        Assert.False(ok);
    }

    [Fact]
    public void Tingee_VerifyWebhook_NonSuccess_Parses_ButNotSuccess()
    {
        var provider = new TingeeProvider(new HttpClient(), Opts(), NullLogger<TingeeProvider>.Instance);
        var (body, ts, sig) = BuildSignedWebhook("GPabc", 165_000m, status: "expired");

        var ok = provider.TryVerifyAndParseWebhook(body, Headers(ts, sig), out var evt);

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
        VanAnDbContext db, IPaymentProvider provider, IMeteringClient? metering = null,
        INotificationCenterService? notify = null)
        => NewSvc(db, new[] { provider }, metering, notify);

    private static PaymentGatewayService NewSvc(
        VanAnDbContext db, IPaymentProvider[]? providers = null, IMeteringClient? metering = null,
        INotificationCenterService? notify = null)
    {
        var wallet = new WalletService(db, new TestTenantProvider(), NullLogger<WalletService>.Instance,
            Mock.Of<IOrderService>(), Mock.Of<IOutboxRepository>());
        return new PaymentGatewayService(
            db,
            providers is { Length: > 0 } ? providers
                : new[] { new TingeeProvider(new HttpClient(), Opts(), NullLogger<TingeeProvider>.Instance) },
            wallet,
            NullLogger<PaymentGatewayService>.Instance,
            metering,
            notify);
    }

    private sealed class FakeProvider : IPaymentProvider
    {
        public string ProviderId => "tingee";

        public Task<PaymentLinkResult> CreatePaymentLinkAsync(
            PaymentProviderConfig config, string orderRef, decimal amountVnd,
            string description, string? returnUrl, CancellationToken ct = default)
            => Task.FromResult(PaymentLinkResult.Ok(orderRef,
                $"https://pay.tingee.vn/checkout/{orderRef}"));

        public bool TryVerifyAndParseWebhook(
            string rawBody, IReadOnlyDictionary<string, string> headers,
            out PaymentWebhookEvent? evt)
        {
            var real = new TingeeProvider(new HttpClient(), Opts(), NullLogger<TingeeProvider>.Instance);
            return real.TryVerifyAndParseWebhook(rawBody, headers, out evt);
        }

        public bool TryHandleUrlValidation(string rawBody, out object? response)
        {
            var real = new TingeeProvider(new HttpClient(), Opts(), NullLogger<TingeeProvider>.Instance);
            return real.TryHandleUrlValidation(rawBody, out response);
        }
    }

    /// <summary>Provider thứ hai (giả lập "payos") — verify bằng shared-secret header đơn giản.</summary>
    private sealed class SecondFakeProvider : IPaymentProvider
    {
        public string ProviderId => "payos";
        public int VerifyCalls;

        public Task<PaymentLinkResult> CreatePaymentLinkAsync(
            PaymentProviderConfig config, string orderRef, decimal amountVnd,
            string description, string? returnUrl, CancellationToken ct = default)
            => Task.FromResult(PaymentLinkResult.Ok(orderRef,
                $"https://pay.payos.vn/checkout/{orderRef}"));

        public bool TryVerifyAndParseWebhook(
            string rawBody, IReadOnlyDictionary<string, string> headers,
            out PaymentWebhookEvent? evt)
        {
            VerifyCalls++;
            evt = null;
            if (!headers.TryGetValue("x-payos-secret", out var s) || s != "payos-test-secret")
                return false;
            var refM = System.Text.RegularExpressions.Regex.Match(rawBody, "\"orderRef\":\"([^\"]+)\"");
            var amtM = System.Text.RegularExpressions.Regex.Match(rawBody, "\"paidAmount\":(\\d+)");
            if (!refM.Success) return false;
            evt = new PaymentWebhookEvent(refM.Groups[1].Value, true,
                amtM.Success ? decimal.Parse(amtM.Groups[1].Value) : 0m, "PAYOS-TXN");
            return true;
        }
    }

    // Mirror PaymentGatewayService.CompactRef — orderRef nén base64url 24 ký tự
    // (F15b: Tingee orderId ≤32, format hex:N + prefix = 34 đã bỏ).
    private static string RefOf(Guid orderId)
        => "GP" + Convert.ToBase64String(orderId.ToByteArray()).Replace('+', '-').Replace('/', '_').TrimEnd('=');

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

        var result = await svc.HandleWebhookAsync("tingee", body, Headers(ts, sig));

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

        await svc.HandleWebhookAsync("tingee", body, Headers(ts, sig));
        var second = await svc.HandleWebhookAsync("tingee", body, Headers(ts, sig)); // replay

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

        var result = await svc.HandleWebhookAsync("tingee", body, Headers(ts, sig));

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

        var result = await svc.HandleWebhookAsync("tingee", body, Headers(ts, sig));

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

        var result = await svc.HandleWebhookAsync("tingee", body, Headers(ts, sig));

        Assert.Equal(WebhookResult.AmountMismatch, result);
        var gp = await db.GatewayPayments.IgnoreQueryFilters().SingleAsync();
        Assert.Equal(GatewayPaymentStatus.Pending, gp.Status);
    }

    // ══════════════ A3 Phase C — provider-agnostic seam (fallback payOS) ══════════════

    /// <summary>Webhook route gửi providerId — phải resolve đúng adapter, sai provider → reject.</summary>
    [Fact]
    public async Task Webhook_Routes_To_Correct_Provider()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var (db, tid, order, _) = await SeedResellerOrderAsync(scope);
        var payos = new SecondFakeProvider();
        var svc = NewSvc(db, new IPaymentProvider[] { new FakeProvider(), payos });

        // Seed 1 GatewayPayment provider "payos" thủ công (CreateLink cần config payos)
        db.PaymentProviderConfigs.Add(new PaymentProviderConfig(tid, "payos", "pm-1", "ps-1"));
        var gp = GatewayPayment.Create(tid, order.Id, "payos", $"GP{order.Id:N}",
            165_000m, "https://pay.payos.vn/checkout/x");
        db.GatewayPayments.Add(gp);
        await db.SaveChangesAsync();

        var body = $$"""{"orderRef":"GP{{order.Id:N}}","paidAmount":165000}""";
        var headers = new Dictionary<string, string> { ["x-payos-secret"] = "payos-test-secret" };

        var result = await svc.HandleWebhookAsync("payos", body, headers);

        Assert.Equal(WebhookResult.Success, result);
        Assert.Equal(1, payos.VerifyCalls);
        Assert.Equal(GatewayPaymentStatus.Paid, (await db.GatewayPayments.IgnoreQueryFilters().SingleAsync()).Status);
    }

    /// <summary>Provider chưa đăng ký DI → InvalidOperationException (controller map 400).</summary>
    [Fact]
    public async Task Webhook_UnknownProvider_Throws()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var (db, _, _, _) = await SeedResellerOrderAsync(scope);
        var svc = NewSvc(db, new FakeProvider());

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            svc.HandleWebhookAsync("stripe", "{}", new Dictionary<string, string>()));
    }

    /// <summary>Tenant có 2 config active (tingee+payos) không chỉ định provider → lỗi rõ ràng.</summary>
    [Fact]
    public async Task CreateLink_AmbiguousProviders_Throws()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var (db, tid, order, _) = await SeedResellerOrderAsync(scope);
        db.PaymentProviderConfigs.Add(new PaymentProviderConfig(tid, "payos", "pm-1"));
        await db.SaveChangesAsync();
        var svc = NewSvc(db, new IPaymentProvider[] { new FakeProvider(), new SecondFakeProvider() });

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            svc.CreateLinkAsync(tid.Value, order.Id, "https://a"));
        Assert.Contains("specify 'provider'", ex.Message);
    }

    /// <summary>Nhiều config active nhưng chỉ định provider → dùng đúng config + provider đó.</summary>
    [Fact]
    public async Task CreateLink_ExplicitProvider_Resolves()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var (db, tid, order, _) = await SeedResellerOrderAsync(scope);
        db.PaymentProviderConfigs.Add(new PaymentProviderConfig(tid, "payos", "pm-1"));
        await db.SaveChangesAsync();
        var svc = NewSvc(db, new IPaymentProvider[] { new FakeProvider(), new SecondFakeProvider() });

        var gp = await svc.CreateLinkAsync(tid.Value, order.Id, "https://a", "payos");

        Assert.Equal("payos", gp.Provider);
        Assert.StartsWith("https://pay.payos.vn/", gp.CheckoutUrl);
    }

    /// <summary>Chỉ định provider tenant chưa config → lỗi nói rõ provider thiếu.</summary>
    [Fact]
    public async Task CreateLink_ProviderNotConfigured_Throws()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var (db, tid, order, _) = await SeedResellerOrderAsync(scope);
        var svc = NewSvc(db, new IPaymentProvider[] { new FakeProvider(), new SecondFakeProvider() });

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            svc.CreateLinkAsync(tid.Value, order.Id, "https://a", "payos"));
        Assert.Contains("'payos'", ex.Message);
    }

    /// <summary>Upsert tạo mới khi chưa có; lần 2 cập nhật cùng (tenant,provider) không nhân đôi.</summary>
    [Fact]
    public async Task UpsertConfig_CreateThenUpdate_SameRow()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var db = scope.Context;
        var tid = new TenantId(Guid.NewGuid());
        db.Tenants.Add(TenantAggregate.CreateCompany(tid, "Shop B"));
        await db.SaveChangesAsync();
        var svc = NewSvc(db, new FakeProvider());

        var c1 = await svc.UpsertProviderConfigAsync(
            tid.Value, "tingee", "m-1", "s-1", "VA123", "970422", true);
        var c2 = await svc.UpsertProviderConfigAsync(
            tid.Value, "tingee", "m-2", "s-2", null, null, true);

        Assert.Equal(c1.Id, c2.Id);
        Assert.Equal(1, await db.PaymentProviderConfigs.IgnoreQueryFilters().CountAsync());
        Assert.Equal("m-2", c2.MerchantId);
        Assert.Null(c2.VaAccountNumber);
    }

    /// <summary>Upsert IsActive=false → config không còn dùng được cho CreateLink.</summary>
    [Fact]
    public async Task UpsertConfig_Deactivate_BlocksCreateLink()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var (db, tid, order, _) = await SeedResellerOrderAsync(scope);
        var svc = NewSvc(db, new FakeProvider());

        await svc.UpsertProviderConfigAsync(tid.Value, "tingee", "m-1", "s-1", null, null, false);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            svc.CreateLinkAsync(tid.Value, order.Id, "https://a"));
    }

    /// <summary>GetPaymentForOrder trả payment mới nhất của đơn (để UI hiện QR/status).</summary>
    [Fact]
    public async Task GetPaymentForOrder_Returns_Latest()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var (db, tid, order, _) = await SeedResellerOrderAsync(scope);
        var svc = NewSvc(db, new FakeProvider());

        Assert.Null(await svc.GetPaymentForOrderAsync(order.Id));
        var gp = await svc.CreateLinkAsync(tid.Value, order.Id, "https://a");
        var found = await svc.GetPaymentForOrderAsync(order.Id);
        Assert.Equal(gp.Id, found!.Id);
    }

    /// <summary>GetProviderConfigs trả list config của tenant cho admin xem.</summary>
    [Fact]
    public async Task GetProviderConfigs_Returns_Tenant_Configs()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var (db, tid, _, _) = await SeedResellerOrderAsync(scope);
        var svc = NewSvc(db, new FakeProvider());

        var list = await svc.GetProviderConfigsAsync(tid.Value);

        Assert.Single(list);
        Assert.Equal("tingee", list[0].Provider);
        Assert.Empty(await svc.GetProviderConfigsAsync(Guid.NewGuid()));
    }

    // ══════════════ Wallet gate — Tingee có phí → ví nền tảng dương mới được tạo link ══════════════

    private sealed class FakeMetering(decimal? balance) : IMeteringClient
    {
        public Task<bool> RecordUsageAsync(MeteringUsageEvent evt, MeteringTenantAttributes? attributes = null, CancellationToken ct = default)
            => Task.FromResult(true);
        public Task<bool> RecordUsageBatchAsync(IReadOnlyList<MeteringUsageEvent> events, MeteringTenantAttributes? attributes = null, CancellationToken ct = default)
            => Task.FromResult(true);
        public Task<MeteringBalanceCheck?> CheckBalanceAsync(Guid tenantId, string serviceCode, MeteringTenantAttributes? attributes = null, CancellationToken ct = default)
            => Task.FromResult<MeteringBalanceCheck?>(null);
        public Task<MeteringWalletInfo?> GetWalletAsync(Guid tenantId, CancellationToken ct = default)
            => Task.FromResult(balance == null ? null : new MeteringWalletInfo(balance.Value, null));
    }

    /// <summary>Ví nền tảng = 0 → chặn tạo link (Tingee thu phí, không cho chạy nợ).</summary>
    [Fact]
    public async Task CreateLink_WalletEmpty_Throws()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var (db, tid, order, _) = await SeedResellerOrderAsync(scope);
        var svc = NewSvc(db, new FakeProvider(), metering: new FakeMetering(0m));

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            svc.CreateLinkAsync(tid.Value, order.Id, "https://a"));
        Assert.Contains("wallet", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Ví âm (nợ phí) → cũng chặn.</summary>
    [Fact]
    public async Task CreateLink_WalletNegative_Throws()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var (db, tid, order, _) = await SeedResellerOrderAsync(scope);
        var svc = NewSvc(db, new FakeProvider(), metering: new FakeMetering(-50_000m));

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            svc.CreateLinkAsync(tid.Value, order.Id, "https://a"));
    }

    /// <summary>Ví dương → tạo link bình thường.</summary>
    [Fact]
    public async Task CreateLink_WalletPositive_Passes()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var (db, tid, order, _) = await SeedResellerOrderAsync(scope);
        var svc = NewSvc(db, new FakeProvider(), metering: new FakeMetering(100_000m));

        var gp = await svc.CreateLinkAsync(tid.Value, order.Id, "https://a");

        Assert.Equal(GatewayPaymentStatus.Pending, gp.Status);
    }

    /// <summary>G9 fail-open: metering lỗi/null wallet → cho qua (không chặn business vì metering down).</summary>
    [Fact]
    public async Task CreateLink_MeteringUnreachable_Allows()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var (db, tid, order, _) = await SeedResellerOrderAsync(scope);
        var svc = NewSvc(db, new FakeProvider(), metering: new FakeMetering(null));

        var gp = await svc.CreateLinkAsync(tid.Value, order.Id, "https://a");

        Assert.Equal(GatewayPaymentStatus.Pending, gp.Status);
    }

    // ══════════════ Payment-received notification → owner (TTS announce nguồn) ══════════════

    private sealed record OwnerNotification(
        NotificationCategory Category, string Title, string Body,
        string? ActionUrl, string? ReferenceType, Guid? ReferenceId);

    private sealed class FakeNotificationCenter : INotificationCenterService
    {
        public List<OwnerNotification> OwnerCalls { get; } = new();

        public Task CreateForOwnerAsync(
            TenantId tenantId, NotificationCategory category, string title, string body,
            string? actionUrl = null, string? referenceType = null, Guid? referenceId = null,
            TenantNotificationSeverity severity = TenantNotificationSeverity.Info,
            CancellationToken ct = default)
        {
            OwnerCalls.Add(new OwnerNotification(category, title, body, actionUrl, referenceType, referenceId));
            return Task.CompletedTask;
        }

        public Task<List<TenantNotification>> ListForOwnerAsync(
            TenantId tenantId, NotificationCategory? category = null, bool unreadOnly = false,
            int take = 100, CancellationToken ct = default) => Task.FromResult(new List<TenantNotification>());
        public Task<int> UnreadCountForOwnerAsync(TenantId tenantId, CancellationToken ct = default) => Task.FromResult(0);
        public Task MarkOwnerReadAsync(Guid notificationId, TenantId tenantId, CancellationToken ct = default) => Task.CompletedTask;
        public Task MarkAllOwnerReadAsync(TenantId tenantId, CancellationToken ct = default) => Task.CompletedTask;
        public Task CreateForCustomerAsync(Guid customerId, NotificationCategory category, string title, string body,
            string? actionUrl = null, string? referenceType = null, Guid? referenceId = null, CancellationToken ct = default)
            => Task.CompletedTask;
        public Task<List<PushNotificationDelivery>> ListForCustomerAsync(Guid customerId, int take = 100, CancellationToken ct = default)
            => Task.FromResult(new List<PushNotificationDelivery>());
        public Task<int> UnreadCountForCustomerAsync(Guid customerId, CancellationToken ct = default) => Task.FromResult(0);
        public Task MarkCustomerReadAsync(Guid notificationId, Guid customerId, CancellationToken ct = default) => Task.CompletedTask;
        public Task MarkAllCustomerReadAsync(Guid customerId, CancellationToken ct = default) => Task.CompletedTask;
    }

    /// <summary>Webhook paid → bắn thông báo owner category Payment (nguồn cho TTS "đã nhận Xđ").</summary>
    [Fact]
    public async Task Webhook_Happy_NotifiesOwner()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var (db, tid, order, _) = await SeedResellerOrderAsync(scope);
        var notify = new FakeNotificationCenter();
        var svc = NewSvc(db, new FakeProvider(), notify: notify);
        var gp = await svc.CreateLinkAsync(tid.Value, order.Id, "https://a");
        var (body, ts, sig) = BuildSignedWebhook(RefOf(order.Id), 165_000m);

        var result = await svc.HandleWebhookAsync("tingee", body, Headers(ts, sig));

        Assert.Equal(WebhookResult.Success, result);
        var call = Assert.Single(notify.OwnerCalls);
        Assert.Equal(NotificationCategory.Payment, call.Category);
        Assert.Contains("165", call.Body);
        Assert.Equal("GatewayPayment", call.ReferenceType);
        Assert.Equal(gp.Id, call.ReferenceId);
    }

    /// <summary>Replay (đã Paid) → không bắn thông báo lần 2.</summary>
    [Fact]
    public async Task Webhook_Replay_NoDuplicateNotification()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var (db, tid, order, _) = await SeedResellerOrderAsync(scope);
        var notify = new FakeNotificationCenter();
        var svc = NewSvc(db, new FakeProvider(), notify: notify);
        await svc.CreateLinkAsync(tid.Value, order.Id, "https://a");
        var (body, ts, sig) = BuildSignedWebhook(RefOf(order.Id), 165_000m);

        await svc.HandleWebhookAsync("tingee", body, Headers(ts, sig));
        await svc.HandleWebhookAsync("tingee", body, Headers(ts, sig));

        Assert.Single(notify.OwnerCalls);
    }

    /// <summary>Signature sai → không notify.</summary>
    [Fact]
    public async Task Webhook_BadSignature_NoNotification()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var (db, tid, order, _) = await SeedResellerOrderAsync(scope);
        var notify = new FakeNotificationCenter();
        var svc = NewSvc(db, new FakeProvider(), notify: notify);
        await svc.CreateLinkAsync(tid.Value, order.Id, "https://a");
        var (body, ts, sig) = BuildSignedWebhook(RefOf(order.Id), 165_000m, secret: "wrong-key");

        await svc.HandleWebhookAsync("tingee", body, Headers(ts, sig));

        Assert.Empty(notify.OwnerCalls);
    }

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> responder)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(responder(request));
    }
}
