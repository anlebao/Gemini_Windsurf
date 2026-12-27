using System.Net;
using System.Text;
using System.Text.Json;
using Bunit;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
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
/// PR5C TDD T6 — Checkout.razor renders "Phụ thu dịch vụ ưu tiên" line when
/// order.PriorityServiceFee > 0 and hides it when null or 0.
/// </summary>
public class CheckoutPriorityFeeTests : TestContext
{
    private sealed class StubTenantService : ITenantService
    {
        public Guid GetCurrentTenantId() => Guid.NewGuid();
        public void SetCurrentTenant(Guid tenantId) { }
        public TenantConfig GetTenantConfig() => new();
    }

    private sealed class CheckoutStubHandler(decimal? priorityServiceFee) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri?.AbsolutePath ?? string.Empty;
            if (request.Method == HttpMethod.Post && path.Contains("/api/public/orders/checkout", StringComparison.OrdinalIgnoreCase))
            {
                var payload = JsonSerializer.Serialize(new
                {
                    orders = new[]
                    {
                        new
                        {
                            orderId = Guid.NewGuid().ToString(),
                            tenantId = Guid.Parse("11111111-1111-1111-1111-111111111111"),
                            tenantName = "Vạn An Cafe",
                            amount = 25000m + (priorityServiceFee ?? 0m),
                            subTotal = 25000m,
                            totalVatAmount = 0m,
                            priorityServiceFee
                        }
                    },
                    successCount = 1,
                    failureCount = 0,
                    errors = Array.Empty<object>()
                });
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(payload, Encoding.UTF8, "application/json")
                });
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{}", Encoding.UTF8, "application/json")
            });
        }
    }

    private sealed class FakeHttpFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name)
            => new(handler, disposeHandler: false) { BaseAddress = new Uri("https://gw.test/") };
    }

    private sealed class StubElevationState : IPriorityElevationState
    {
        public Task<VanAn.KhachLink.Models.PriorityElevationInfo> GetStateAsync(
            Guid? tenantId = null, bool forceRefresh = false, CancellationToken ct = default)
            => Task.FromResult(new VanAn.KhachLink.Models.PriorityElevationInfo(false, 0, null));
        public void Invalidate() { }
    }

    private void RegisterServices(decimal? priorityServiceFee)
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        JSInterop.Setup<bool>("eval", "navigator.onLine").SetResult(true);
        Services.AddSingleton<ICssAdapter, BootstrapAdapter>();
        Services.AddLogging();
        Services.AddSingleton<ITenantService, StubTenantService>();
        Services.AddSingleton<IThemeProvider, ThemeProvider>();
        Services.AddSingleton<IHttpClientFactory>(new FakeHttpFactory(new CheckoutStubHandler(priorityServiceFee)));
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
        Services.AddScoped<IPriorityElevationState>(_ => new StubElevationState());
    }

    private async Task<IRenderedComponent<Checkout>> SubmitOrderAsync(decimal? priorityServiceFee)
    {
        RegisterServices(priorityServiceFee);

        var cart = Services.GetRequiredService<CartService>();
        await cart.AddItemAsync(new CartItem
        {
            Id = Guid.NewGuid(),
            ProductId = Guid.NewGuid(),
            ProductName = "Cà phê sữa",
            Description = "",
            Quantity = 1,
            UnitPrice = 25000m,
            TenantId = Guid.Parse("11111111-1111-1111-1111-111111111111"),
            TenantName = "Vạn An Cafe"
        });
        await cart.SetOrderTypeAsync("TAKEAWAY");

        var cut = RenderComponent<Checkout>();
        cut.WaitForState(() => cut.FindAll("[data-testid='checkout-btn-place-order']").Count > 0, TimeSpan.FromSeconds(5));

        cut.Find("[data-testid='checkout-input-order-name']").Input("Anh Minh");
        await cut.InvokeAsync(() => cut.Find("[data-testid='checkout-btn-place-order']").Click());

        cut.WaitForState(() => cut.Markup.Contains("Đặt hàng thành công"), TimeSpan.FromSeconds(5));
        return cut;
    }

    [Fact(DisplayName = "PR5C T6a: Checkout renders PriorityServiceFee line when > 0")]
    public async Task Checkout_PriorityServiceFeePositive_RendersFeeLine()
    {
        var cut = await SubmitOrderAsync(priorityServiceFee: 15000m);

        var feeRow = cut.Find("[data-testid='checkout-priority-service-fee']");
        feeRow.TextContent.Should().Contain("Phụ thu dịch vụ ưu tiên");
        feeRow.TextContent.Should().Contain("VNĐ");
        feeRow.TextContent.Should().Contain("15");
    }

    [Theory(DisplayName = "PR5C T6b: Checkout hides PriorityServiceFee line when null or 0")]
    [InlineData(null)]
    [InlineData(0)]
    public async Task Checkout_PriorityServiceFeeNullOrZero_HidesFeeLine(int? feeInt)
    {
        decimal? fee = feeInt.HasValue ? (decimal)feeInt.Value : null;
        var cut = await SubmitOrderAsync(priorityServiceFee: fee);

        cut.FindAll("[data-testid='checkout-priority-service-fee']").Should().BeEmpty();
    }
}
