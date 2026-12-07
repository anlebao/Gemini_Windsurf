using System.Security.Claims;
using Bunit;
using FluentAssertions;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using VanAn.CoreHub.Services;
using VanAn.ShopERP.Components.Pages.Account;
using VanAn.ShopERP.Services;
using Xunit;

namespace VanAn.ShopERP.Tests.Components.Account;

/// <summary>
/// PA-9 — self-service change-password page (offline-capable).
/// </summary>
public class ChangePasswordPageTests : ComponentTestBase
{
    private static readonly Guid UserId = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001");

    private sealed class GuidAuthProvider : AuthenticationStateProvider
    {
        public override Task<AuthenticationState> GetAuthenticationStateAsync()
        {
            var identity = new ClaimsIdentity(new[]
            {
                new Claim(ClaimTypes.Name, "Staff A"),
                new Claim(ClaimTypes.NameIdentifier, UserId.ToString()),
                new Claim("sub", UserId.ToString()),
                new Claim("TenantId", Guid.NewGuid().ToString()),
                new Claim(ClaimTypes.Role, "Staff")
            }, "TestAuthentication");
            return Task.FromResult(new AuthenticationState(new ClaimsPrincipal(identity)));
        }
    }

    private sealed class StubConnectivity(bool online) : ICellConnectivity
    {
        public bool IsOnline { get; set; } = online;
        public DateTimeOffset? LastCheckUtc { get; set; }
        public event Action? Changed;
        public void Flip(bool online) { IsOnline = online; Changed?.Invoke(); }
    }

    private (Mock<IUserSelfService> svc, StubConnectivity conn) Register(ChangeOwnPasswordResult result = ChangeOwnPasswordResult.Success, bool online = true)
    {
        var svc = new Mock<IUserSelfService>();
        svc.Setup(s => s.ChangeOwnPasswordAsync(
                It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(result);
        var conn = new StubConnectivity(online);
        Services.AddSingleton(svc.Object);
        Services.AddSingleton<ICellConnectivity>(conn);
        Services.AddSingleton<AuthenticationStateProvider, GuidAuthProvider>();
        return (svc, conn);
    }

    private void FillForm(IRenderedFragment cut, string current, string newPw, string confirm)
    {
        cut.Find("[data-testid='pw-current']").Change(current);
        cut.Find("[data-testid='pw-new']").Change(newPw);
        cut.Find("[data-testid='pw-confirm']").Change(confirm);
    }

    [Fact(DisplayName = "PA-9: page renders 3 password fields + submit")]
    public void Renders_Form()
    {
        Register();
        var cut = RenderComponent<ChangePassword>();

        cut.Find("[data-testid='pw-current']").Should().NotBeNull();
        cut.Find("[data-testid='pw-new']").Should().NotBeNull();
        cut.Find("[data-testid='pw-confirm']").Should().NotBeNull();
        cut.Find("[data-testid='pw-submit']").Should().NotBeNull();
    }

    [Fact(DisplayName = "PA-9: confirm mismatch → validation error, service NOT called")]
    public void Mismatch_ShowsError_NoServiceCall()
    {
        var (svc, _) = Register();
        var cut = RenderComponent<ChangePassword>();

        FillForm(cut, "OldPass@123", "NewPass@456", "DIFFERENT");
        cut.Find("[data-testid='pw-submit']").Click();

        cut.Find("[data-testid='change-pw-error']").TextContent.Should().Contain("không khớp");
        svc.Verify(s => s.ChangeOwnPasswordAsync(
            It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact(DisplayName = "PA-9: wrong current password → service error mapped to UI")]
    public void WrongCurrent_ShowsServiceError()
    {
        Register(ChangeOwnPasswordResult.InvalidCurrentPassword);
        var cut = RenderComponent<ChangePassword>();

        FillForm(cut, "wrong", "NewPass@456", "NewPass@456");
        cut.Find("[data-testid='pw-submit']").Click();

        cut.Find("[data-testid='change-pw-error']").TextContent.Should().Contain("hiện tại không đúng");
    }

    [Fact(DisplayName = "PA-9: success → success state + relogin link, service called with sub claim")]
    public void Success_ShowsDone_CallsService()
    {
        var (svc, _) = Register(ChangeOwnPasswordResult.Success);
        var cut = RenderComponent<ChangePassword>();

        FillForm(cut, "OldPass@123", "NewPass@456", "NewPass@456");
        cut.Find("[data-testid='pw-submit']").Click();

        cut.Find("[data-testid='change-pw-success']").Should().NotBeNull();
        cut.Find("[data-testid='relogin-link']").Should().NotBeNull();
        svc.Verify(s => s.ChangeOwnPasswordAsync(
            UserId, "OldPass@123", "NewPass@456", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact(DisplayName = "PA-9: offline → hint shown (password still changeable locally)")]
    public void Offline_ShowsHint()
    {
        Register(online: false);
        var cut = RenderComponent<ChangePassword>();

        cut.Find("[data-testid='offline-hint']").TextContent.Should().Contain("offline");
        cut.Find("[data-testid='pw-submit']").Should().NotBeNull("form vẫn dùng được khi offline");
    }
}
