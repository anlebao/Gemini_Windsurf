using Bunit;
using Bunit.TestDoubles;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using VanAn.ShopERP.Components.Pages.Parking;
using VanAn.ShopERP.Services;
using Xunit;

namespace VanAn.ShopERP.Tests.Components.Parking;

/// <summary>A5: CameraList + CameraEdit + Sitemap link — bUnit (SRS §6.1, FR-CAM-21..23).</summary>
public class ParkingCameraPageTests : ComponentTestBase
{
    private readonly Mock<IParkingCameraApiClient> _api = new();

    public ParkingCameraPageTests()
    {
        Services.AddSingleton(_api.Object);
    }

    private static ParkingCameraDto Cam(string gate, bool enabled = true, bool? health = true) => new()
    {
        Id = Guid.NewGuid(),
        GateCode = gate,
        DisplayName = $"Cam {gate}",
        ProviderId = "onvif",
        Transport = "gatewayDirect",
        Endpoint = "http://192.168.1.50",
        IsEnabled = enabled,
        LastHealthOk = health,
        LastHealthAt = health.HasValue ? DateTime.UtcNow.AddSeconds(-2) : null,
        LastErrorCode = health == false ? "CAM_AUTH_FAILED" : null,
        HasPassword = true
    };

    private void SetupProviders()
        => _api.Setup(a => a.GetProvidersAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<CameraProviderDto>
            {
                new() { ProviderId = "onvif", ProviderName = "ONVIF",
                        Capabilities = new CameraCapabilitiesDto { SupportsSnapshot = true, SupportsOnvif = true, Transport = "gatewayDirect" } },
                new() { ProviderId = "http-snapshot", ProviderName = "HTTP Snapshot",
                        Capabilities = new CameraCapabilitiesDto { SupportsSnapshot = true, Transport = "gatewayDirect" } }
            });

    // === CameraList ===

    [Fact]
    public void CameraList_RendersEmptyState_WhenNoCameras()
    {
        _api.Setup(a => a.GetCamerasAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new List<ParkingCameraDto>());
        SetupProviders();

        var cut = RenderComponent<CameraList>();

        Assert.NotNull(cut.Find("[data-testid='camera-empty']"));
    }

    [Fact]
    public void CameraList_RendersRows_WithHealthBadge()
    {
        _api.Setup(a => a.GetCamerasAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<ParkingCameraDto> { Cam("IN-1"), Cam("OUT-1", health: false) });
        SetupProviders();

        var cut = RenderComponent<CameraList>();

        Assert.Equal(2, cut.FindAll("[data-testid='camera-row']").Count);
        var badges = cut.FindAll("[data-testid='health-badge']").ToList();
        Assert.Contains("OK", badges[0].TextContent);
        Assert.Contains("CAM_AUTH_FAILED", badges[1].TextContent);
    }

    [Fact]
    public void CameraList_DoesNotRenderPassword()
    {
        _api.Setup(a => a.GetCamerasAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<ParkingCameraDto> { Cam("IN-1") });
        SetupProviders();

        var cut = RenderComponent<CameraList>();

        Assert.DoesNotContain("secret", cut.Markup, StringComparison.OrdinalIgnoreCase);
    }

    // === CameraEdit ===

    [Fact]
    public void CameraEdit_ProviderSelect_LoadsFromApi()
    {
        SetupProviders();
        _api.Setup(a => a.GetCameraAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Cam("IN-1"));

        var cut = RenderComponent<CameraEdit>(p => p.Add(c => c.Id, Guid.NewGuid()));

        var options = cut.FindAll("[data-testid='select-provider'] option");
        Assert.Contains(options, o => o.GetAttribute("value") == "onvif");
        Assert.Contains(options, o => o.GetAttribute("value") == "http-snapshot");
    }

    [Fact]
    public void CameraEdit_ProviderId_ReadOnly_WhenEditing()
    {
        SetupProviders();
        _api.Setup(a => a.GetCameraAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Cam("IN-1"));

        var cut = RenderComponent<CameraEdit>(p => p.Add(c => c.Id, Guid.NewGuid()));

        var select = cut.Find("[data-testid='select-provider']");
        Assert.True(select.HasAttribute("disabled"));
        Assert.NotNull(cut.Find("[data-testid='provider-readonly-note']"));
    }

