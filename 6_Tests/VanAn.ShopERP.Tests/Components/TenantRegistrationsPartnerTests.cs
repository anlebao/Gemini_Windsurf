using Bunit;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using VanAn.ShopERP.Components.Pages.Admin;
using VanAn.ShopERP.Services;
using Xunit;

namespace VanAn.ShopERP.Tests.Components;

/// <summary>
/// PR5B TDD T31 — bUnit tests for TenantRegistrations.razor:
/// partner badges (PartnerType/Region/DesiredNetwork), HTX completion requires charter/terms, and warnings render via VanAAlert.
/// </summary>
public class TenantRegistrationsPartnerTests : ComponentTestBase
{
    private readonly Mock<ITenantRegistrationApiClient> _api = new();

    public TenantRegistrationsPartnerTests()
    {
        Services.AddSingleton(_api.Object);
    }

    [Fact(DisplayName = "T31: TenantRegistrations renders partner badges, enforces HTX charter/terms on completion, and displays warnings")]
    public async Task T31_TenantRegistrations_PartnerBadges_HtxCharterValidation_AndWarnings()
    {
        var regId = Guid.NewGuid();
        var tenantId = Guid.NewGuid();
        _api.Setup(a => a.ListAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(
            [
                new TenantRegistrationItem
                {
                    Id = regId,
                    ShopName = "HTX An Giang",
                    ContactName = "Nguyễn Văn A",
                    ContactPhone = "0901234567",
                    Source = "direct",
                    TurnstileVerified = true,
                    Status = "Onboarded",
                    OnboardedTenantId = tenantId,
                    SubmittedAt = new DateTime(2026, 12, 20, 8, 0, 0, DateTimeKind.Utc),
                    PartnerType = "CooperativeHtx",
                    RegionCode = "mekong-west",
                    DesiredNetworkCode = "htx-an-giang"
                }
            ]);

        _api.Setup(a => a.CompletePartnerOnboardingAsync(
                regId,
                It.Is<CompletePartnerOnboardingApiRequest>(r => r.CharterVersion == "2026.1" && r.TermsVersion == "2026.1"),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PartnerOnboardingCompletionView
            {
                HtxProfileReady = true,
                TenantTypeReady = true,
                CredentialIssuerPendingOrActive = true,
                CredentialIssuerId = Guid.NewGuid(),
                NetworkMembershipPendingOrActive = false,
                Warnings = ["Desired partner network 'htx-an-giang' is not Active."]
            });

        var cut = RenderComponent<TenantRegistrations>();

        cut.WaitForAssertion(() =>
        {
            cut.Markup.Should().Contain("CooperativeHtx");
            cut.Markup.Should().Contain("mekong-west");
            cut.Markup.Should().Contain("htx-an-giang");
        });

        // Open completion modal for Onboarded HTX registration
        cut.Find("[data-testid='complete-partner-btn']").Click();
        cut.WaitForElement("[data-testid='complete-partner-modal']");

        // Attempt submit without charter/terms -> client validation error, API not called
        await cut.InvokeAsync(() => cut.Find("[data-testid='confirm-complete-partner-btn']").Click());
        cut.WaitForAssertion(() =>
        {
            cut.Markup.Should().Contain("Điều lệ");
        });
        _api.Verify(a => a.CompletePartnerOnboardingAsync(It.IsAny<Guid>(), It.IsAny<CompletePartnerOnboardingApiRequest>(), It.IsAny<CancellationToken>()), Times.Never);

        // Fill charter + terms and submit -> checklist + warning rendered
        cut.Find("[data-testid='charter-version-input']").Change("2026.1");
        cut.Find("[data-testid='terms-version-input']").Change("2026.1");
        await cut.InvokeAsync(() => cut.Find("[data-testid='confirm-complete-partner-btn']").Click());

        cut.WaitForAssertion(() =>
        {
            cut.Find("[data-testid='completion-checklist']").TextContent.Should().Contain("HtxProfile");
            cut.Find("[data-testid='completion-warnings']").TextContent.Should().Contain("htx-an-giang");
        });
    }
}
