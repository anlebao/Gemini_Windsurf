using VanAn.UI.Platform.Components.Atomic;
using Xunit;

namespace VanAn.ShopERP.Tests.Components;

/// <summary>
/// PR2E T19 (task_pr2e §6): VanAnVIPRankBadge bUnit — render đúng nhãn hạng +
/// ẩn khi tenant chưa cấu hình (Rank null/None/không hợp lệ).
/// </summary>
public class VIPRankBadgeTests : ComponentTestBase
{
    [Fact(DisplayName = "T19a: rank hợp lệ → badge hiện nhãn tiếng Việt + variant class")]
    public void T19a_ValidRank_Renders()
    {
        var cut = RenderComponent<VanAnVIPRankBadge>(p => p.Add(c => c.Rank, "Gold"));
        var badge = cut.Find("[data-testid='vip-rank-badge']");
        Assert.Contains("VIP Vàng", badge.TextContent);
        Assert.Contains("vanan-vip-badge--gold", badge.ClassList);
    }

    [Theory(DisplayName = "T19b: Silver/Platinum render nhãn đúng")]
    [InlineData("Silver", "VIP Bạc", "vanan-vip-badge--silver")]
    [InlineData("Platinum", "VIP Bạch Kim", "vanan-vip-badge--platinum")]
    public void T19b_Ranks(string rank, string label, string cls)
    {
        var cut = RenderComponent<VanAnVIPRankBadge>(p => p.Add(c => c.Rank, rank));
        var badge = cut.Find("[data-testid='vip-rank-badge']");
        Assert.Contains(label, badge.TextContent);
        Assert.Contains(cls, badge.ClassList);
    }

    [Theory(DisplayName = "T19c: tenant chưa cấu hình / rank rỗng/None → ẩn section (không render)")]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("None")]
    [InlineData("Diamond")]
    public void T19c_NoConfig_Hidden(string? rank)
    {
        var cut = RenderComponent<VanAnVIPRankBadge>(p => p.Add(c => c.Rank, rank));
        Assert.Empty(cut.FindAll("[data-testid='vip-rank-badge']"));
    }
}
