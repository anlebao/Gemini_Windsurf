using Bunit;
using Bunit.JSInterop;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using VanAn.KhachLink.Components;
using VanAn.KhachLink.Models;
using VanAn.KhachLink.Services;
using VanAn.UI.Platform.Adapters;
using VanAn.UI.Platform.Core.Interfaces;
using VanAn.UI.Platform.Services;
using Xunit;

namespace VanAn.Core.Tests.KhachLink;

/// <summary>
/// PR2C §4.8 (T30): PriorityCheckoutBadge — informational only, render khi eligible
/// (Priority Mode ON) hoặc active session trùng checkout tenant; noneligible không render;
/// badge không có input/form → submit payload không đổi (PR2D mới chạm pricing).
/// </summary>
public class PriorityCheckoutBadgeTests : TestContext
{
    private static readonly Guid TenantA = Guid.Parse("83000000-0000-0000-0000-0000000000a1");
    private static readonly Guid TenantB = Guid.Parse("83000000-0000-0000-0000-0000000000b2");

    public PriorityCheckoutBadgeTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddSingleton<ICssAdapter, BootstrapAdapter>();
        Services.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));
        Services.AddSingleton<ITenantService>(new StubTenantService(TenantA));
    }

    private void RegisterElevation(PriorityElevationInfo info)
        => Services.AddSingleton<IPriorityElevationState>(new StubElevationState(info));

    private static PriorityExperienceModel Experience(
        bool priority, PriorityActiveSessionModel? session = null) => new()
    {
        IsPriority = priority,
        PriorityMode = priority,
        Elevation = priority ? "PriorityPremium" : "None",
        ActiveSession = session,
        Capabilities = new PriorityCapabilitiesModel()
    };

    [Fact(DisplayName = "T30: eligible Priority Mode ON → badge informational render")]
    public void T30_Badge_Eligible_Renders()
    {
        RegisterElevation(new PriorityElevationInfo(true, 200, Experience(true)));

        var cut = RenderComponent<PriorityCheckoutBadge>();
        cut.WaitForAssertion(() =>
            cut.Find("[data-testid='priority-checkout-badge']"), TimeSpan.FromSeconds(3));
        cut.Markup.ToLowerInvariant().Should().Contain("ưu tiên");
    }

    [Fact(DisplayName = "T30b: active session đúng tenant → 'Phiên phục vụ ưu tiên đang mở'")]
    public void T30b_Badge_ActiveSession_SameTenant()
    {
        var session = new PriorityActiveSessionModel
        {
            SessionId = Guid.NewGuid(), TenantId = TenantA, Status = "Active",
            CheckedInAtUtc = DateTime.UtcNow.AddMinutes(-10),
            ExpiresAtUtc = DateTime.UtcNow.AddHours(1)
        };
        RegisterElevation(new PriorityElevationInfo(true, 200, Experience(true, session)));

        var cut = RenderComponent<PriorityCheckoutBadge>();
        cut.WaitForAssertion(() =>
            cut.Find("[data-testid='priority-checkout-badge']"), TimeSpan.FromSeconds(3));
        cut.Markup.ToLowerInvariant().Should().Contain("phiên");
    }

    [Fact(DisplayName = "T30c: noneligible → badge KHÔNG render")]
    public void T30c_Badge_NotEligible_Hidden()
    {
        RegisterElevation(new PriorityElevationInfo(true, 200, Experience(false)));
        var cut = RenderComponent<PriorityCheckoutBadge>();
        cut.WaitForAssertion(() =>
            cut.FindAll("[data-testid='priority-checkout-badge']").Should().BeEmpty(),
            TimeSpan.FromSeconds(3));
    }

    [Fact(DisplayName = "T30d: API fail → badge KHÔNG render (checkout không block)")]
    public void T30d_Badge_ApiFail_Hidden()
    {
        RegisterElevation(new PriorityElevationInfo(true, 0, null));
        var cut = RenderComponent<PriorityCheckoutBadge>();
        cut.WaitForAssertion(() =>
            cut.FindAll("[data-testid='priority-checkout-badge']").Should().BeEmpty(),
            TimeSpan.FromSeconds(3));
    }

    [Fact(DisplayName = "T30e: badge không chứa input/form/submit — informational only")]
    public void T30e_Badge_NoFormInputs()
    {
        RegisterElevation(new PriorityElevationInfo(true, 200, Experience(true)));
        var cut = RenderComponent<PriorityCheckoutBadge>();
        cut.WaitForAssertion(() =>
            cut.Find("[data-testid='priority-checkout-badge']"), TimeSpan.FromSeconds(3));
        cut.FindAll("input").Should().BeEmpty();
        cut.FindAll("form").Should().BeEmpty();
        cut.FindAll("button[type='submit']").Should().BeEmpty();
    }

    private sealed class StubElevationState(PriorityElevationInfo info) : IPriorityElevationState
    {
        public Task<PriorityElevationInfo> GetStateAsync(
            Guid? tenantId = null, bool forceRefresh = false, CancellationToken ct = default)
            => Task.FromResult(info);
        public void Invalidate() { }
    }

    private sealed class StubTenantService(Guid tenantId) : ITenantService
    {
        public Guid GetCurrentTenantId() => tenantId;
        public void SetCurrentTenant(Guid tenantId) { }
        public TenantConfig GetTenantConfig() => new();
    }
}
