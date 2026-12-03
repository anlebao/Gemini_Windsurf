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

    [Fact(DisplayName = "CC-W3 (INV-03): Constraint hiển thị ĐẦU và chữ đỏ, trước gợi ý")]
    public void Constraints_Render_First_And_Red()
    {
        var dto = SampleDto();
        dto.Labels.Add(new CustomerContextLabelDto
        {
            Id = Guid.NewGuid(), Kind = "Constraint", Label = "không sữa",
            Evidence = "4/5 đơn", Status = "Confirmed", ProposedBy = "Rule"
        });
        dto.Recommendations.Add(new CustomerContextRecommendationDto
        {
            Type = "repeat", Text = "Bạc xỉu ×1", Reason = "Đơn gần nhất"
        });

        var cut = RenderComponent<CustomerContextCard>(p => p.Add(x => x.Context, dto));

        var constraints = cut.Find("[data-testid='customer-context-constraints']");
        Assert.Contains("KHÔNG DÙNG", constraints.TextContent);
        Assert.Contains("không sữa", constraints.TextContent);
        Assert.Contains("alert-danger", constraints.ClassName ?? constraints.GetAttribute("class") ?? "");

        // DOM order: ràng buộc phải xuất hiện trước gợi ý
        var markup = cut.Markup;
        Assert.True(markup.IndexOf("customer-context-constraints", StringComparison.Ordinal)
                    < markup.IndexOf("customer-context-recommendations", StringComparison.Ordinal));
    }

    [Fact(DisplayName = "CC-W3 (INV-09): nhãn Proposed có Đúng/Sai và gọi callback")]
    public void Proposed_Label_Buttons_Invoke_Callbacks()
    {
        var dto = SampleDto();
        var labelId = Guid.NewGuid();
        dto.Labels.Add(new CustomerContextLabelDto
        {
            Id = labelId, Kind = "Like", Label = "ít đá",
            Evidence = "3/5 đơn", Status = "Proposed", ProposedBy = "Rule"
        });

        Guid? confirmed = null;
        var cut = RenderComponent<CustomerContextCard>(p => p
            .Add(x => x.Context, dto)
            .Add(x => x.OnConfirmLabel, (Guid id) => confirmed = id));

        var proposed = cut.Find("[data-testid='customer-context-proposed-labels']");
        Assert.Contains("ít đá", proposed.TextContent);

        proposed.QuerySelectorAll("button").First(b => b.TextContent.Contains("Đúng")).Click();

        Assert.Equal(labelId, confirmed);
    }

    [Fact(DisplayName = "CC-W3 (INV-04): gợi ý luôn kèm lý do; sự cố hiển thị trạng thái")]
    public void Recommendations_Show_Reason_And_Incidents_Status()
    {
        var dto = SampleDto();
        dto.Recommendations.Add(new CustomerContextRecommendationDto
        {
            Type = "preference", Text = "Pha ít đá", Reason = "Đã xác nhận 01/12"
        });
        dto.Incidents.Add(new CustomerContextIncidentDto
        {
            Id = Guid.NewGuid(), Category = "WaitTime", Severity = "Medium",
            Description = "Đợi 20 phút", OpenedAt = DateTime.UtcNow.AddDays(-3)
        });

        var cut = RenderComponent<CustomerContextCard>(p => p.Add(x => x.Context, dto));

        var recs = cut.Find("[data-testid='customer-context-recommendations']").TextContent;
        Assert.Contains("Pha ít đá", recs);
        Assert.Contains("Đã xác nhận 01/12", recs);

        var incidents = cut.Find("[data-testid='customer-context-incidents']").TextContent;
        Assert.Contains("Đợi 20 phút", incidents);
        Assert.Contains("chưa xử lý", incidents);
    }
}
