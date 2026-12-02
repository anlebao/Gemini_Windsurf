using Bunit;
using VanAn.ShopERP.Components.Shared;
using VanAn.ShopERP.Modules.CustomerContext;
using Xunit;

namespace VanAn.ShopERP.Tests.Components;

/// <summary>
/// Customer Context CC-W1 — card hiển thị (SRS §7.2, §7.8):
/// empty state không dữ liệu giả; tên + mức tin cậy; đơn gần nhất; nút từ chối khách.
/// </summary>
public class CustomerContextCardTests : ComponentTestBase
{
    private static CustomerContextDto SampleDto(string confidence = "confirmed") => new()
    {
        CustomerId = Guid.NewGuid(),
        DisplayName = "Anh Hùng",
        PreferredName = "Hùng",
        Salutation = "anh",
        NameConfirmed = true,
        Tier = "Vàng",
        LoyaltyPoints = 120,
        OrderCount = 2,
        Confidence = confidence,
        RecentOrders =
        {
            new CustomerContextOrderDto
            {
                OrderId = Guid.NewGuid(),
                CreatedAt = new DateTime(2026, 12, 2, 7, 30, 0),
                TotalAmount = 50000m,
                OrderType = "TAKEAWAY",
                ItemSummaries = { "Bạc xỉu ×1 (ít đá)" }
            }
        }
    };

    [Fact(DisplayName = "CC-W1 (FR-CX-4): không có dữ liệu → empty state, không dữ liệu giả")]
    public void Empty_Context_Renders_EmptyState()
    {
        var cut = RenderComponent<CustomerContextCard>(p => p.Add(x => x.Context, (CustomerContextDto?)null));

        cut.Find("[data-testid='customer-context-empty']");
        Assert.DoesNotContain("Anh Hùng", cut.Markup);
    }

    [Fact(DisplayName = "CC-W1: hiển thị danh xưng đã xác nhận + badge")]
    public void Confirmed_Context_Shows_Name_And_Badge()
    {
        var cut = RenderComponent<CustomerContextCard>(p => p.Add(x => x.Context, SampleDto()));

        Assert.Contains("Anh Hùng", cut.Find("[data-testid='customer-context-name']").TextContent);
        Assert.Contains("Đã xác định", cut.Find("[data-testid='customer-context-confidence']").TextContent);
    }

    [Fact(DisplayName = "CC-W1 (D2): pseudonymous hiển thị 'Chưa xác định'")]
    public void Pseudonymous_Context_Shows_Unconfirmed_Badge()
    {
        var dto = SampleDto("pseudonymous");
        dto.DisplayName = "Anh/Chị";

        var cut = RenderComponent<CustomerContextCard>(p => p.Add(x => x.Context, dto));

        Assert.Contains("Chưa xác định", cut.Find("[data-testid='customer-context-confidence']").TextContent);
    }

    [Fact(DisplayName = "CC-W1 (FR-CX-2): render đơn gần nhất + món")]
    public void Context_Renders_Recent_Order_Items()
    {
        var cut = RenderComponent<CustomerContextCard>(p => p.Add(x => x.Context, SampleDto()));

        var orders = cut.Find("[data-testid='customer-context-orders']").TextContent;
        Assert.Contains("Bạc xỉu", orders);
        Assert.Contains("ít đá", orders);
    }

    [Fact(DisplayName = "CC-W1 (FR-CX-5): bấm 'Không phải khách này' → callback được gọi")]
    public void Reject_Button_Invokes_Callback()
    {
        var invoked = false;
        var cut = RenderComponent<CustomerContextCard>(p => p
            .Add(x => x.Context, SampleDto())
            .Add(x => x.OnReject, () => invoked = true));

        cut.Find("[data-testid='customer-context-reject']").Click();

        Assert.True(invoked);
    }
}
