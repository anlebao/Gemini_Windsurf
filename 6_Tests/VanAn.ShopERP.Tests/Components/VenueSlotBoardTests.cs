using Moq;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Common;
using VanAn.ShopERP.Components.Pages.POS;
using VanAn.ShopERP.Services;
using Xunit;

namespace VanAn.ShopERP.Tests.Components;

/// <summary>
/// VS2 T6 (board phần): /pos/tables render badge đúng 3 trạng thái +
/// nhóm "Chưa gán" cho SlotCode chưa đăng ký.
/// </summary>
public class VenueSlotBoardTests : ComponentTestBase
{
    private static readonly TenantId T = new(Guid.Parse("00000000-0000-0000-0000-000000000001"));

    private Mock<IVenueSlotService> RegisterBoard(VenueSlotBoardResult board)
    {
        var mock = new Mock<IVenueSlotService>();
        mock.Setup(s => s.GetStatusBoardAsync(It.IsAny<CancellationToken>())).ReturnsAsync(board);
        Services.AddSingleton(mock.Object);
        return mock;
    }

    private static VenueSlotStatusDto Dto(string code, string? label = null,
        VenueSlotTier tier = VenueSlotTier.Normal, bool occupied = false,
        int count = 0, decimal total = 0m, bool unpaid = false)
        => new(VenueSlot.Create(T, code, label, tier), occupied, count, total, unpaid,
               occupied ? DateTime.UtcNow.AddMinutes(-25) : null);

    [Fact]
    public void Board_RendersFreeOccupiedUnpaidBadges()
    {
        var board = new VenueSlotBoardResult(
            [Dto("B1", tier: VenueSlotTier.VIP, occupied: true, count: 2, total: 150_000m, unpaid: true),
             Dto("B2")],
            []);
        RegisterBoard(board);

        var cut = RenderComponent<Tables>();

        cut.WaitForAssertion(() =>
        {
            Assert.NotNull(cut.Find("[data-testid='slot-card-B1']"));
            Assert.NotNull(cut.Find("[data-testid='slot-unpaid-B1']"));
            Assert.NotNull(cut.Find("[data-testid='slot-free-B2']"));
        });
        Assert.Contains("VIP", cut.Markup);
        Assert.Contains("2 đơn", cut.Markup);
    }

    [Fact]
    public void Board_RendersUnassignedGroup_ForUnregisteredSlotCode()
    {
        var board = new VenueSlotBoardResult(
            [Dto("B1")],
            [new UnassignedSlotGroup("ZZ9", 1, 50_000m, true)]);
        RegisterBoard(board);

        var cut = RenderComponent<Tables>();

        cut.WaitForAssertion(() => Assert.NotNull(cut.Find("[data-testid='unassigned-ZZ9']")));
        Assert.Contains("Chưa gán", cut.Markup);
    }
}
