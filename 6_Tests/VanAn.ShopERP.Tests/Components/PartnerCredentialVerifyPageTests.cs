using Bunit;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using VanAn.ShopERP.Components.Pages;
using VanAn.ShopERP.Modules.Priority;
using Xunit;

namespace VanAn.ShopERP.Tests.Components;

/// <summary>
/// PR5A TDD T34 — ShopERP /partner/credentials/verify bUnit tests:
/// minimum-disclosure display (no PII/vault identifiers) + generic invalid-code message.
/// </summary>
public class PartnerCredentialVerifyPageTests : ComponentTestBase
{
    private readonly Mock<IPartnerCredentialVerifyService> _verify = new();

    public PartnerCredentialVerifyPageTests()
    {
        Services.AddSingleton(_verify.Object);
    }

    [Fact(DisplayName = "T34a: Valid presentation renders minimum-disclosure credential summary with zero PII/vault fields")]
    public async Task T34a_ValidPresentation_RendersMinimumDisclosureOnly()
    {
        _verify.Setup(v => v.VerifyPresentationAsync("VPC-ValidCode123", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PartnerCredentialVerifyResult(
                Valid: true,
                AllValid: true,
                RequestedCredentialCount: 1,
                ValidCredentialCount: 1,
                Credentials:
                [
                    new PartnerCredentialSummaryView(
                        CredentialType: "IdentityVerified",
                        Status: "Active",
                        IssuerDisplayName: "Vạn An Platform",
                        IssuerTrustLevel: "Official",
                        IssuedAt: new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc),
                        ExpiresAt: null)
                ]));

        var cut = RenderComponent<PartnerCredentialVerify>();
        cut.Find("[data-testid='partner-verify-input']").Change("VPC-ValidCode123");
        await cut.InvokeAsync(() => cut.Find("[data-testid='partner-verify-submit']").Click());

        cut.WaitForElement("[data-testid='partner-verify-success']", TimeSpan.FromSeconds(5));
        cut.Find("[data-testid='verified-credential-type']").TextContent.Should().Contain("IdentityVerified");
        cut.Find("[data-testid='verified-credential-issuer']").TextContent.Should().Contain("Vạn An Platform");
        cut.Find("[data-testid='verified-credential-issuer']").TextContent.Should().Contain("Official");
        cut.Find("[data-testid='verified-credential-status']").TextContent.Should().Contain("Active");

        cut.Markup.Should().NotContain("r2Key");
        cut.Markup.Should().NotContain("fileUrl");
        cut.Markup.Should().NotContain("sha256");
        cut.Markup.Should().NotContain("customerId");
    }

    [Fact(DisplayName = "T34b: Invalid/expired/consumed/wrong-tenant presentation renders generic invalid-code message")]
    public async Task T34b_InvalidPresentation_RendersGenericError()
    {
        _verify.Setup(v => v.VerifyPresentationAsync("VPC-BadCode", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PartnerCredentialVerifyResult(
                Valid: false,
                AllValid: false,
                RequestedCredentialCount: 0,
                ValidCredentialCount: 0,
                Credentials: [],
                ErrorCode: "presentation_invalid"));

        var cut = RenderComponent<PartnerCredentialVerify>();
        cut.Find("[data-testid='partner-verify-input']").Change("VPC-BadCode");
        await cut.InvokeAsync(() => cut.Find("[data-testid='partner-verify-submit']").Click());

        cut.WaitForElement("[data-testid='partner-verify-error']", TimeSpan.FromSeconds(5));
        var msg = cut.Find("[data-testid='partner-verify-error']").TextContent;
        msg.Should().Contain("không hợp lệ hoặc đã hết hạn");
        msg.Should().NotContain("tenant");
        msg.Should().NotContain("consumed");
    }
}