    [Fact]
    public void CameraEdit_TestButton_ShowsLatencyAndPreview()
    {
        var id = Guid.NewGuid();
        SetupProviders();
        _api.Setup(a => a.GetCameraAsync(id, It.IsAny<CancellationToken>())).ReturnsAsync(Cam("IN-1"));
        _api.Setup(a => a.TestAsync(id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new CameraTestResultDto { Reachable = true, SnapshotOk = true, LatencyMs = 1200, PreviewUrl = "https://r2/preview.jpg" });

        var cut = RenderComponent<CameraEdit>(p => p.Add(c => c.Id, id));
        cut.Find("[data-testid='btn-test']").Click();

        Assert.NotNull(cut.Find("[data-testid='test-success']"));
        Assert.Contains("1.2s", cut.Markup);
        Assert.Equal("https://r2/preview.jpg", cut.Find("[data-testid='test-preview']").GetAttribute("src"));
    }

    [Fact]
    public void CameraEdit_TestButton_ShowsErrorCode()
    {
        var id = Guid.NewGuid();
        SetupProviders();
        _api.Setup(a => a.GetCameraAsync(id, It.IsAny<CancellationToken>())).ReturnsAsync(Cam("IN-1"));
        _api.Setup(a => a.TestAsync(id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new CameraTestResultDto { Reachable = true, SnapshotOk = false, ErrorCode = "CAM_AUTH_FAILED" });

        var cut = RenderComponent<CameraEdit>(p => p.Add(c => c.Id, id));
        cut.Find("[data-testid='btn-test']").Click();

        Assert.Contains("CAM_AUTH_FAILED", cut.Find("[data-testid='test-error']").TextContent);
    }

    [Fact]
    public void CameraEdit_Save_CallsApi_WithoutPassword_WhenEmpty()
    {
        var id = Guid.NewGuid();
        SetupProviders();
        _api.Setup(a => a.GetCameraAsync(id, It.IsAny<CancellationToken>())).ReturnsAsync(Cam("IN-1"));
        ParkingCameraUpsertDto? captured = null;
        _api.Setup(a => a.UpdateAsync(id, It.IsAny<ParkingCameraUpsertDto>(), It.IsAny<CancellationToken>()))
            .Callback<Guid, ParkingCameraUpsertDto, CancellationToken>((_, dto, _) => captured = dto)
            .ReturnsAsync(Cam("IN-1"));

        var cut = RenderComponent<CameraEdit>(p => p.Add(c => c.Id, id));
        cut.Find("[data-testid='btn-save']").Click();

        Assert.NotNull(captured);
        Assert.Null(captured.Password); // để trống = giữ nguyên — không gửi password
        Assert.Null(captured.Username);
    }

    [Fact]
    public void CameraEdit_InvalidEndpoint_ShowsValidation()
    {
        var id = Guid.NewGuid();
        SetupProviders();
        _api.Setup(a => a.GetCameraAsync(id, It.IsAny<CancellationToken>())).ReturnsAsync(Cam("IN-1"));

        var cut = RenderComponent<CameraEdit>(p => p.Add(c => c.Id, id));
        // Set endpoint không hợp lệ (data-testid đi vào <input> của VanAInput; bind qua oninput)
        cut.Find("[data-testid='input-endpoint']").Input("ftp://cam");
        cut.Find("[data-testid='btn-save']").Click();

        Assert.NotNull(cut.Find("[data-testid='camera-validation']"));
        _api.Verify(a => a.UpdateAsync(It.IsAny<Guid>(), It.IsAny<ParkingCameraUpsertDto>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public void CameraEdit_Disable_RequiresConfirm()
    {
        var id = Guid.NewGuid();
        SetupProviders();
        _api.Setup(a => a.GetCameraAsync(id, It.IsAny<CancellationToken>())).ReturnsAsync(Cam("IN-1"));

        var cut = RenderComponent<CameraEdit>(p => p.Add(c => c.Id, id));
        cut.Find("[data-testid='btn-disable']").Click();

        // Chưa gọi API — cần confirm
        _api.Verify(a => a.DisableAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
        cut.Find("[data-testid='btn-confirm-disable']").Click();
        _api.Verify(a => a.DisableAsync(id, It.IsAny<CancellationToken>()), Times.Once);
    }
}

/// <summary>A5: link /parking/cameras chỉ Owner thấy (test 11–12).</summary>
public class ParkingCameraSitemapTests : ComponentTestBase
{
    public ParkingCameraSitemapTests()
    {
        // bUnit PlaceholderAuthorizationService → đăng ký authorization thật
        // TRƯỚC khi resolve service nào (provider lock sau resolve đầu tiên).
        Services.AddAuthorizationCore();
        Services.AddSingleton<Microsoft.AspNetCore.Authorization.IAuthorizationService,
            Microsoft.AspNetCore.Authorization.DefaultAuthorizationService>();
    }

    [Fact]
    public void Sitemap_Owner_SeesParkingCamerasLink()
    {
        var auth = (TestAuthenticationStateProvider)Services.GetRequiredService<Microsoft.AspNetCore.Components.Authorization.AuthenticationStateProvider>();
        auth.SetRoles("Owner");

        var cut = RenderComponent<Microsoft.AspNetCore.Components.Authorization.CascadingAuthenticationState>(
            p => p.AddChildContent<VanAn.ShopERP.Components.Pages.Sitemap>());

        Assert.NotNull(cut.Find("[data-testid='link-parking-cameras']"));
    }

    [Fact]
    public void Sitemap_Guard_DoesNotSeeParkingCamerasLink()
    {
        var auth = (TestAuthenticationStateProvider)Services.GetRequiredService<Microsoft.AspNetCore.Components.Authorization.AuthenticationStateProvider>();
        auth.SetRoles("Guard");

        var cut = RenderComponent<Microsoft.AspNetCore.Components.Authorization.CascadingAuthenticationState>(
            p => p.AddChildContent<VanAn.ShopERP.Components.Pages.Sitemap>());

        Assert.Empty(cut.FindAll("[data-testid='link-parking-cameras']"));
    }
}
