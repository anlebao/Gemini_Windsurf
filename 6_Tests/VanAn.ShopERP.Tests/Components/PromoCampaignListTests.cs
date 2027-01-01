using VanAn.CoreHub.Domain.Repositories;
using VanAn.Shared.Domain;
using VanAn.Shared.Services;
using VanAn.ShopERP.Components.Pages.Admin;

namespace VanAn.ShopERP.Tests.Components;

/// <summary>
/// CRM-3 (master plan D5): expanded campaign row — recipient name links to
/// /admin/customers/{id}; performance line (GetCampaignPerformanceAsync, loaded once
/// per expand + cached) shows "Đã gửi X/Y · Z khách quay lại trong 7 ngày (P%)".
/// </summary>
public class PromoCampaignListTests : ComponentTestBase
{
    private static readonly Guid TenantGuid = Guid.Parse("00000000-0000-0000-0000-000000000001");

    private sealed record Fixture(
        Mock<IPromoCampaignService> Promo,
        PromoCampaign Campaign,
        Guid CustomerId,
        string CustomerName);

    private Fixture Setup(
        IReadOnlyList<PromoCampaignRecipient>? recipients = null,
        CampaignPerformance? perf = null)
    {
        var tenantId = new TenantId(TenantGuid);
        var customerId = Guid.NewGuid();
        const string customerName = "Nguyễn Văn A";

        var campaign = new PromoCampaign(tenantId, "Khuyến mãi tháng 1", "Giảm 20% toàn bộ menu", null, 3, null);
        campaign.MarkCompleted(); // Completed → no auto-refresh timer in tests

        var rows = recipients ?? new List<PromoCampaignRecipient>
        {
            new(tenantId, campaign.Id, customerId)
        };
        foreach (var r in rows) r.MarkSent();

        var promo = new Mock<IPromoCampaignService>();
        promo.Setup(s => s.GetCampaignsAsync(It.IsAny<int>(), It.IsAny<int>()))
            .ReturnsAsync(new List<PromoCampaign> { campaign });
        promo.Setup(s => s.GetRecipientsAsync(campaign.Id, It.IsAny<int>(), It.IsAny<int>()))
            .ReturnsAsync(rows);
        promo.Setup(s => s.GetCampaignPerformanceAsync(campaign.Id))
            .ReturnsAsync(perf ?? new CampaignPerformance(Total: 4, Sent: 4, Failed: 1, Pending: 0, ReturnedWithin7d: 2));
        Services.AddSingleton(promo.Object);

        var customers = new Mock<ICustomerRepository>();
        customers.Setup(r => r.GetByIdAsync(It.IsAny<Guid>()))
            .ReturnsAsync((Guid id) => id == customerId
                ? new Customer(tenantId, customerName, "0901234567")
                : null);
        Services.AddSingleton(customers.Object);

        return new Fixture(promo, campaign, customerId, customerName);
    }

    private static void Expand(IRenderedComponent<PromoCampaignList> cut)
    {
        cut.WaitForAssertion(() => cut.FindAll("button").Should().NotBeEmpty());
        cut.FindAll("button").First(b => b.TextContent.Contains("Chi tiết")).Click();
    }

    [Fact(DisplayName = "CRM-3: tên người nhận là link tới /admin/customers/{id}")]
    public void Expanded_Recipient_Name_Links_To_Customer360()
    {
        var f = Setup();
        var cut = RenderComponent<PromoCampaignList>();

        Expand(cut);

        cut.WaitForAssertion(() =>
        {
            var link = cut.Find($"a[href='/admin/customers/{f.CustomerId}']");
            link.TextContent.Trim().Should().Be(f.CustomerName);
        });
    }

    [Fact(DisplayName = "CRM-3: dòng hiệu quả chiến dịch hiển thị Đã gửi X/Y + % quay lại + số lỗi")]
    public void Expanded_Renders_Campaign_Performance_Line()
    {
        var f = Setup();
        var cut = RenderComponent<PromoCampaignList>();

        Expand(cut);

        cut.WaitForAssertion(() =>
        {
            var perf = cut.Find("[data-testid='campaign-perf']");
            perf.TextContent.Should().Contain("Đã gửi 4/4");
            perf.TextContent.Should().Contain("2 khách quay lại trong 7 ngày (50%)");
            perf.TextContent.Should().Contain("1 lỗi");
        });
        f.Promo.Verify(s => s.GetCampaignPerformanceAsync(f.Campaign.Id), Times.Once);
    }

    [Fact(DisplayName = "CRM-3: performance được cache — collapse + expand lại không gọi service lần 2")]
    public void Performance_Is_Cached_Per_Campaign()
    {
        var f = Setup();
        var cut = RenderComponent<PromoCampaignList>();

        Expand(cut);
        cut.WaitForAssertion(() => cut.Find("[data-testid='campaign-perf']"));

        // Collapse + re-expand — cache hit, no second service call
        cut.FindAll("button").First(b => b.TextContent.Contains("Chi tiết")).Click();
        cut.FindAll("button").First(b => b.TextContent.Contains("Chi tiết")).Click();

        cut.WaitForAssertion(() => cut.Find("[data-testid='campaign-perf']"));
        f.Promo.Verify(s => s.GetCampaignPerformanceAsync(f.Campaign.Id), Times.Once);
    }

    [Fact(DisplayName = "CRM-3: Sent == 0 → pct 0% (guard chia cho 0), không hiện số lỗi khi Failed == 0")]
    public void Performance_Guards_Zero_Sent()
    {
        var f = Setup(perf: new CampaignPerformance(Total: 3, Sent: 0, Failed: 0, Pending: 3, ReturnedWithin7d: 0));
        var cut = RenderComponent<PromoCampaignList>();

        Expand(cut);

        cut.WaitForAssertion(() =>
        {
            var perf = cut.Find("[data-testid='campaign-perf']");
            perf.TextContent.Should().Contain("Đã gửi 0/3");
            perf.TextContent.Should().Contain("(0%)");
            perf.TextContent.Should().NotContain("lỗi");
        });
    }
}
