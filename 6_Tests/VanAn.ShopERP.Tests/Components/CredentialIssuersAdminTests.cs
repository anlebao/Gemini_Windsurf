using Bunit;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using VanAn.CoreHub.Services.Credentials;
using VanAn.Shared.Domain;
using VanAn.ShopERP.Components.Pages.Admin;
using VanAn.ShopERP.Services;
using Xunit;

namespace VanAn.ShopERP.Tests.Components;

/// <summary>
/// PR5C T3: Admin Credential Issuers page — list, status filter, activate/suspend/revoke actions.
/// </summary>
public sealed class CredentialIssuersAdminTests : ComponentTestBase
{
    private static CredentialIssuerDto MakeIssuer(Guid id, string name, CredentialIssuerStatus status) => new(
        Id: id,
        IssuerType: CredentialIssuerType.TenantPartner,
        TrustLevel: CredentialIssuerTrustLevel.Partner,
        TenantIdValue: Guid.NewGuid(),
        DisplayName: name,
        LegalName: $"{name} Co., Ltd",
        Status: status,
        CreatedByUserId: Guid.NewGuid(),
        ReviewedByUserId: null,
        ReviewedAt: null,
        ReviewNote: null,
        CreatedAt: DateTime.UtcNow.AddDays(-1));

    [Fact(DisplayName = "PR5C T3a: CredentialIssuers lists issuers and activates pending issuer with note")]
    public void ListsIssuers_AndActivatesPendingIssuer()
    {
        var pendingId = Guid.NewGuid();
        var activeId = Guid.NewGuid();
        var mockApi = new Mock<ICredentialIssuerApiClient>();
        var listCalls = 0;

        mockApi.Setup(a => a.ListIssuersAsync(It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() =>
            {
                listCalls++;
                return listCalls == 1
                    ? new List<CredentialIssuerDto>
                    {
                        MakeIssuer(pendingId, "HTX Cần Thơ", CredentialIssuerStatus.PendingReview),
                        MakeIssuer(activeId, "Hội Hữu Nghị", CredentialIssuerStatus.Active)
                    }
                    : new List<CredentialIssuerDto>
                    {
                        MakeIssuer(pendingId, "HTX Cần Thơ", CredentialIssuerStatus.Active),
                        MakeIssuer(activeId, "Hội Hữu Nghị", CredentialIssuerStatus.Active)
                    };
            });

        mockApi.Setup(a => a.ActivateIssuerAsync(pendingId, "Đã xác minh hồ sơ", It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        Services.AddSingleton(mockApi.Object);

        var cut = RenderComponent<CredentialIssuers>();

        cut.Markup.Should().Contain("HTX Cần Thơ");
        cut.Markup.Should().Contain("Hội Hữu Nghị");

        cut.Find($"[data-testid='issuer-activate-{pendingId}']").Click();
        cut.Find("[data-testid='issuer-action-note']").Change("Đã xác minh hồ sơ");
        cut.Find("[data-testid='issuer-action-confirm']").Click();

        mockApi.Verify(a => a.ActivateIssuerAsync(pendingId, "Đã xác minh hồ sơ", It.IsAny<CancellationToken>()), Times.Once);
        listCalls.Should().Be(2);
    }

    [Fact(DisplayName = "PR5C T3b: CredentialIssuers status filter passes status query to API")]
    public void StatusFilter_QueriesApiWithSelectedStatus()
    {
        var mockApi = new Mock<ICredentialIssuerApiClient>();
        mockApi.Setup(a => a.ListIssuersAsync(It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<CredentialIssuerDto>());
        Services.AddSingleton(mockApi.Object);

        var cut = RenderComponent<CredentialIssuers>();
        cut.Find("[data-testid='issuer-status-filter']").Change("PendingReview");

        mockApi.Verify(a => a.ListIssuersAsync("PendingReview", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact(DisplayName = "PR5C T3c: CredentialIssuers suspend requires reason and calls API")]
    public void SuspendIssuer_RequiresReasonAndCallsApi()
    {
        var activeId = Guid.NewGuid();
        var mockApi = new Mock<ICredentialIssuerApiClient>();
        mockApi.Setup(a => a.ListIssuersAsync(It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<CredentialIssuerDto>
            {
                MakeIssuer(activeId, "Hội Hữu Nghị", CredentialIssuerStatus.Active)
            });
        mockApi.Setup(a => a.SuspendIssuerAsync(activeId, "Vi phạm quy chế", It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        Services.AddSingleton(mockApi.Object);

        var cut = RenderComponent<CredentialIssuers>();
        cut.Find($"[data-testid='issuer-suspend-{activeId}']").Click();

        // Empty reason is blocked
        cut.Find("[data-testid='issuer-action-confirm']").Click();
        mockApi.Verify(a => a.SuspendIssuerAsync(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);

        // Non-empty reason calls API
        cut.Find("[data-testid='issuer-action-note']").Change("Vi phạm quy chế");
        cut.Find("[data-testid='issuer-action-confirm']").Click();
        mockApi.Verify(a => a.SuspendIssuerAsync(activeId, "Vi phạm quy chế", It.IsAny<CancellationToken>()), Times.Once);
    }
}
