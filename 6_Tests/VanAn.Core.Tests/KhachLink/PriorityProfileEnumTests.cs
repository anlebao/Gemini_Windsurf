using System.Reflection;
using System.Text.Json;
using FluentAssertions;
using VanAn.Shared.Domain.Aggregates.KhachLinkAggregate;
using Xunit;

namespace VanAn.Core.Tests.KhachLink;

/// <summary>
/// PR2C §4.3 (T1–T3): enum append <c>KhachLinkProfile.Priority = 6</c> — additive only,
/// values 0–5 đông cứng; NavFlags preset giữ full commerce; label/description consumers
/// không crash và trả nội dung Priority đúng.
/// </summary>
public class PriorityProfileEnumTests
{
    // ── T1: enum numeric stability + roundtrip ───────────────────────────────

    [Fact(DisplayName = "T1: KhachLinkProfile.Priority == 6; values 0–5 unchanged; int+string roundtrip")]
    public void T1_Enum_Append_Roundtrip()
    {
        ((int)KhachLinkProfile.FullCommerce).Should().Be(0);
        ((int)KhachLinkProfile.Directory).Should().Be(1);
        ((int)KhachLinkProfile.Logistics).Should().Be(2);
        ((int)KhachLinkProfile.JobMarket).Should().Be(3);
        ((int)KhachLinkProfile.Reseller).Should().Be(4);
        ((int)KhachLinkProfile.Hoptacxa).Should().Be(5);
        ((int)KhachLinkProfile.Priority).Should().Be(6); // append-only, never reorder

        // int → enum (EF HasConversion<int> path)
        ((KhachLinkProfile)6).Should().Be(KhachLinkProfile.Priority);
        Enum.IsDefined((KhachLinkProfile)6).Should().BeTrue();

        // string → enum (API serialization / admin editor path)
        Enum.TryParse<KhachLinkProfile>("Priority", ignoreCase: true, out var parsed).Should().BeTrue();
        parsed.Should().Be(KhachLinkProfile.Priority);
        Enum.Parse<KhachLinkProfile>("6").Should().Be(KhachLinkProfile.Priority);

        // JSON roundtrip (stringified enum in by-domain API contract)
        var json = JsonSerializer.Serialize(KhachLinkProfile.Priority.ToString());
        json.Should().Be("\"Priority\"");
    }

    // ── T2: nav flags preset — commerce essentials preserved ─────────────────

    [Fact(DisplayName = "T2: ForProfile(Priority) → all-commerce preset; cart/orders/scan/profile true")]
    public void T2_NavFlags_Priority_Preset()
    {
        var flags = KhachLinkNavFlags.ForProfile(KhachLinkProfile.Priority);

        // Priority member vẫn là khách mua hàng — không hide commerce essentials.
        flags.ShowHome.Should().BeTrue();
        flags.ShowCart.Should().BeTrue();
        flags.ShowOrders.Should().BeTrue();
        flags.ShowScan.Should().BeTrue();
        flags.ShowProfile.Should().BeTrue();
        flags.ShowStores.Should().BeTrue();
        flags.ShowLoyaltyHistory.Should().BeTrue();
        flags.ShowRewards.Should().BeTrue();
        flags.ShowMissions.Should().BeTrue();
        flags.ShowQrClaim.Should().BeTrue();
    }

    // ── T3: layout label + icon controller description ───────────────────────

    [Fact(DisplayName = "T3: GetProfileLabel(Priority) + ProfileDescription(Priority) — no crash, nội dung đúng")]
    public void T3_Label_And_Description()
    {
        // KhachLinkLayout.GetProfileLabel — private static; invoke via reflection.
        var layoutType = typeof(VanAn.KhachLink.Components.Layout.KhachLinkLayout);
        var labelMethod = layoutType.GetMethod("GetProfileLabel",
            BindingFlags.NonPublic | BindingFlags.Static)
            ?? throw new InvalidOperationException("GetProfileLabel not found on KhachLinkLayout");
        var label = (string?)labelMethod.Invoke(null, new object?[] { KhachLinkProfile.Priority });
        label.Should().NotBeNullOrWhiteSpace();
        label!.Should().Contain("Priority");

        // PublicKhachLinkIconController.ProfileDescription — private static.
        var ctrlType = typeof(VanAn.Gateway.Controllers.PublicKhachLinkIconController);
        var descMethod = ctrlType.GetMethod("ProfileDescription",
            BindingFlags.NonPublic | BindingFlags.Static)
            ?? throw new InvalidOperationException("ProfileDescription not found on PublicKhachLinkIconController");
        var desc = (string?)descMethod.Invoke(null, new object?[] { (KhachLinkProfile?)KhachLinkProfile.Priority });
        desc.Should().NotBeNullOrWhiteSpace();
    }

    [Fact(DisplayName = "T3b: ProfileChangeDirectionHelper — Priority transitions không crash (→ Other/None)")]
    public void T3b_Onboarding_Helper_NoCrash()
    {
        // Enum mới không được crash onboarding/profile-change helper (§4.3 item 6).
        VanAn.KhachLink.Models.ProfileChangeDirectionHelper
            .Compute(KhachLinkProfile.FullCommerce, KhachLinkProfile.Priority)
            .Should().Be(VanAn.KhachLink.Models.ProfileChangeDirection.Other);
        VanAn.KhachLink.Models.ProfileChangeDirectionHelper
            .Compute(KhachLinkProfile.Priority, KhachLinkProfile.Priority)
            .Should().Be(VanAn.KhachLink.Models.ProfileChangeDirection.None);
    }
}
