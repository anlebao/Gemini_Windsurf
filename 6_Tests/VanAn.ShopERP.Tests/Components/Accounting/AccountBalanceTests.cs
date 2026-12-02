using Bunit;
using Xunit;
using Moq;
using VanAn.Shared.DTOs;
using VanAn.CoreHub.Services;
using VanAn.Shared.Domain;
using FluentAssertions;

namespace VanAn.ShopERP.Tests.Components.Accounting;

public class AccountBalanceTests : ComponentTestBase
{
    [Fact]
    public void AccountBalance_ShouldRender_WhenComponentMounted()
    {
        // Act - Render component with layout
        var cut = RenderComponent<ShopERP.Components.Pages.Accounting.AccountBalance>();

        // Assert - Verify component renders
        cut.Markup.Should().Contain("Số Dư Tài Khoản");
    }

    [Fact]
    public void AccountBalance_ShouldHaveServiceRegistered_WhenComponentMounted()
    {
        // Arrange
        var mockService = new Mock<IAccountingService>();
        Services.AddSingleton(mockService.Object);

        // Act
        var cut = RenderComponent<ShopERP.Components.Pages.Accounting.AccountBalance>();

        // Assert - Component renders without errors, service is available
        cut.Markup.Should().NotBeNullOrEmpty();
    }
    // ========== Terminology fix (2026-12-02): trang này hiển thị PHÁT SINH THUẦN THÁNG
    // theo TK, không phải số dư — dấu âm có nghĩa (reversal/giảm trừ vượt phát sinh thuận),
    // KHÔNG phải false-positive như số dư TK credit-normal trên Sổ Cái/Sổ Chi Tiết.

    private void RegisterEntries(params AccountingEntryDto[] entries)
    {
        var mock = new Mock<IAccountingService>();
        mock.Setup(s => s.GetEntriesByTenantAndPeriodAsync(It.IsAny<TenantId>(), It.IsAny<AccountingPeriod>()))
            .ReturnsAsync(entries.ToList());
        Services.AddSingleton(mock.Object);
    }

    private static AccountingEntryDto MakeEntry(string accountCode, decimal amount, AccountingEntryType type) =>
        new()
        {
            Id = Guid.NewGuid(),
            TenantId = Guid.NewGuid(),
            AccountCode = accountCode,
            Amount = amount,
            EntryType = type,
            Description = "test",
            PeriodYear = DateTime.Now.Year,
            PeriodMonth = DateTime.Now.Month,
        };

    [Fact]
    public void AccountBalance_ColumnTitle_IsPhatSinhThuan_NotSoDu()
    {
        // Arrange
        RegisterEntries(MakeEntry("511", 3_000_000, AccountingEntryType.Revenue));

        // Act
        var cut = RenderComponent<ShopERP.Components.Pages.Accounting.AccountBalance>();

        // Assert — cột chi tiết theo TK phải gọi đúng tên: đây là phát sinh thuần trong tháng
        cut.WaitForAssertion(() => cut.Markup.Should().Contain("Phát Sinh Thuần"));
    }

    [Fact]
    public void AccountBalance_NegativeNetMovement_DisplaysSign_AndAlertsWithCorrectTerminology()
    {
        // Arrange — tháng có reversal vượt phát sinh: 511 net = 3tr - 5tr = -2tr (CÓ NGHĨA, không phải bug)
        var reversal = MakeEntry("511", -5_000_000, AccountingEntryType.Revenue);
        reversal.ReversalEntryId = Guid.NewGuid();
        RegisterEntries(
            MakeEntry("511", 3_000_000, AccountingEntryType.Revenue),
            reversal);

        // Act
        var cut = RenderComponent<ShopERP.Components.Pages.Accounting.AccountBalance>();

        // Assert — dấu âm GIỮ NGUYÊN (thông tin đúng), alert dùng thuật ngữ "phát sinh thuần âm"
        // chứ không gọi sai là "số dư âm"
        cut.WaitForAssertion(() => cut.Markup.Should().Contain("-2.000.000"));
        cut.Markup.Should().Contain("phát sinh thuần âm");
        cut.Markup.Should().NotContain("số dư âm");
    }

    [Fact]
    public void AccountBalance_PositiveMonth_NoAlert()
    {
        // Arrange — tháng bình thường: không có phát sinh thuần âm
        RegisterEntries(MakeEntry("511", 3_000_000, AccountingEntryType.Revenue));

        // Act
        var cut = RenderComponent<ShopERP.Components.Pages.Accounting.AccountBalance>();

        // Assert
        cut.WaitForAssertion(() => cut.Markup.Should().Contain("Chi Tiết Theo Tài Khoản"));
        cut.Markup.Should().NotContain("phát sinh thuần âm");
        cut.Markup.Should().NotContain("số dư âm");
    }
}

