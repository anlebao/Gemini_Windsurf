using Moq;
using VanAn.CoreHub.Services.GeneralLedger;
using VanAn.Shared.Domain;

namespace VanAn.ShopERP.Tests.Components.Accounting;

/// <summary>
/// TUÂN THỦ PHÁP LÝ P0.2-Đ2 (W2, 2026-10-17): trang Sổ Chi Tiết TK —
/// render header TK + đối tượng (dư đầu kỳ/PS Nợ/PS Có/dư cuối kỳ) + dòng phát sinh + dropdown đối tượng.
/// </summary>
public class SubLedgerPageTests : ComponentTestBase
{
    private void RegisterSubLedgerService()
    {
        var mock = new Mock<IGeneralLedgerService>();
        mock.Setup(s => s.GetAccountsAsync(It.IsAny<TenantId>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<AccountActivityDto>
            {
                new("131", "Phải thu khách hàng", 5_000_000, 2_000_000),
                new("111", "Tiền mặt", 3_000_000, 0)
            });
        mock.Setup(s => s.GetSubLedgerDoiTuongAsync(It.IsAny<TenantId>(), It.IsAny<int>(), It.IsAny<int>(), "131", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<string> { "Khách A", "Khách B" });
        mock.Setup(s => s.GetSubLedgerAsync(It.IsAny<TenantId>(), It.IsAny<int>(), It.IsAny<int>(), "131", It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SubLedgerReportDto(
                "131",
                "Phải thu khách hàng",
                null,
                3_000_000,
                5_000_000,
                2_000_000,
                6_000_000,
                new List<SubLedgerRowDto>
                {
                    new(new DateTime(2026, 7, 5), "PT-001", "Bán chịu — Khách A", null, "Khách A", 5_000_000, 0, 8_000_000),
                    new(new DateTime(2026, 7, 10), "PT-002", "Thu tiền khách trả nợ — Khách A", null, "Khách A", 0, 2_000_000, 6_000_000)
                }));
        Services.AddSingleton(mock.Object);
    }

    [Fact]
    public void SubLedger_Renders_HeaderRowsAndDoiTuongDropdown()
    {
        // Arrange
        RegisterSubLedgerService();

        // Act
        var cut = RenderComponent<ShopERP.Components.Pages.Accounting.SubLedger>();

        // Assert
        cut.WaitForAssertion(() => cut.Markup.Should().Contain("Sổ Chi Tiết"));
        cut.Markup.Should().Contain("Phải thu khách hàng");
        cut.Markup.Should().Contain("Dư đầu kỳ");
        cut.Markup.Should().Contain("Dư cuối kỳ");
        cut.Markup.Should().Contain("Bán chịu — Khách A");
        cut.Markup.Should().Contain("Khách B"); // đối tượng dropdown
        cut.Markup.Should().Contain("Đối tượng");
    }

    [Fact]
    public void SubLedger_Shows_Error_WhenNoAccountSelected()
    {
        // Arrange — không có tài khoản nào
        var mock = new Mock<IGeneralLedgerService>();
        mock.Setup(s => s.GetAccountsAsync(It.IsAny<TenantId>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<AccountActivityDto>());
        Services.AddSingleton(mock.Object);

        // Act
        var cut = RenderComponent<ShopERP.Components.Pages.Accounting.SubLedger>();

        // Assert
        cut.WaitForAssertion(() => cut.Markup.Should().Contain("Vui lòng chọn tài khoản"));
    }

    [Fact]
    public void SubLedger_ExportExcel_DownloadsXlsx_WhenClicked()
    {
        // Arrange — nút Xuất Excel → vanAn.downloadFile với mime xlsx (Mẫu S38-DN).
        var mock = new Mock<IGeneralLedgerService>();
        mock.Setup(s => s.GetAccountsAsync(It.IsAny<TenantId>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<AccountActivityDto> { new("131", "Phải thu khách hàng", 5_000_000, 0) });
        mock.Setup(s => s.GetSubLedgerDoiTuongAsync(It.IsAny<TenantId>(), It.IsAny<int>(), It.IsAny<int>(), "131", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<string>());
        mock.Setup(s => s.GetSubLedgerAsync(It.IsAny<TenantId>(), It.IsAny<int>(), It.IsAny<int>(), "131", It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SubLedgerReportDto(
                "131", "Phải thu khách hàng", null, 0, 5_000_000, 0, 5_000_000,
                new List<SubLedgerRowDto>
                {
                    new(new DateTime(2026, 10, 5), "PT-001", "Bán chịu — Khách A", null, "Khách A", 5_000_000, 0, 5_000_000)
                }));
        mock.Setup(s => s.GetTenantInfoAsync(It.IsAny<TenantId>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new TenantInfoDto("Vạn An Test", "123 Lê Lợi, Q.1"));
        Services.AddSingleton(mock.Object);

        var cut = RenderComponent<ShopERP.Components.Pages.Accounting.SubLedger>();
        cut.WaitForAssertion(() => cut.Markup.Should().Contain("Xuất Excel"));

        // Act
        cut.FindAll("button").First(b => b.TextContent.Contains("Xuất Excel")).Click();

        // Assert — gọi vanAn.downloadFile với base64 + mime xlsx + tên file .xlsx
        cut.WaitForAssertion(() => JSInterop.Invocations.Should().Contain(i => i.Identifier == "vanAn.downloadFile"));
        var args = JSInterop.Invocations.First(i => i.Identifier == "vanAn.downloadFile").Arguments;
        args[1].Should().Be("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");
        args[2].ToString()!.Should().EndWith(".xlsx");
    }
    // ========== Sign-aware balance fix (2026-12-02 — cùng bug class Ledger hotfix) ==========

    private void RegisterSubLedgerService511(bool isNormalCredit, decimal opening, decimal closing)
    {
        var mock = new Mock<IGeneralLedgerService>();
        mock.Setup(s => s.GetAccountsAsync(It.IsAny<TenantId>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<AccountActivityDto>
            {
                new("511", "Doanh thu", 0, 3_000_000)
            });
        mock.Setup(s => s.GetSubLedgerDoiTuongAsync(It.IsAny<TenantId>(), It.IsAny<int>(), It.IsAny<int>(), "511", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<string>());
        mock.Setup(s => s.GetSubLedgerAsync(It.IsAny<TenantId>(), It.IsAny<int>(), It.IsAny<int>(), "511", It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SubLedgerReportDto(
                "511",
                "Doanh thu",
                null,
                opening,
                0,
                3_000_000,
                closing,
                new List<SubLedgerRowDto>
                {
                    new(new DateTime(2026, 10, 5), "J20261005-ABC", "Ban hang", null, null, 0, 3_000_000, closing)
                },
                isNormalCredit));
        Services.AddSingleton(mock.Object);
    }

    [Fact]
    public void SubLedger_NoRawNegative_ForCreditNormal511_WithCreditBalance()
    {
        // Arrange — TK 511 credit-normal dư Có (âm raw) — production RV evidence "-3.977.000"
        RegisterSubLedgerService511(isNormalCredit: true, opening: -3_977_000, closing: -5_000_000);

        // Act
        var cut = RenderComponent<ShopERP.Components.Pages.Accounting.SubLedger>();

        // Assert — summary hiển thị magnitude + bên dư, KHÔNG số âm raw
        cut.WaitForAssertion(() => cut.Markup.Should().Contain("Doanh thu"));
        cut.Markup.Should().NotContain("-3.977.000");
        cut.Markup.Should().NotContain("-5.000.000");
        cut.Markup.Should().Contain("(dư Có)");
        // không alert false-positive âm quỹ trên TK dư Có
        cut.Markup.Should().NotContain("ÂM SỐ DƯ");
    }

    [Fact]
    public void SubLedger_ShowsAbnormalAlert_ForCreditNormal511_WithDebitBalance()
    {
        // Arrange — TK 511 credit-normal nhưng dư cuối DƯƠNG = bất thường chiều ngược
        RegisterSubLedgerService511(isNormalCredit: true, opening: 0, closing: 500_000);

        // Act
        var cut = RenderComponent<ShopERP.Components.Pages.Accounting.SubLedger>();

        // Assert
        cut.WaitForAssertion(() => cut.Markup.Should().Contain("DƯ NỢ BẤT THƯỜNG"));
    }

    [Fact]
    public void SubLedger_ShowsAmQuyAlert_ForDebitNormal131_WithNegativeBalance()
    {
        // Arrange — TK 131 debit-normal âm = bất thường thật (khách trả vượt nợ)
        var mock = new Mock<IGeneralLedgerService>();
        mock.Setup(s => s.GetAccountsAsync(It.IsAny<TenantId>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<AccountActivityDto> { new("131", "Phải thu KH", 0, 2_000_000) });
        mock.Setup(s => s.GetSubLedgerDoiTuongAsync(It.IsAny<TenantId>(), It.IsAny<int>(), It.IsAny<int>(), "131", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<string>());
        mock.Setup(s => s.GetSubLedgerAsync(It.IsAny<TenantId>(), It.IsAny<int>(), It.IsAny<int>(), "131", It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SubLedgerReportDto(
                "131", "Phải thu KH", null, 0, 0, 2_000_000, -2_000_000,
                new List<SubLedgerRowDto>
                {
                    new(new DateTime(2026, 10, 5), "PT-001", "Thu vượt nợ", null, "Khách A", 0, 2_000_000, -2_000_000)
                },
                IsNormalCredit: false));
        Services.AddSingleton(mock.Object);

        // Act
        var cut = RenderComponent<ShopERP.Components.Pages.Accounting.SubLedger>();

        // Assert — âm vẫn cảnh báo trên TK debit-normal (intent W4 gốc)
        cut.WaitForAssertion(() => cut.Markup.Should().Contain("ÂM SỐ DƯ"));
    }
}

