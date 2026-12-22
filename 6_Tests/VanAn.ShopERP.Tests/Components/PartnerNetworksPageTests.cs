using Bunit;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using VanAn.ShopERP.Components.Pages.Admin;
using VanAn.ShopERP.Services;
using Xunit;

namespace VanAn.ShopERP.Tests.Components;

/// <summary>
/// PR5B TDD T32 — bUnit tests for /admin/partner-networks (PartnerNetworks.razor):
/// create/approve/trust update flows via UI Platform, removed tenant excluded from active count.
/// </summary>
public class PartnerNetworksPageTests : ComponentTestBase
{
    private readonly Mock<IPartnerNetworkApiClient> _api = new();

    public PartnerNetworksPageTests()
    {
        Services.AddSingleton(_api.Object);
    }

    [Fact(DisplayName = "T32: PartnerNetworks renders list/detail via UI Platform, supports create/approve/trust update, and excludes Removed tenants from active count")]
    public async Task T32_PartnerNetworks_CreateApproveTrustUpdate_AndActiveCount()
    {
        var netId = Guid.NewGuid();
        var tenantActive = Guid.NewGuid();
        var tenantPending = Guid.NewGuid();
        var tenantRemoved = Guid.NewGuid();

        var networks = new List<PartnerNetworkListItem>
        {
            new()
            {
                Id = netId,
                Code = "htx-an-giang",
                DisplayName = "Mạng lưới HTX An Giang",
                RegionCode = "mekong-west",
                RegionName = "Tây Nam Bộ",
                Status = "Active",
                ActiveTenantCount = 1
            }
        };

        var detail = new PartnerNetworkDetailItem
        {
            Id = netId,
            Code = "htx-an-giang",
            DisplayName = "Mạng lưới HTX An Giang",
            RegionCode = "mekong-west",
            RegionName = "Tây Nam Bộ",
            Status = "Active",
            Tenants =
            [
                new PartnerNetworkTenantItem
                {
                    Id = Guid.NewGuid(),
                    TenantIdValue = tenantActive,
                    TenantName = "Store Active",
                    Role = "Member",
                    Status = "Active",
                    TrustPlatformCredentials = true,
                    TrustHtxMemberCredentials = false,
                    TrustBusinessLicenseCredentials = true
                },
                new PartnerNetworkTenantItem
                {
                    Id = Guid.NewGuid(),
                    TenantIdValue = tenantPending,
                    TenantName = "Store Pending",
                    Role = "Member",
                    Status = "PendingApproval",
                    TrustPlatformCredentials = true,
                    TrustHtxMemberCredentials = false,
                    TrustBusinessLicenseCredentials = true
                },
                new PartnerNetworkTenantItem
                {
                    Id = Guid.NewGuid(),
                    TenantIdValue = tenantRemoved,
                    TenantName = "Store Removed",
                    Role = "Member",
                    Status = "Removed",
                    TrustPlatformCredentials = true,
                    TrustHtxMemberCredentials = true,
                    TrustBusinessLicenseCredentials = true
                }
            ]
        };

        _api.Setup(a => a.ListNetworksAsync(It.IsAny<bool>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(networks);
        _api.Setup(a => a.GetNetworkAsync(netId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(detail);
        _api.Setup(a => a.CreateNetworkAsync(It.IsAny<CreatePartnerNetworkApiRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Guid.NewGuid());
        _api.Setup(a => a.ApproveTenantAsync(netId, tenantPending, It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        _api.Setup(a => a.UpdateTrustPolicyAsync(netId, tenantActive, It.IsAny<UpdateTrustPolicyApiRequest>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        var cut = RenderComponent<PartnerNetworks>();

        cut.WaitForAssertion(() =>
        {
            cut.Markup.Should().Contain("htx-an-giang");
            cut.Find("[data-testid='network-active-count']").TextContent.Should().Contain("1");
        });

        // Create network flow
        cut.Find("[data-testid='create-network-code']").Change("htx-can-tho");
        cut.Find("[data-testid='create-network-name']").Change("Mạng lưới Cần Thơ");
        cut.Find("[data-testid='create-network-region-code']").Change("mekong-central");
        cut.Find("[data-testid='create-network-region-name']").Change("Trung tâm ĐBSCL");
        await cut.InvokeAsync(() => cut.Find("[data-testid='create-network-submit']").Click());
        _api.Verify(a => a.CreateNetworkAsync(
            It.Is<CreatePartnerNetworkApiRequest>(r => r.Code == "htx-can-tho"),
            It.IsAny<CancellationToken>()), Times.Once);

        // Open detail
        await cut.InvokeAsync(() => cut.Find("[data-testid='view-network-detail-btn']").Click());
        cut.WaitForElement("[data-testid='network-detail-panel']");

        // Active count in detail excludes Removed (and PendingApproval): only 1 Active
        cut.Find("[data-testid='detail-active-count']").TextContent.Should().Contain("1");

        // Approve pending tenant
        await cut.InvokeAsync(() => cut.Find($"[data-testid='approve-tenant-{tenantPending}']").Click());
        _api.Verify(a => a.ApproveTenantAsync(netId, tenantPending, It.IsAny<CancellationToken>()), Times.Once);

        // Toggle HTX trust checkbox and save for active tenant
        cut.Find($"[data-testid='trust-htx-{tenantActive}']").Change(true);
        await cut.InvokeAsync(() => cut.Find($"[data-testid='save-trust-{tenantActive}']").Click());
        _api.Verify(a => a.UpdateTrustPolicyAsync(
            netId,
            tenantActive,
            It.Is<UpdateTrustPolicyApiRequest>(p => p.TrustHtxMemberCredentials),
            It.IsAny<CancellationToken>()), Times.Once);
    }
}
