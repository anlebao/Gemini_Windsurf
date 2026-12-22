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

    [Fact(DisplayName = "T31+B1: Pending queue drops onboarded row; onboarded section surfaces it so admin can complete and revisit partner setup")]
    public async Task T31_TenantRegistrations_PartnerBadges_HtxCharterValidation_AndWarnings()
    {
        var regId = Guid.NewGuid();
        var tenantId = Guid.NewGuid();
        var isOnboarded = false;

        // Real pending-queue contract: returns ONLY Submitted/Contacted rows (never Onboarded).
        _api.Setup(a => a.ListAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => isOnboarded
                ? new List<TenantRegistrationItem>()
                :
                [
                    new TenantRegistrationItem
                    {
                        Id = regId,
                        ShopName = "HTX An Giang",
                        ContactName = "Nguyễn Văn A",
                        ContactPhone = "0901234567",
                        Source = "direct",
                        TurnstileVerified = true,
                        Status = "Submitted",
                        SubmittedAt = new DateTime(2026, 12, 20, 8, 0, 0, DateTimeKind.Utc),
                        PartnerType = "CooperativeHtx",
                        RegionCode = "mekong-west",
                        DesiredNetworkCode = "htx-an-giang"
                    }
                ]);

        // Separate onboarded-registrations contract: surfaces Onboarded rows after transition.
        _api.Setup(a => a.ListOnboardedAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => isOnboarded
                ?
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
                ]
                : new List<TenantRegistrationItem>());

        _api.Setup(a => a.MarkOnboardedAsync(regId, tenantId, It.IsAny<CancellationToken>()))
            .Callback(() => isOnboarded = true)
            .Returns(Task.CompletedTask);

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

        // 1. Initial load: Submitted row in pending queue with partner badges; no completion button yet
        cut.WaitForAssertion(() =>
        {
            cut.Markup.Should().Contain("CooperativeHtx");
            cut.Markup.Should().Contain("mekong-west");
            cut.Markup.Should().Contain("htx-an-giang");
            cut.FindAll("[data-testid='complete-partner-btn']").Should().BeEmpty();
        });

        // 2. Onboard the registration -> pending queue empties, onboarded section renders the row with completion button
        cut.Find("[data-testid='onboard-btn']").Click();
        cut.Find("[data-testid='onboard-tenant-id-input']").Change(tenantId.ToString());
        await cut.InvokeAsync(() => cut.Find("[data-testid='confirm-onboard-btn']").Click());

        cut.WaitForAssertion(() =>
        {
            cut.Find("[data-testid='onboarded-registrations-section']").TextContent.Should().Contain("HTX An Giang");
            cut.FindAll("[data-testid='complete-partner-btn']").Should().HaveCount(1);
        });

        // 3. Open completion modal from onboarded section
        cut.Find("[data-testid='complete-partner-btn']").Click();
        cut.WaitForElement("[data-testid='complete-partner-modal']");

        // Submitting without charter/terms is NOT hard-blocked client-side anymore (existing
        // cooperatives must be able to revisit); a server-side 400 is surfaced in the modal instead.
        _api.Setup(a => a.CompletePartnerOnboardingAsync(
                regId,
                It.Is<CompletePartnerOnboardingApiRequest>(r => r.CharterVersion == null),
                It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException(
                "Gateway API POST failed (400): {\"error\":\"CharterVersion and TermsVersion are required to create HtxProfile for a CooperativeHtx registration.\"}"));

        await cut.InvokeAsync(() => cut.Find("[data-testid='confirm-complete-partner-btn']").Click());
        cut.WaitForAssertion(() =>
        {
            cut.Markup.Should().Contain("CharterVersion and TermsVersion are required");
        });
        _api.Verify(a => a.CompletePartnerOnboardingAsync(
            regId,
            It.Is<CompletePartnerOnboardingApiRequest>(r => r.CharterVersion == null),
            It.IsAny<CancellationToken>()), Times.Once);

        // Fill charter + terms and submit -> checklist + warning rendered, and onboarded row remains available to revisit
        cut.Find("[data-testid='charter-version-input']").Change("2026.1");
        cut.Find("[data-testid='terms-version-input']").Change("2026.1");
        await cut.InvokeAsync(() => cut.Find("[data-testid='confirm-complete-partner-btn']").Click());

        cut.WaitForAssertion(() =>
        {
            cut.Find("[data-testid='completion-checklist']").TextContent.Should().Contain("HtxProfile");
            cut.Find("[data-testid='completion-warnings']").TextContent.Should().Contain("htx-an-giang");
            cut.FindAll("[data-testid='complete-partner-btn']").Should().HaveCount(1);
        });
    }
}
