using Moq;
using VanAn.CoreHub.Services.GeneralLedger;
using VanAn.Shared.Domain;

namespace VanAn.ShopERP.Tests.Components.Accounting;

/// <summary>
/// TUÂN THỦ PHÁP LÝ P0.2-Đ1 (2026-10-16): trang Sổ Cái —
/// render header TK (dư đầu kỳ/PS Nợ/PS Có/dư cuối kỳ) + dòng phát sinh.
/// </summary>
public class LedgerPageTests : ComponentTestBase
{
    private void RegisterLedgerService()
    {
        var mock = new Mock<IGeneralLedgerService>();
        mock.Setup(s => s.GetAccountsAsync(It.IsAny<TenantId>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<AccountActivityDto>
            {
                new("111", "Tiền mặt", 3_000_000, 0),
                new("511", "Doanh thu", 0, 3_000_000)
            });
        mock.Setup(s => s.GetLedgerAsync(It.IsAny<TenantId>(), It.IsAny<int>(), It.IsAny<int>(), "111", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new LedgerReportDto(
                "111",
                "Tiền mặt",
                5_000_000,
                3_000_000,
                2_000_000,
                6_000_000,
                new List<LedgerRowDto>
                {
                    new(new DateTime(2026, 7, 5), "J20260705-ABC", "Thu 7", 3_000_000, 0, 8_000_000),
                    new(new DateTime(2026, 7, 15), "J20260715-DEF", "Chi 7", 0, 2_000_000, 6_000_000)
                }));
        Services.AddSingleton(mock.Object);
    }

    [Fact]
    public void Ledger_Renders_HeaderAndRows()
    {
        // Arrange
        RegisterLedgerService();

        // Act
        var cut = RenderComponent<ShopERP.Components.Pages.Accounting.Ledger>();

        // Assert
        cut.WaitForAssertion(() => cut.Markup.Should().Contain("Sổ Cái"));
        cut.Markup.Should().Contain("Tiền mặt");
        cut.Markup.Should().Contain("Dư đầu kỳ");
        cut.Markup.Should().Contain("Dư cuối kỳ");
        cut.Markup.Should().Contain("Thu 7");
        cut.Markup.Should().Contain("Chi 7");
    }

    [Fact]
    public void Ledger_Shows_Error_WhenNoAccountSelected()
    {
        // Arrange — không có tài khoản nào
        var mock = new Mock<IGeneralLedgerService>();
        mock.Setup(s => s.GetAccountsAsync(It.IsAny<TenantId>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<AccountActivityDto>());
        Services.AddSingleton(mock.Object);

        // Act
        var cut = RenderComponent<ShopERP.Components.Pages.Accounting.Ledger>();

        // Assert
        cut.WaitForAssertion(() => cut.Markup.Should().Contain("Vui lòng chọn tài khoản"));
    }

    [Fact]
    public void Ledger_ExportExcel_DownloadsXlsx_WhenClicked()
    {
        // Arrange — nút Xuất Excel → vanAn.downloadFile với mime xlsx (Mẫu S02c1-DN).
        var mock = new Mock<IGeneralLedgerService>();
        mock.Setup(s => s.GetAccountsAsync(It.IsAny<TenantId>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<AccountActivityDto> { new("111", "Tiền mặt", 3_000_000, 0) });
        mock.Setup(s => s.GetLedgerAsync(It.IsAny<TenantId>(), It.IsAny<int>(), It.IsAny<int>(), "111", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new LedgerReportDto(
                "111", "Tiền mặt", 5_000_000, 3_000_000, 2_000_000, 6_000_000,
                new List<LedgerRowDto>
                {
                    new(new DateTime(2026, 10, 5), "J20261005-ABC", "Thu tiền", 3_000_000, 0, 8_000_000, "511")
                }));
        mock.Setup(s => s.GetTenantInfoAsync(It.IsAny<TenantId>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new TenantInfoDto("Vạn An Test", "123 Lê Lợi, Q.1"));
        mock.Setup(s => s.GetQuarterTotalsAsync(It.IsAny<TenantId>(), It.IsAny<int>(), It.IsAny<int>(), "111", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new QuarterTotalsDto(3_000_000, 2_000_000));
        Services.AddSingleton(mock.Object);

        var cut = RenderComponent<ShopERP.Components.Pages.Accounting.Ledger>();
        cut.WaitForAssertion(() => cut.Markup.Should().Contain("Xuất Excel"));

        // Act
        cut.FindAll("button").First(b => b.TextContent.Contains("Xuất Excel")).Click();

        // Assert — gọi vanAn.downloadFile với base64 + mime xlsx + tên file .xlsx
        cut.WaitForAssertion(() => JSInterop.Invocations.Should().Contain(i => i.Identifier == "vanAn.downloadFile"));
        var args = JSInterop.Invocations.First(i => i.Identifier == "vanAn.downloadFile").Arguments;
        args[1].Should().Be("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");
        args[2].ToString()!.Should().EndWith(".xlsx");
    }
    // ========== Hotfix so-cai-sign-aware (2026-12-02) ==========

    private void RegisterLedgerService511(bool isNormalCredit, decimal closing)
    {
        var mock = new Mock<IGeneralLedgerService>();
        mock.Setup(s => s.GetAccountsAsync(It.IsAny<TenantId>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<AccountActivityDto>
            {
                new("511", "Doanh thu", 0, 3_000_000)
            });
        mock.Setup(s => s.GetLedgerAsync(It.IsAny<TenantId>(), It.IsAny<int>(), It.IsAny<int>(), "511", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new LedgerReportDto(
                "511",
                "Doanh thu",
                0,
                0,
                3_000_000,
                closing,
                new List<LedgerRowDto>
                {
                    new(new DateTime(2026, 7, 5), "J20260705-ABC", "Ban hang", 0, 3_000_000, closing)
                },
                isNormalCredit));
        Services.AddSingleton(mock.Object);
    }

    [Fact]
    public void Ledger_NoAlert_ForCreditNormalAccount_WithNegativeBalance()
    {
        // Arrange — TK 511 credit-normal, dư cuối âm (dư Có) = trạng thái BÌNH THƯỜNG → không alert
        RegisterLedgerService511(isNormalCredit: true, closing: -3_000_000);

        // Act
        var cut = RenderComponent<ShopERP.Components.Pages.Accounting.Ledger>();

        // Assert — false positive gốc biến mất: không còn "ÂM SỐ DƯ" trên TK doanh thu
        cut.WaitForAssertion(() => cut.Markup.Should().Contain("Doanh thu"));
        cut.Markup.Should().NotContain("ÂM SỐ DƯ");
        cut.Markup.Should().NotContain("DƯ NỢ BẤT THƯỜNG");
    }

    [Fact]
    public void Ledger_ShowsAlert_ForCreditNormalAccount_WithPositiveBalance()
    {
        // Arrange — TK 511 credit-normal nhưng dư cuối DƯƠNG (dư Nợ) = bất thường chiều ngược
        RegisterLedgerService511(isNormalCredit: true, closing: 500_000);

        // Act
        var cut = RenderComponent<ShopERP.Components.Pages.Accounting.Ledger>();

        // Assert
        cut.WaitForAssertion(() => cut.Markup.Should().Contain("DƯ NỢ BẤT THƯỜNG"));
    }

    [Fact]
    public void Ledger_ShowsAlert_ForDebitNormalAccount_WithNegativeBalance()
    {
        // Arrange — TK 111 debit-normal, âm quỹ = bất thường thật (intent W4 gốc)
        var mock = new Mock<IGeneralLedgerService>();
        mock.Setup(s => s.GetAccountsAsync(It.IsAny<TenantId>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<AccountActivityDto> { new("111", "Tiền mặt", 0, 2_000_000) });
        mock.Setup(s => s.GetLedgerAsync(It.IsAny<TenantId>(), It.IsAny<int>(), It.IsAny<int>(), "111", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new LedgerReportDto(
                "111", "Tiền mặt", 0, 0, 2_000_000, -2_000_000,
                new List<LedgerRowDto>
                {
                    new(new DateTime(2026, 7, 5), "J20260705-ABC", "Chi vượt quỹ", 0, 2_000_000, -2_000_000)
                },
                IsNormalCredit: false));
        Services.AddSingleton(mock.Object);

        // Act
        var cut = RenderComponent<ShopERP.Components.Pages.Accounting.Ledger>();

        // Assert — âm quỹ vẫn cảnh báo đỏ đúng chuẩn TT152
        cut.WaitForAssertion(() => cut.Markup.Should().Contain("ÂM SỐ DƯ"));
    }

    [Fact]
    public void Ledger_Renders_DuNoDuCo_Columns()
    {
        // Arrange — cột số dư tách Dư Nợ/Dư Có theo pattern SubLedger/mẫu S02c1-DN
        RegisterLedgerService();

        // Act
        var cut = RenderComponent<ShopERP.Components.Pages.Accounting.Ledger>();

        // Assert
        cut.WaitForAssertion(() => cut.Markup.Should().Contain("Dư Nợ"));
        cut.Markup.Should().Contain("Dư Có");
    }
}

