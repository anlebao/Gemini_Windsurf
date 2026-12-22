using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using VanAn.Shared.Services;
using VanAn.ShopERP.Components.Pages;
using Xunit;

namespace VanAn.ShopERP.Tests.Components;

/// <summary>
/// PR5C TDD T2 — ShopERP Sitemap visibility for Priority + Admin surfaces:
/// - /partner/credentials/verify visible to Staff/Owner only when Priority_Enabled is ON
/// - /admin/partner-networks, /admin/credential-issuers, /admin/privacy-requests visible to SystemAdmin only
/// </summary>
public class SitemapPriorityVisibilityTests : ComponentTestBase
{
    public SitemapPriorityVisibilityTests()
    {
        Services.AddAuthorizationCore();
        Services.AddSingleton<IAuthorizationService, DefaultAuthorizationService>();
    }

    private IRenderedComponent<CascadingAuthenticationState> RenderSitemap(bool priorityEnabled, params string[] roles)
    {
        var mockFeatures = new Mock<IShopFeatureSettingsService>();
        mockFeatures.Setup(f => f.IsEnabledAsync(It.IsAny<Guid>(), "Priority_Enabled", It.IsAny<CancellationToken>()))
            .ReturnsAsync(priorityEnabled);
        Services.AddSingleton(mockFeatures.Object);

        var auth = (TestAuthenticationStateProvider)Services.GetRequiredService<AuthenticationStateProvider>();
        auth.SetRoles(roles);

        return RenderComponent<CascadingAuthenticationState>(p => p.AddChildContent<Sitemap>());
    }

    [Fact(DisplayName = "PR5C T2a: Staff with Priority_Enabled sees /partner/credentials/verify and NOT SystemAdmin links")]
    public void Sitemap_Staff_PriorityEnabled_SeesVerifyLink_NotAdminLinks()
    {
        var cut = RenderSitemap(priorityEnabled: true, "Staff");

        cut.WaitForAssertion(() =>
        {
            var verifyLink = cut.Find("[data-testid='link-partner-credentials-verify']");
            verifyLink.GetAttribute("href").Should().Be("/partner/credentials/verify");
            verifyLink.TextContent.Should().Contain("Xác minh chứng nhận");
        }, TimeSpan.FromSeconds(5));

        cut.FindAll("[data-testid='link-admin-partner-networks']").Should().BeEmpty();
        cut.FindAll("[data-testid='link-admin-credential-issuers']").Should().BeEmpty();
        cut.FindAll("[data-testid='link-admin-privacy-requests']").Should().BeEmpty();
    }

    [Fact(DisplayName = "PR5C T2b: Owner with Priority_Enabled OFF does NOT see /partner/credentials/verify")]
    public void Sitemap_Owner_PriorityDisabled_HidesVerifyLink()
    {
        var cut = RenderSitemap(priorityEnabled: false, "Owner");

        cut.FindAll("[data-testid='link-partner-credentials-verify']").Should().BeEmpty();
        cut.FindAll("[data-testid='link-admin-partner-networks']").Should().BeEmpty();
    }

    [Fact(DisplayName = "PR5C T2c: SystemAdmin sees partner-networks, credential-issuers, privacy-requests and NOT tenant verify link")]
    public void Sitemap_SystemAdmin_SeesAdminPriorityLinks()
    {
        var cut = RenderSitemap(priorityEnabled: true, "SystemAdmin");

        cut.WaitForAssertion(() =>
        {
            cut.Find("[data-testid='link-admin-partner-networks']")
                .GetAttribute("href").Should().Be("/admin/partner-networks");
            cut.Find("[data-testid='link-admin-credential-issuers']")
                .GetAttribute("href").Should().Be("/admin/credential-issuers");
            cut.Find("[data-testid='link-admin-privacy-requests']")
                .GetAttribute("href").Should().Be("/admin/privacy-requests");
        }, TimeSpan.FromSeconds(5));

        cut.FindAll("[data-testid='link-partner-credentials-verify']").Should().BeEmpty();
    }
}
