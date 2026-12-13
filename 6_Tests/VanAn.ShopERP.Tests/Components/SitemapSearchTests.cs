using Bunit;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.DependencyInjection;
using VanAn.ShopERP.Components.Pages;
using Xunit;

namespace VanAn.ShopERP.Tests.Components;

/// <summary>
/// NAV-UX Đợt 1 P1 (2026-12-13): sitemap search — ô input render + @oninput gọi
/// JS vanAn.filterSitemap (lọc DOM phía client, không re-render).
/// </summary>
public class SitemapSearchTests : ComponentTestBase
{
    public SitemapSearchTests()
    {
        // bUnit PlaceholderAuthorizationService → đăng ký authorization thật
        // (pattern ParkingCameraSitemapTests — phải trước khi resolve service).
        Services.AddAuthorizationCore();
        Services.AddSingleton<IAuthorizationService, DefaultAuthorizationService>();
    }

    private Bunit.IRenderedComponent<CascadingAuthenticationState> RenderSitemap(params string[] roles)
    {
        var auth = (TestAuthenticationStateProvider)Services.GetRequiredService<AuthenticationStateProvider>();
        auth.SetRoles(roles);
        return RenderComponent<CascadingAuthenticationState>(
            p => p.AddChildContent<Sitemap>());
    }

    [Fact]
    public void Sitemap_RendersSearchInput_AndNoResultsHidden()
    {
        var cut = RenderSitemap("Owner");

        var input = cut.Find("[data-testid='sitemap-search']");
        Assert.NotNull(input);

        var noResults = cut.Find("[data-testid='sitemap-no-results']");
        Assert.True(noResults.HasAttribute("hidden"));
    }

    [Fact]
    public void Sitemap_SearchInput_InvokesJsFilter_WithQuery()
    {
        var cut = RenderSitemap("Owner");

        cut.Find("[data-testid='sitemap-search']").Input("phiếu");

        var invocations = JSInterop.VerifyInvoke("vanAn.filterSitemap", 1);
        Assert.Single(invocations[0].Arguments);
        Assert.Equal("phiếu", invocations[0].Arguments[0]);
    }

    // NAV-UX fix (2026-12-13): SystemAdmin chưa impersonate KHÔNG thấy link tenant-level
    // (Màn hình bếp, POS, đơn hàng, HDĐT, tài chính, BCTC...) — chỉ section SystemAdmin.
    [Fact]
    public void Sitemap_SystemAdmin_DoesNotSeeTenantLinks()
    {
        var cut = RenderSitemap("SystemAdmin");

        Assert.Empty(cut.FindAll("[data-testid='link-kitchen-display']"));
        Assert.Empty(cut.FindAll("[data-testid='link-pos']"));
        Assert.Empty(cut.FindAll("[data-testid='link-orders-list']"));
        Assert.Empty(cut.FindAll("[data-testid='link-einvoice-dashboard']"));
        Assert.Empty(cut.FindAll("[data-testid='link-financial-dashboard']"));
        // Platform section vẫn render
        Assert.NotEmpty(cut.FindAll("[data-testid='card-admin']"));
    }

    [Fact]
    public void Sitemap_Owner_SeesKitchenLink()
    {
        var cut = RenderSitemap("Owner");

        Assert.NotEmpty(cut.FindAll("[data-testid='link-kitchen-display']"));
    }
}
