using System.Net;
using System.Text;
using Bunit;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using VanAn.KhachLink.Components.Layout;
using VanAn.KhachLink.Models;
using VanAn.KhachLink.Services;
using VanAn.KhachLink.Services.Http;
using VanAn.UI.Platform.Adapters;
using VanAn.UI.Platform.Core.Interfaces;
using Xunit;

namespace VanAn.Core.Tests.KhachLink;

/// <summary>
/// PR5C TDD T1 — KhachLink NavMenu visibility for /priority/credentials ("Chứng nhận của tôi"):
/// visible when _priorityEligible is true, hidden when false (mass-market SRS §8.5).
/// </summary>
public class PriorityNavMenuTests : TestContext
{
    private sealed class StubHttpHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{}", Encoding.UTF8, "application/json")
            });
    }

    private sealed class StubElevationState(bool eligible) : IPriorityElevationState
    {
        public Task<PriorityElevationInfo> GetStateAsync(Guid? tenantId = null, bool forceRefresh = false, CancellationToken ct = default)
        {
            var exp = eligible
                ? new PriorityExperienceModel
                {
                    IsPriority = true,
                    Elevation = "PriorityPremium",
                    Capabilities = new PriorityCapabilitiesModel { CanUsePriorityHub = true }
                }
                : new PriorityExperienceModel
                {
                    IsPriority = false,
                    Elevation = "None",
                    Capabilities = new PriorityCapabilitiesModel { CanUsePriorityHub = false }
                };
            return Task.FromResult(new PriorityElevationInfo(true, 200, exp));
        }

        public void Invalidate() { }
    }

    private void RegisterServices(bool priorityEligible)
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddSingleton<ICssAdapter, BootstrapAdapter>();
        Services.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));

        var httpFactory = new Mock<IHttpClientFactory>();
        httpFactory.Setup(f => f.CreateClient(It.IsAny<string>()))
            .Returns(() => new HttpClient(new StubHttpHandler()) { BaseAddress = new Uri("https://gw.test/") });
        Services.AddSingleton(httpFactory.Object);

        Services.AddScoped<CommunityHttpService>();
        Services.AddScoped<LoyaltyModeHttpService>();
        Services.AddScoped<IPriorityElevationState>(_ => new StubElevationState(priorityEligible));
    }

    [Fact(DisplayName = "PR5C T1a: NavMenu shows /priority/credentials when priority eligible")]
    public void NavMenu_PriorityEligible_ShowsCredentialsLink()
    {
        RegisterServices(priorityEligible: true);

        var cut = RenderComponent<NavMenu>(p => p.Add(c => c.Variant, "sidebar"));

        cut.WaitForAssertion(() =>
        {
            var link = cut.Find("[data-testid='nav-priority-credentials']");
            link.GetAttribute("href").Should().Be("/priority/credentials");
            link.TextContent.Should().Contain("Chứng nhận của tôi");
        }, TimeSpan.FromSeconds(5));
    }

    [Fact(DisplayName = "PR5C T1b: NavMenu hides /priority/credentials when not priority eligible")]
    public void NavMenu_NotPriorityEligible_HidesCredentialsLink()
    {
        RegisterServices(priorityEligible: false);

        var cut = RenderComponent<NavMenu>(p => p.Add(c => c.Variant, "sidebar"));

        cut.FindAll("[data-testid='nav-priority-credentials']").Should().BeEmpty();
        cut.FindAll("[data-testid='nav-priority']").Should().BeEmpty();
    }
}
