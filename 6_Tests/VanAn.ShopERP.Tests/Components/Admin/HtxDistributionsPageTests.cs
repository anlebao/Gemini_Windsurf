using System.Net;
using System.Text;
using Bunit;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using VanAn.CoreHub.Services;
using VanAn.ShopERP.Services;
using Xunit;

namespace VanAn.ShopERP.Tests.Components.Admin;

/// <summary>
/// CEE CE-3.1 (2026-12-08): bUnit cho HtxDistributions.razor — run totals +
/// per-member details + warnings panel + sổ thu/chi.
/// </summary>
[Trait("Category", "AdminUI")]
public class HtxDistributionsPageTests : ComponentTestBase
{
    private static readonly Guid HtxId = Guid.Parse("cccc3333-0000-4000-8000-cccccccccccc");
    private static readonly Guid RunId = Guid.Parse("dddd4444-0000-4000-8000-dddddddddddd");

    private void RegisterClients(Func<HttpRequestMessage, HttpResponseMessage> responder)
    {
        var httpClient = new HttpClient(new StubGatewayHandler(responder)) { BaseAddress = new Uri("http://localhost") };
        var httpFactory = new Mock<IHttpClientFactory>();
        httpFactory.Setup(f => f.CreateClient(It.IsAny<string>())).Returns(httpClient);
        Services.AddSingleton(new HtxAdminApiClient(
            httpFactory.Object, new ConfigurationBuilder().Build(), Mock.Of<IJwtTokenService>(),
            new TestAuthenticationStateProvider(), NullLogger<HtxAdminApiClient>.Instance));
        Services.AddSingleton(new MembershipAdminApiClient(
            httpFactory.Object, new ConfigurationBuilder().Build(), Mock.Of<IJwtTokenService>(),
            new TestAuthenticationStateProvider(), NullLogger<MembershipAdminApiClient>.Instance));
    }

    private static HttpResponseMessage Json(string body) =>
        new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private static string RunJson(string status, bool withVoucher = false, decimal withheld = 0m) =>
        $$"""[{"id":"{{RunId}}","resolutionId":"{{Guid.NewGuid()}}","period":"2026-Q4","status":"{{status}}","version":1,"totalDistributable":100000000,"fundTrich":10000000,"otherTrich":0,"remainder":90000000,"patronagePool":54000000,"capitalPool":36000000,"undistributed":0,"warnings":["Patronage pool 60% < sàn Điều lệ 70% (Đ86.3a)."],"computedAt":"2026-12-21T10:00:00Z","computedByUserId":"{{Guid.NewGuid()}}","approvedByUserId":{{(status == "Proposed" ? "null" : $"\"{Guid.NewGuid()}\"")}},"approvedAt":{{(status == "Proposed" ? "null" : "\"2026-12-21T11:00:00Z\"")}},"paidByUserId":{{(status == "Paid" ? $"\"{Guid.NewGuid()}\"" : "null")}},"paidAt":{{(status == "Paid" ? "\"2026-12-21T12:00:00Z\"" : "null")}},"payoutVoucherNumber":{{(withVoucher ? "\"PC-2026-00001\"" : "null")}},"payoutJournalEntryId":{{(withVoucher ? $"\"{Guid.NewGuid()}\"" : "null")}},"details":[{"id":"{{Guid.NewGuid()}}","memberId":"{{Guid.NewGuid()}}","memberNumber":"HTX-0001","weightedShare":0.6,"capitalShare":0.4,"patronageAmount":32400000,"capitalAmount":14400000,"totalAmount":46800000,"withheldAmount":{{withheld}},"netAmount":{{46800000m - withheld}}}]}]""";

    private static HttpResponseMessage Responder(HttpRequestMessage req) =>
        ResponderWith(RunJson("Proposed"))(req);

    private static Func<HttpRequestMessage, HttpResponseMessage> ResponderWith(string runsJson) => req =>
    {
        var path = req.RequestUri!.AbsolutePath;
        if (path.EndsWith("htx-profiles"))
            return Json($$"""[{"htxTenantId":"{{HtxId}}","tenantName":"HTX Test B","charterVersion":"v1.0"}]""");
        if (path.EndsWith("distributions") && req.Method == HttpMethod.Get)
            return Json(runsJson);
        if (path.EndsWith("revenue-cost"))
            return Json("""{"revenues":[{"id":"00000000-0000-4000-8000-000000000001","period":"2026-Q4","source":"PlatformFee","amount":5000000,"sourceRef":"INV-1","description":"phí nền tảng","createdAt":"2026-12-20T00:00:00Z"}],"costs":[{"id":"00000000-0000-4000-8000-000000000002","period":"2026-Q4","category":"PlatformSaasFee","amount":3000000,"sourceRef":"SAAS-12","description":"phí SaaS","createdAt":"2026-12-20T00:00:00Z"}],"revenueBySource":[{"key":"PlatformFee","total":5000000}],"costByCategory":[{"key":"PlatformSaasFee","total":3000000}],"totalRevenue":5000000,"totalCost":3000000,"net":2000000}""");
        return new HttpResponseMessage(HttpStatusCode.NotFound);
    };

