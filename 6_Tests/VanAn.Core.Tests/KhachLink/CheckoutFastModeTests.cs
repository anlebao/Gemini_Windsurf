using System.Net;
using Bunit;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using VanAn.KhachLink.Pages;
using VanAn.KhachLink.Services;
using VanAn.KhachLink.Services.Http;
using VanAn.KhachLink.Services.PWA;
using VanAn.Shared.Domain;
using VanAn.UI.Platform.Adapters;
using VanAn.UI.Platform.Core.Interfaces;
using VanAn.UI.Platform.Services;
using Xunit;

namespace VanAn.Core.Tests.KhachLink;

/// <summary>
/// CAFE TAKE-AWAY fast-mode checkout (2026-12-01): giỏ TAKEAWAY từ /order storefront →
/// checkout rút gọn — khóa hình thức, mặc định trả tại quầy, ẩn họ tên/SĐT.
/// 1 flow duy nhất — classic cart (DINEIN/DELIVERY) phải render y hệt trước (no regression).
/// </summary>
public class CheckoutFastModeTests : TestContext
{
    private sealed class StubTenantService : ITenantService
    {
        public Guid GetCurrentTenantId() => Guid.NewGuid();
        public void SetCurrentTenant(Guid tenantId) { }
        public TenantConfig GetTenantConfig() => new();
    }

