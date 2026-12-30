using System.Net;
using Bunit;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using VanAn.KhachLink.Components;
using VanAn.KhachLink.Services.Http;
using VanAn.UI.Platform.Adapters;
using VanAn.UI.Platform.Core.Interfaces;
using VanAn.UI.Platform.Services;
using Xunit;

namespace VanAn.Core.Tests.KhachLink;

/// <summary>
/// VIP-days: bUnit cho PriorityWalletCard — lot label hiện "còn N ngày
/// (hết hạn dd/MM/yyyy)"; hết hạn hôm nay; không hết hạn.
/// </summary>
public class PriorityWalletCardTests : TestContext
{
    /// <summary>Stub gateway: chỉ cần /membership/wallet (card không gọi /plans).
    /// expiresAt configurable per-test; null → lot "không hết hạn".</summary>
    private sealed class StubWalletHandler(DateTime? expiresAt) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri?.AbsolutePath ?? "";
            if (path.Contains("/membership/wallet"))
            {
                var expiresJson = expiresAt.HasValue
                    ? $"\"{expiresAt.Value.ToUniversalTime():yyyy-MM-dd'T'HH:mm:ss'Z'}\""
                    : "null";
                var walletJson = $$"""
                    {"hasAccount":true,"balanceVnd":50000,
                     "lots":[{"lotId":"{{Guid.NewGuid()}}","planCode":"vip-week","remainingVnd":50000,
                              "purchasedAt":"{{DateTime.UtcNow.AddDays(-3):yyyy-MM-dd'T'HH:mm:ss'Z'}}",
                              "expiresAt":{{expiresJson}}}],
                     "scopedBalance":null}
                    """;
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(walletJson, System.Text.Encoding.UTF8, "application/json")
                });
            }
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }
    }

    private void RegisterServices(DateTime? expiresAt)
    {
        var httpFactory = new Mock<IHttpClientFactory>();
        httpFactory.Setup(f => f.CreateClient(It.IsAny<string>()))
            .Returns(new HttpClient(new StubWalletHandler(expiresAt)) { BaseAddress = new Uri("http://localhost") });
        Services.AddSingleton(httpFactory.Object);
        Services.AddSingleton(new PriorityMembershipHttpService(
            httpFactory.Object, NullLogger<PriorityMembershipHttpService>.Instance));
        Services.AddSingleton<ICssAdapter, BootstrapAdapter>();
        Services.AddSingleton<IThemeProvider, ThemeProvider>();
        JSInterop.Mode = JSRuntimeMode.Loose;
    }

    [Fact(DisplayName = "VIP-days d: lot hết hạn tương lai → 'còn N ngày (hết hạn dd/MM/yyyy)'")]
    public void Lot_Future_Expiry_Shows_Days_Left()
    {
        var expires = DateTime.UtcNow.AddDays(10);
        RegisterServices(expires);

        var cut = RenderComponent<PriorityWalletCard>(p => p.Add(x => x.CustomerToken, "tok"));

        cut.WaitForAssertion(() =>
            cut.Find("[data-testid='wallet-card']").Should().NotBeNull());
        var expected = Math.Max(0, (expires.ToLocalTime().Date - DateTime.Today).Days);
        var lot = cut.Find("[data-testid^='wallet-lot-']").TextContent;
        lot.Should().Contain($"còn {expected} ngày");
        lot.Should().Contain($"hết hạn {expires.ToLocalTime():dd/MM/yyyy}");
    }

    [Fact(DisplayName = "VIP-days d2: lot hết hạn hôm nay → 'hết hạn hôm nay', không 'còn 0 ngày'")]
    public void Lot_Expiry_Today_Shows_Het_Han_Hom_Nay()
    {
        RegisterServices(DateTime.UtcNow); // cùng ngày local → DaysLeft = 0

        var cut = RenderComponent<PriorityWalletCard>(p => p.Add(x => x.CustomerToken, "tok"));

        cut.WaitForAssertion(() =>
            cut.Find("[data-testid='wallet-card']").Should().NotBeNull());
        var lot = cut.Find("[data-testid^='wallet-lot-']").TextContent;
        lot.Should().Contain("hết hạn hôm nay");
        lot.Should().NotContain("còn 0 ngày");
    }

    [Fact(DisplayName = "VIP-days d3: lot không hết hạn → label giữ nguyên (zero regression)")]
    public void Lot_No_Expiry_Unchanged()
    {
        RegisterServices(null);

        var cut = RenderComponent<PriorityWalletCard>(p => p.Add(x => x.CustomerToken, "tok"));

        cut.WaitForAssertion(() =>
            cut.Find("[data-testid='wallet-card']").Should().NotBeNull());
        var lot = cut.Find("[data-testid^='wallet-lot-']").TextContent;
        lot.Should().Contain("không hết hạn");
        lot.Should().NotContain("còn");
    }
}