    [Fact(DisplayName = "CE-3.1-BU1: HtxDistributions render run totals + details + warnings")]
    public void HtxDistributions_Renders_Run_Details_Warnings()
    {
        RegisterClients(Responder);
        var cut = RenderComponent<ShopERP.Components.Pages.Admin.HtxDistributions>();

        cut.WaitForAssertion(() => cut.Markup.Should().Contain("HTX Test B"), TimeSpan.FromSeconds(5));

        cut.Find("select.vanan-select").Change(HtxId.ToString());

        cut.WaitForAssertion(() =>
        {
            cut.Markup.Should().Contain("Run v1");
            cut.Markup.Should().Contain("Proposed");
            cut.Markup.Should().Contain("100,000,000");  // total
            cut.Markup.Should().Contain("54,000,000");   // patronage pool
            cut.Markup.Should().Contain("HTX-0001");     // member
            cut.Markup.Should().Contain("46,800,000");   // member total
            cut.Markup.Should().Contain("sàn Điều lệ");  // warning
        }, TimeSpan.FromSeconds(5));
    }

    [Fact(DisplayName = "CE-3.1-BU2: HtxDistributions render sổ thu/chi totals + entries")]
    public void HtxDistributions_Renders_Revenue_Cost_Ledger()
    {
        RegisterClients(Responder);
        var cut = RenderComponent<ShopERP.Components.Pages.Admin.HtxDistributions>();

        cut.WaitForAssertion(() => cut.Markup.Should().Contain("HTX Test B"), TimeSpan.FromSeconds(5));

        cut.Find("select.vanan-select").Change(HtxId.ToString());

        cut.WaitForAssertion(() =>
        {
            cut.Markup.Should().Contain("5,000,000");    // total revenue
            cut.Markup.Should().Contain("3,000,000");    // total cost
            cut.Markup.Should().Contain("Net 2,000,000");// net header
            cut.Markup.Should().Contain("INV-1");        // revenue ref
            cut.Markup.Should().Contain("SAAS-12");      // cost ref
        }, TimeSpan.FromSeconds(5));
    }

    [Fact(DisplayName = "CE-3.2-BU3: Approved run chưa voucher → nút Tạo phiếu chi + cột khấu trừ/thực chi")]
    public void HtxDistributions_ApprovedRun_ShowsVoucherButton_AndWithheldNet()
    {
        RegisterClients(ResponderWith(RunJson("Approved", withVoucher: false, withheld: 4_680_000m)));
        var cut = RenderComponent<ShopERP.Components.Pages.Admin.HtxDistributions>();

        cut.WaitForAssertion(() => cut.Markup.Should().Contain("HTX Test B"), TimeSpan.FromSeconds(5));
        cut.Find("select.vanan-select").Change(HtxId.ToString());

        cut.WaitForAssertion(() =>
        {
            cut.Markup.Should().Contain("Approved");
            cut.Markup.Should().Contain("−4,680,000");   // withheld
            cut.Markup.Should().Contain("42,120,000");   // net
            cut.Find("[data-testid='create-voucher']");  // throws nếu không có
        }, TimeSpan.FromSeconds(5));
    }

    [Fact(DisplayName = "CE-3.2-BU4: Paid run → badge Đã chi + số phiếu chi")]
    public void HtxDistributions_PaidRun_ShowsPaidBadge_AndVoucherNumber()
    {
        RegisterClients(ResponderWith(RunJson("Paid", withVoucher: true, withheld: 4_680_000m)));
        var cut = RenderComponent<ShopERP.Components.Pages.Admin.HtxDistributions>();

        cut.WaitForAssertion(() => cut.Markup.Should().Contain("HTX Test B"), TimeSpan.FromSeconds(5));
        cut.Find("select.vanan-select").Change(HtxId.ToString());

        cut.WaitForAssertion(() =>
        {
            cut.Markup.Should().Contain("Đã chi");
            cut.Markup.Should().Contain("PC-2026-00001");
        }, TimeSpan.FromSeconds(5));
    }

    private sealed class StubGatewayHandler(Func<HttpRequestMessage, HttpResponseMessage> responder)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(responder(request));
    }
}