    private sealed class StubHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{}", System.Text.Encoding.UTF8, "application/json")
            });
    }

    private sealed class FakeHttpFactory(StubHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name)
            => new(handler, disposeHandler: false) { BaseAddress = new Uri("https://gw.test/") };
    }

    public CheckoutFastModeTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddSingleton<ICssAdapter, BootstrapAdapter>();
        Services.AddLogging();
        Services.AddSingleton<ITenantService, StubTenantService>();
        Services.AddSingleton<IThemeProvider, ThemeProvider>();
        Services.AddSingleton<IHttpClientFactory>(new FakeHttpFactory(new StubHandler()));
        Services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        Services.AddScoped<CartService>();
        Services.AddScoped<CheckoutFlowState>();
        Services.AddScoped<LastInteractionService>();
        Services.AddScoped<PWAService>();
        Services.AddScoped<ShopConfigHttpService>();
        Services.AddScoped<ShopFeatureSettingsHttpService>();
        Services.AddScoped<StoreLegalHttpService>();
        Services.AddScoped<KhachLinkInstanceHttpService>();
        Services.AddScoped<CommunityHttpService>();
        Services.AddScoped<SocialAuthHttpService>();
        // PR2C: Checkout renders PriorityCheckoutBadge — stub state → badge hidden (no regression).
        Services.AddScoped<IPriorityElevationState>(_ => new StubElevationState());
    }

    private sealed class StubElevationState : IPriorityElevationState
    {
        public Task<VanAn.KhachLink.Models.PriorityElevationInfo> GetStateAsync(
            Guid? tenantId = null, bool forceRefresh = false, CancellationToken ct = default)
            => Task.FromResult(new VanAn.KhachLink.Models.PriorityElevationInfo(false, 0, null));
        public void Invalidate() { }
    }

    private async Task SeedCartAsync(string orderType)
    {
        var cart = Services.GetRequiredService<CartService>();
        await cart.AddItemAsync(new CartItem
        {
            Id = Guid.NewGuid(),
            ProductId = Guid.NewGuid(),
            ProductName = "Cà phê sữa",
            Description = "",
            Quantity = 1,
            UnitPrice = 25000m,
            TenantId = Guid.NewGuid(),
            TenantName = "Vạn An Cafe",
        });
        await cart.SetOrderTypeAsync(orderType);
    }

    [Fact(DisplayName = "Fast mode: giỏ TAKEAWAY → khóa hình thức + trả tại quầy + ẩn họ tên/SĐT")]
    public async Task Takeaway_Cart_Renders_Fast_Mode()
    {
        await SeedCartAsync("TAKEAWAY");
        var cut = RenderComponent<Checkout>();
        cut.WaitForState(() => cut.Markup.Contains("pickup-slot-selector"), TimeSpan.FromSeconds(5));

        cut.Markup.Should().Contain("order-type-locked-takeaway", "giỏ từ /order → hình thức khóa");
        cut.Markup.Should().NotContain("order-type-selector", "radio 3 hình thức ẩn ở fast mode");
        cut.Markup.Should().Contain("pickup-slot-selector", "slot lấy đơn vẫn hiện");
        cut.Markup.Should().Contain("checkout-input-order-name", "tên gọi đơn vẫn hiện");
        cut.Markup.Should().NotContain("checkout-input-name", "họ tên ẩn — tên gọi đơn đủ");
        cut.Markup.Should().NotContain("checkout-input-phone", "SĐT ẩn — không bắt buộc cho takeaway");
        cut.Markup.Should().Contain("Trả tại quầy", "label tiền mặt đổi theo ngữ cảnh quầy");
    }

    [Fact(DisplayName = "Fast mode: chọn chuyển khoản → họ tên/SĐT hiện lại (đối soát bắt buộc)")]
    public async Task Fast_Mode_Transfer_Shows_Contact_Fields()
    {
        await SeedCartAsync("TAKEAWAY");
        var cut = RenderComponent<Checkout>();
        cut.WaitForState(() => cut.Markup.Contains("payment-option-transfer"), TimeSpan.FromSeconds(5));

        cut.Markup.Should().NotContain("checkout-input-name");
        cut.Find("#payment-transfer").Change("transfer");

        cut.Markup.Should().Contain("checkout-input-name", "transfer cần tên để đối soát");
        cut.Markup.Should().Contain("checkout-input-phone", "transfer cần SĐT để đối soát");
    }

    [Fact(DisplayName = "Fast mode: escape hatch 'Đổi hình thức' → selector 3 hình thức quay lại")]
    public async Task Fast_Mode_Unlock_Restores_Selector()
    {
        await SeedCartAsync("TAKEAWAY");
        var cut = RenderComponent<Checkout>();
        cut.WaitForState(() => cut.Markup.Contains("order-type-locked-takeaway"), TimeSpan.FromSeconds(5));

        cut.Find("[data-testid='order-type-unlock']").Click();

        cut.Markup.Should().Contain("order-type-selector");
        cut.Markup.Should().Contain("order-type-dinein");
        cut.Markup.Should().Contain("order-type-delivery");
    }

    [Fact(DisplayName = "Regression: giỏ DINEIN (classic) → selector + họ tên/SĐT + payment mặc định transfer — y hệt trước")]
    public async Task Classic_Cart_Unchanged()
    {
        await SeedCartAsync("DINEIN");
        var cut = RenderComponent<Checkout>();
        cut.WaitForState(() => cut.Markup.Contains("order-type-selector"), TimeSpan.FromSeconds(5));

        cut.Markup.Should().NotContain("order-type-locked-takeaway");
        cut.Markup.Should().Contain("checkout-input-name", "classic vẫn hỏi họ tên");
        cut.Markup.Should().Contain("checkout-input-phone", "classic vẫn hỏi SĐT");
        cut.Find("#payment-transfer").HasAttribute("checked").Should().BeTrue("default vẫn là chuyển khoản");
        cut.Markup.Should().NotContain("Trả tại quầy");
    }

    // ── Pure-logic unit tests (internal static trên Checkout) ──

    [Fact(DisplayName = "BuildCustomerNotes: TAKEAWAY thêm [Tên đơn] + [Hẹn lấy] vào note")]
    public void Notes_Takeaway_Adds_Slot_And_Name()
    {
        var cart = new CartState { OrderType = "TAKEAWAY", OrderNote = "Ít đá" };
        var note = Checkout.BuildCustomerNotes(cart, "15 phút", "Anh Bảo");
        note.Should().Contain("Ít đá");
        note.Should().Contain("[Tên đơn: Anh Bảo]");
        note.Should().Contain("[Hẹn lấy: 15 phút]");
    }

    [Fact(DisplayName = "VS1 BuildCustomerNotes: DINEIN KHÔNG ghép [Bàn số] — slot đi qua Order.SlotCode first-class")]
    public void Notes_Dinein_Adds_Table_Only()
    {
        var cart = new CartState { OrderType = "DINEIN", TableNumber = "5" };
        var note = Checkout.BuildCustomerNotes(cart);
        note.Should().NotContain("[Bàn số", "VS1: số bàn chuyển sang Order.SlotCode — không dual-write vào notes");
        note.Should().NotContain("[Tên đơn");
        note.Should().NotContain("[Hẹn lấy");
    }

    [Fact(DisplayName = "EffectiveCustomerName: fast mode + tên trống → fallback tên gọi đơn; có họ tên → họ tên thắng")]
    public void Effective_Name_Fallback()
    {
        Checkout.EffectiveCustomerName("", "Anh Bảo", fastTakeaway: true).Should().Be("Anh Bảo");
        Checkout.EffectiveCustomerName(null, "Anh Bảo", fastTakeaway: true).Should().Be("Anh Bảo");
        Checkout.EffectiveCustomerName("Chị Lan", "Anh Bảo", fastTakeaway: true).Should().Be("Chị Lan");
        Checkout.EffectiveCustomerName("", "Anh Bảo", fastTakeaway: false).Should().Be("", "classic không fallback — hành vi cũ");
    }
}
