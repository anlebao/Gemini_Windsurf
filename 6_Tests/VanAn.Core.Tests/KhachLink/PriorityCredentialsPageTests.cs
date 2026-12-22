using System.Net;
using System.Text.Json;
using Bunit;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using RichardSzalay.MockHttp;
using VanAn.KhachLink.Pages;
using VanAn.KhachLink.Services;
using VanAn.KhachLink.Services.Http;
using VanAn.KhachLink.Services.PWA;
using VanAn.UI.Platform.Adapters;
using VanAn.UI.Platform.Core.Interfaces;
using VanAn.UI.Platform.Services;
using Xunit;

namespace VanAn.Core.Tests.KhachLink;

/// <summary>
/// PR5A TDD T33 — KhachLink /priority/credentials bUnit tests:
/// renders credential cards, shows consent notice before presentation creation,
/// displays raw code once in dialog, and closing dialog clears raw code with no refetch.
/// </summary>
public class PriorityCredentialsPageTests : TestContext
{
    private static readonly Guid CredId = Guid.Parse("91000000-0000-0000-0000-000000000001");
    private static readonly Guid IssuerId = Guid.Parse("91000000-0000-0000-0000-000000000002");
    private static readonly Guid TenantA = Guid.Parse("91000000-0000-0000-0000-000000000003");
    private static readonly Guid PresentationId = Guid.Parse("91000000-0000-0000-0000-000000000004");

    private readonly MockHttpMessageHandler _gateway = new();

    public PriorityCredentialsPageTests()
    {
        Services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        JSInterop.Mode = JSRuntimeMode.Loose;
        JSInterop.Setup<string?>("localStorage.getItem", "vanan_customer_token").SetResult("token-a");

        var factory = new Mock<IHttpClientFactory>();
        factory.Setup(f => f.CreateClient(It.IsAny<string>()))
            .Returns(() => new HttpClient(_gateway) { BaseAddress = new Uri("http://gateway.test") });
        Services.AddSingleton(factory.Object);
        Services.AddSingleton<ICssAdapter, BootstrapAdapter>();
        Services.AddSingleton<IThemeProvider, ThemeProvider>();
        Services.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));
        Services.AddSingleton(new PriorityCredentialsHttpService(
            factory.Object, NullLogger<PriorityCredentialsHttpService>.Instance));

        // Layout dependencies (same as PriorityHubTests)
        Services.AddSingleton(new Mock<ITenantService>().Object);
        Services.AddSingleton<VanAn.UI.Platform.Components.Realtime.VoiceCallCoordinator>();
        Services.AddSingleton(new ShopConfigHttpService(
            factory.Object, NullLogger<ShopConfigHttpService>.Instance));
        Services.AddSingleton(new KhachLinkInstanceHttpService(
            factory.Object, JSInterop.JSRuntime, NullLogger<KhachLinkInstanceHttpService>.Instance));
        Services.AddSingleton(new CommunityHttpService(
            factory.Object, NullLogger<CommunityHttpService>.Instance));
        Services.AddSingleton(sp => new PWAService(
            JSInterop.JSRuntime,
            sp.GetRequiredService<Microsoft.AspNetCore.Components.NavigationManager>(),
            NullLogger<PWAService>.Instance));
        Services.AddSingleton(new CartService(JSInterop.JSRuntime));
        Services.AddSingleton(new Mock<IPriorityElevationState>().Object);
    }

    [Fact(DisplayName = "T33: KhachLink /priority/credentials renders cards, consent notice, shows raw code once, clears on close with no refetch")]
    public async Task T33_CredentialsPage_RendersConsentAndOneTimeCode()
    {
        var getCalls = 0;
        var postCalls = 0;

        _gateway.When(HttpMethod.Get, "http://gateway.test/api/v1/credentials/my")
            .Respond(_ =>
            {
                getCalls++;
                var payload = JsonSerializer.Serialize(new
                {
                    items = new[]
                    {
                        new
                        {
                            id = CredId,
                            credentialType = "IdentityVerified",
                            status = "Active",
                            issuerId = IssuerId,
                            issuerDisplayName = "Vạn An Platform",
                            issuerTrustLevel = "Official",
                            issuedAt = new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc),
                            expiresAt = (DateTime?)null,
                            revokedAt = (DateTime?)null,
                            revokedReason = (string?)null
                        }
                    }
                });
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(payload, System.Text.Encoding.UTF8, "application/json")
                };
            });

        _gateway.When(HttpMethod.Post, "http://gateway.test/api/v1/credentials/presentations")
            .Respond(_ =>
            {
                postCalls++;
                var payload = JsonSerializer.Serialize(new
                {
                    presentationId = PresentationId,
                    rawCode = "VPC-OneTimeSecretCode123456",
                    expiresAt = DateTime.UtcNow.AddMinutes(10)
                });
                return new HttpResponseMessage(HttpStatusCode.Created)
                {
                    Content = new StringContent(payload, System.Text.Encoding.UTF8, "application/json")
                };
            });

        var cut = RenderComponent<PriorityCredentials>();

        // Credential card & consent notice rendered before any create
        cut.WaitForElement($"[data-testid='credential-card-{CredId}']", TimeSpan.FromSeconds(5));
        cut.Find("[data-testid='credential-issuer']").TextContent.Should().Contain("Vạn An Platform");
        cut.Find("[data-testid='credential-status']").TextContent.Should().Contain("Active");
        cut.Find("[data-testid='presentation-consent-notice']").TextContent.Should().Contain("CredentialSharing");
        postCalls.Should().Be(0);

        // Select credential, enter target tenant, click create
        cut.Find($"[data-testid='credential-select-{CredId}']").Change(true);
        cut.Find("[data-testid='target-tenant-input']").Change(TenantA.ToString());
        await cut.InvokeAsync(() => cut.Find("[data-testid='create-presentation-btn']").Click());

        // Raw code shown once in dialog
        cut.WaitForElement("[data-testid='presentation-code-dialog']", TimeSpan.FromSeconds(5));
        cut.Find("[data-testid='presentation-raw-code']").TextContent.Should().Contain("VPC-OneTimeSecretCode123456");
        postCalls.Should().Be(1);

        // Close dialog -> raw code cleared from DOM, no refetch
        await cut.InvokeAsync(() => cut.Find("[data-testid='close-presentation-dialog-btn']").Click());
        cut.FindAll("[data-testid='presentation-code-dialog']").Should().BeEmpty();
        cut.Markup.Should().NotContain("VPC-OneTimeSecretCode123456");
        getCalls.Should().Be(1);
    }
}
