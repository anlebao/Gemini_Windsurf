using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Configuration;
using Microsoft.JSInterop;
using Moq;
using Moq.Protected;
using System.Net;
using VanAn.KhachLink.Components.Takeaway;
using VanAn.KhachLink.Models;
using VanAn.KhachLink.Services;
using VanAn.KhachLink.Services.Http;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Aggregates.TenantAggregate;
using VanAn.UI.Platform.Adapters;
using VanAn.UI.Platform.Core.Interfaces;
using VanAn.UI.Platform.Services;

namespace VanAn.ShopERP.Tests.Components.Takeaway;

/// <summary>
/// W1 TDD — render TakeawayStoreLayout qua bUnit để bắt lỗi runtime (exception render)
/// mà build không thấy. Param đầy đủ theo Store.razor call site.
/// </summary>
public class TakeawayStoreLayoutRenderTests : TestContext
{
    public TakeawayStoreLayoutRenderTests()
    {
        Services.AddSingleton<IJSRuntime>(JSInterop.JSRuntime);
        Services.AddSingleton(new CartService(JSInterop.JSRuntime));
        Services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        Services.AddSingleton<IThemeProvider, ThemeProvider>();
        Services.AddSingleton<ICssAdapter, BootstrapAdapter>();

        // Layout inject IHttpClientFactory (reorder + preferences fetch) — stub trả {} cho mọi call
        var handler = new Mock<HttpMessageHandler>();
        handler.Protected()
            .Setup<Task<HttpResponseMessage>>("SendAsync", ItExpr.IsAny<HttpRequestMessage>(), ItExpr.IsAny<CancellationToken>())
            .ReturnsAsync(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{}", System.Text.Encoding.UTF8, "application/json") });
        var factory = new Mock<IHttpClientFactory>();
        factory.Setup(f => f.CreateClient(It.IsAny<string>())).Returns(new HttpClient(handler.Object) { BaseAddress = new Uri("https://test.local/") });
        Services.AddSingleton(factory.Object);
        Services.AddSingleton(sp => new StoreLegalHttpService(
            sp.GetRequiredService<IHttpClientFactory>(),
            Microsoft.Extensions.Logging.Abstractions.NullLogger<StoreLegalHttpService>.Instance));
    }

    private static ShopDto MakeStore() => new()
    {
        Id = Guid.NewGuid(),
        Name = "Vạn An Cafe",
        Slug = "van-an-cafe",
        IsActive = true,
        StorefrontVertical = StorefrontVertical.Fnb,
    };

    [Fact(DisplayName = "W1-1: TakeawayStoreLayout render không throw với param chuẩn (products rỗng → skeleton)")]
    public void Takeaway_Renders_With_Empty_Products()
    {
        var cut = RenderComponent<TakeawayStoreLayout>(p => p
            .Add(x => x.Store, MakeStore())
            .Add(x => x.Labels, StorefrontLabelPresets.For(StorefrontVertical.Fnb))
            .Add(x => x.Features, new TenantFeatureSettingsDto { Takeaway_Mode_Enabled = true, QR_TableNumber_Enabled = true, Campaign_Section_Enabled = false, GoogleMap_Section_Enabled = false, SocialHub_Section_Enabled = false, AIChat_Enabled = false })
            .Add(x => x.Products, new List<ProductDto>())
            .Add(x => x.Campaigns, new List<SocialCampaign>())
            .Add(x => x.BookingEntry, new BookingEntryDto { Enabled = true, BookingLink = "/booking" })
            .Add(x => x.BookingOfferings, new List<BookingOfferingDto>())
            .Add(x => x.ChatIdentity, Guid.NewGuid())
            .Add(x => x.AddToCart, EventCallback.Factory.Create<ProductDto>(this, _ => { }))
            .Add(x => x.AskAi, EventCallback.Factory.Create<string>(this, _ => { }))
            .Add(x => x.OpenHumanChat, EventCallback.Factory.Create(this, () => { }))
            .Add(x => x.EntryMode, null)
            .Add(x => x.EntryTable, null));

        cut.Markup.Should().Contain("takeaway-header");
        cut.Markup.Should().Contain("takeaway-skeleton-row");
    }

    [Fact(DisplayName = "W1-2: render menu có category → catbar + row")]
    public void Takeaway_Renders_With_Categories()
    {
        var products = new List<ProductDto>
        {
            new() { ProductId = Guid.NewGuid(), Name = "Cà phê sữa", Price = 25000m, Category = "Cà phê", IsActive = true },
            new() { ProductId = Guid.NewGuid(), Name = "Trà đào", Price = 30000m, Category = "Trà", IsActive = true },
            new() { ProductId = Guid.NewGuid(), Name = "Món chưa gán", Price = 15000m, IsActive = true },
        };

        var cut = RenderComponent<TakeawayStoreLayout>(p => p
            .Add(x => x.Store, MakeStore())
            .Add(x => x.Labels, StorefrontLabelPresets.For(StorefrontVertical.Fnb))
            .Add(x => x.Features, new TenantFeatureSettingsDto { Takeaway_Mode_Enabled = true, QR_TableNumber_Enabled = true, Campaign_Section_Enabled = false, GoogleMap_Section_Enabled = false, SocialHub_Section_Enabled = false, AIChat_Enabled = false })
            .Add(x => x.Products, products));

        cut.Markup.Should().Contain("takeaway-catbar");
        cut.Markup.Should().Contain("takeaway-menu-row");
        cut.Markup.Should().Contain("Khác"); // món chưa gán category
    }

    [Fact(DisplayName = "W1-1: render đầy đủ sections như prod (booking + campaign + map + social)")]
    public void Takeaway_Renders_Full_Sections()
    {
        var products = new List<ProductDto>
        {
            new() { ProductId = Guid.NewGuid(), Name = "Cà phê sữa", Price = 25000m, Category = "Cà phê", IsActive = true },
        };
        var campaigns = new List<SocialCampaign>(); // ctor protected — dùng empty (render không throw)

        var cut = RenderComponent<TakeawayStoreLayout>(p => p
            .Add(x => x.Store, MakeStore())
            .Add(x => x.Labels, StorefrontLabelPresets.For(StorefrontVertical.Fnb))
            .Add(x => x.Features, new TenantFeatureSettingsDto
            {
                Takeaway_Mode_Enabled = true,
                QR_TableNumber_Enabled = true,
                Campaign_Section_Enabled = true,
                GoogleMap_Section_Enabled = true,
                SocialHub_Section_Enabled = true,
            })
            .Add(x => x.Products, products)
            .Add(x => x.Campaigns, campaigns)
            .Add(x => x.CampaignLoading, false)
            .Add(x => x.BookingEntry, new BookingEntryDto { Enabled = true, BookingLink = "/booking" })
            .Add(x => x.BookingOfferings, new List<BookingOfferingDto>
            {
                new() { DisplayName = "Gội đầu", DurationMinutes = 30, Price = 100000m },
            })
            .Add(x => x.ChatIdentity, Guid.NewGuid()));

        cut.Markup.Should().Contain("takeaway-header");
        cut.Markup.Should().Contain("takeaway-booking-card");
        cut.Markup.Should().Contain("takeaway-chat-cta");
        cut.Markup.Should().Contain("takeaway-empty"); // campaign empty state
    }

    [Fact(DisplayName = "RV bug 2026-12-04: bấm [+] thêm món → cart.OrderType stamp theo mode hiển thị — checkout nhận fast-mode")]
    public void QuickAdd_Stamps_OrderType_Onto_Cart()
    {
        var cart = Services.GetRequiredService<CartService>();
        var products = new List<ProductDto>
        {
            new() { ProductId = Guid.NewGuid(), Name = "Cà phê sữa", Price = 25000m, IsActive = true },
        };

        var cut = RenderComponent<TakeawayStoreLayout>(p => p
            .Add(x => x.Store, MakeStore())
            .Add(x => x.Labels, StorefrontLabelPresets.For(StorefrontVertical.Fnb))
            .Add(x => x.Features, new TenantFeatureSettingsDto { Takeaway_Mode_Enabled = true, QR_TableNumber_Enabled = true, Campaign_Section_Enabled = false, GoogleMap_Section_Enabled = false, SocialHub_Section_Enabled = false, AIChat_Enabled = false })
            .Add(x => x.Products, products)
            .Add(x => x.AddToCart, EventCallback.Factory.Create<ProductDto>(this, prod => cart.AddItemAsync(prod, 1))));

        cut.Find("[data-testid='takeaway-add-btn']").Click();

        cut.WaitForAssertion(() => cart.GetCartState().OrderType.Should().Be("TAKEAWAY",
            "quick-add phải stamp mode đang hiển thị vào cart — checkout đọc OrderType để quyết fast-mode"),
            TimeSpan.FromSeconds(5));
    }

    [Fact(DisplayName = "W1-1: deep-link QR bàn → khóa Tại bàn + Bàn 5")]
    public void Takeaway_Locks_Dinein_On_Entry()
    {
        var cut = RenderComponent<TakeawayStoreLayout>(p => p
            .Add(x => x.Store, MakeStore())
            .Add(x => x.Labels, StorefrontLabelPresets.For(StorefrontVertical.Fnb))
            .Add(x => x.Features, new TenantFeatureSettingsDto { Takeaway_Mode_Enabled = true, QR_TableNumber_Enabled = true, Campaign_Section_Enabled = false, GoogleMap_Section_Enabled = false, SocialHub_Section_Enabled = false, AIChat_Enabled = false })
            .Add(x => x.Products, new List<ProductDto>())
            .Add(x => x.EntryMode, "dinein")
            .Add(x => x.EntryTable, "5"));

        cut.Markup.Should().Contain("takeaway-mode-locked");
        cut.Markup.Should().Contain("Bàn");
        cut.Markup.Should().Contain("5");
        cut.Markup.Should().NotContain("takeaway-mode-tab"); // không cho chuyển mode
    }
}