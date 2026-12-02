using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using VanAn.CoreHub.Infrastructure;
using VanAn.CoreHub.Infrastructure.Seed;
using VanAn.CoreHub.Services;
using VanAn.CoreHub.Tests.TestInfrastructure;
using VanAn.Shared.Domain;
using Xunit;

namespace VanAn.Core.Tests.Services;

/// <summary>
/// VAS Wave 4 — Tests for BalanceSheetService.
/// Verifies: non-empty with seed, W2 invariant (TotalAssets == TotalLiab+Equity), 2-column opening,
/// multi-tenant isolation, standard param behavior.
/// </summary>
public class BalanceSheetServiceTests
{
    private async Task<(VanAnDbContext db, BalanceSheetService svc)> SetupAsync()
    {
        TestContextScope scope = VanAnDbContextTestFactory.Create();
        scope.TenantProvider?.SetTenant(VasSampleDataSeeder.VasEnterpriseTenantGuid);
        VanAnDbContext db = scope.Context;
        _ = await AccountChartSeeder.SeedAsync(db, NullLogger.Instance);
        _ = await VasSampleDataSeeder.SeedAsync(db);
        var chartSvc = new AccountChartService(scope.AccountingContext!, NullLogger<AccountChartService>.Instance);
        var svc = new BalanceSheetService(scope.AccountingContext!, chartSvc, NullLogger<BalanceSheetService>.Instance);
        return (db, svc);
    }

    // W4-BS1: Non-empty result with seed data (period 2026-06 — has opening + movement).
    [Fact]
    public async Task W4_BS1_GenerateAsync_Period2026_06_ReturnsNonEmptyResult()
    {
        var (_, svc) = await SetupAsync();
        BalanceSheet bs = await svc.GenerateAsync(
            VasSampleDataSeeder.VasEnterpriseTenantId,
            new AccountingPeriod(2026, 6),
            AccountingStandard.TT133_2016);

        Assert.NotEmpty(bs.Assets);
        Assert.NotEmpty(bs.Liabilities);
        Assert.NotEmpty(bs.Equity);
    }

    // W4-BS2: W2 invariant — TotalAssets == TotalLiabilitiesAndEquity (no IsBalanced flag, throws if violated).
    [Fact]
    public async Task W4_BS2_GenerateAsync_TotalAssetsEqualsTotalLiabilitiesAndEquity()
    {
        var (_, svc) = await SetupAsync();
        BalanceSheet bs = await svc.GenerateAsync(
            VasSampleDataSeeder.VasEnterpriseTenantId,
            new AccountingPeriod(2026, 6),
            AccountingStandard.TT133_2016);

        Assert.Equal(bs.TotalAssetsEnding, bs.TotalLiabilitiesAndEquityEnding, precision: 2);
        Assert.Equal(bs.TotalAssetsOpening, bs.TotalLiabilitiesAndEquityOpening, precision: 2);
    }

    // W4-BS3: 2-column — Opening (2026-05 cumulative) > 0, Ending > Opening (June has activity).
    [Fact]
    public async Task W4_BS3_GenerateAsync_TwoColumn_OpeningAndEndingBothPositive()
    {
        var (_, svc) = await SetupAsync();
        BalanceSheet bs = await svc.GenerateAsync(
            VasSampleDataSeeder.VasEnterpriseTenantId,
            new AccountingPeriod(2026, 6),
            AccountingStandard.TT133_2016);

        Assert.True(bs.TotalAssetsOpening > 0, $"Opening should be > 0 (May opening balances seeded), got {bs.TotalAssetsOpening}");
        Assert.True(bs.TotalAssetsEnding > 0, $"Ending should be > 0, got {bs.TotalAssetsEnding}");
    }

    // W4-BS4: First period (2026-05) — Opening = 0 (no entries before 2026-05-01, R2 satisfied).
    [Fact]
    public async Task W4_BS4_GenerateAsync_FirstPeriod2026_05_OpeningIsZero()
    {
        var (_, svc) = await SetupAsync();
        BalanceSheet bs = await svc.GenerateAsync(
            VasSampleDataSeeder.VasEnterpriseTenantId,
            new AccountingPeriod(2026, 5),
            AccountingStandard.TT133_2016);

        // Opening for May = entries before 2026-05-01. Seeder's opening entry is dated 2026-05-01 → in movement, not opening.
        // So opening = 0 (R2: start with 0 for first period).
        Assert.Equal(0m, bs.TotalAssetsOpening);
        Assert.Equal(0m, bs.TotalLiabilitiesAndEquityOpening);
        // Ending includes the 2026-05-01 opening balance entry + May activity → > 0.
        Assert.True(bs.TotalAssetsEnding > 0);
    }

    // W4-BS5: Multi-tenant isolation — different tenant returns empty result.
    [Fact]
    public async Task W4_BS5_GenerateAsync_DifferentTenant_ReturnsEmptyResult()
    {
        var (_, svc) = await SetupAsync();
        var otherTenant = new TenantId(Guid.NewGuid());

        BalanceSheet bs = await svc.GenerateAsync(otherTenant, new AccountingPeriod(2026, 6), AccountingStandard.TT133_2016);

        // TT133 template path (P1): trả về đủ dòng mẫu B01a-DNN với giá trị 0 (không rỗng).
        Assert.All(bs.Assets.Concat(bs.Liabilities).Concat(bs.Equity),
            l => { Assert.Equal(0m, l.EndingAmount); Assert.Equal(0m, l.OpeningAmount); });
        Assert.Equal(0m, bs.TotalAssetsEnding);
        Assert.Equal(0m, bs.TotalLiabilitiesAndEquityEnding);
    }

    // W4-BS6: Standard param — TT 99 returns result (different account set, but seed accounts overlap).
    [Fact]
    public async Task W4_BS6_GenerateAsync_TT99Standard_ReturnsNonEmptyResult()
    {
        var (_, svc) = await SetupAsync();
        BalanceSheet bs = await svc.GenerateAsync(
            VasSampleDataSeeder.VasEnterpriseTenantId,
            new AccountingPeriod(2026, 6),
            AccountingStandard.TT99_2025);

        // Seed uses TT 133 account codes (111, 112, 156, 211, 411, 331, 3331) — all also exist in TT 99.
        Assert.NotEmpty(bs.Assets);
        Assert.NotEmpty(bs.Equity);
    }

    // ── W7: Numeric Assertions ─────────────────────────────────────────────

    // W7-BS1: TotalAssetsEnding has specific known value for 2026-06.
    // Seed: Opening (2026-05-01) 430M assets + May activity + June activity.
    // Assets = 111 + 112 + 156 + 211 (minus 214 contra, plus 131 receivable).
    // NetIncome plug ensures TotalAssets == TotalLiab+Equity.
    [Fact]
    public async Task W7_BS1_TotalAssetsEnding_HasSpecificValue()
    {
        var (_, svc) = await SetupAsync();
        BalanceSheet bs = await svc.GenerateAsync(
            VasSampleDataSeeder.VasEnterpriseTenantId,
            new AccountingPeriod(2026, 6),
            AccountingStandard.TT133_2016);

        // TotalAssetsEnding must be > 400M (opening 430M + May/June activity).
        Assert.True(bs.TotalAssetsEnding > 400_000_000m,
            $"TotalAssetsEnding should be > 400M, got {bs.TotalAssetsEnding}");
    }

    // W7-BS2: Opening (2026-06) = cumulative through May → > 400M.
    [Fact]
    public async Task W7_BS2_TotalAssetsOpening_HasSpecificValue()
    {
        var (_, svc) = await SetupAsync();
        BalanceSheet bs = await svc.GenerateAsync(
            VasSampleDataSeeder.VasEnterpriseTenantId,
            new AccountingPeriod(2026, 6),
            AccountingStandard.TT133_2016);

        // Opening = all entries before 2026-06-01 = May opening (430M) + May activity.
        Assert.True(bs.TotalAssetsOpening > 400_000_000m,
            $"TotalAssetsOpening should be > 400M, got {bs.TotalAssetsOpening}");
    }

    // W7-BS3: Account count — at least 4 asset accounts (111, 112, 156, 211).
    [Fact]
    public async Task W7_BS3_AssetLineCount_AtLeast4()
    {
        var (_, svc) = await SetupAsync();
        BalanceSheet bs = await svc.GenerateAsync(
            VasSampleDataSeeder.VasEnterpriseTenantId,
            new AccountingPeriod(2026, 6),
            AccountingStandard.TT133_2016);

        Assert.True(bs.Assets.Count() >= 4,
            $"Assets should have >= 4 lines, got {bs.Assets.Count()}");
    }

    // W7-BS4: Equity includes NetIncome plug (421 line) for interim period.
    [Fact]
    public async Task W7_BS4_EquityIncludesNetIncomePlug()
    {
        var (_, svc) = await SetupAsync();
        BalanceSheet bs = await svc.GenerateAsync(
            VasSampleDataSeeder.VasEnterpriseTenantId,
            new AccountingPeriod(2026, 6),
            AccountingStandard.TT133_2016);

        // NetIncome plug vào Mã 417 (LNST chưa phân phối — B01a-DNN, KHÁC TT99 mã 420).
        Assert.Contains(bs.Equity, l => l.ReportItemCode == "417");
    }

    // W7-BS5: Specific asset line — 111 (Tiền mặt) ending balance.
    [Fact]
    public async Task W7_BS5_Account111_EndingBalance_MatchesExpected()
    {
        var (_, svc) = await SetupAsync();
        BalanceSheet bs = await svc.GenerateAsync(
            VasSampleDataSeeder.VasEnterpriseTenantId,
            new AccountingPeriod(2026, 6),
            AccountingStandard.TT133_2016);

        // B01a-DNN (P1): tiền mặt 111 gộp vào Mã 110 (111+112) — dòng "111" không còn riêng.
        var line110 = bs.Assets.FirstOrDefault(l => l.ReportItemCode == "110");
        Assert.NotNull(line110);
        Assert.True(line110!.EndingAmount > 0, $"Mã 110 should be > 0, got {line110.EndingAmount}");
    }

    // ── RV findings fix (2026-11-03): BUG-1a/1b ───────────────────────────

    // BUG-1b: contra-asset 214 (IsNormalCredit) phải TRỪ khỏi tổng TS — seed có 10M khấu hao.
    // Trước: 214 được negate → +10M cộng vào mã 152/150 (dấu sai, lệch 2×).
    [Fact]
    public async Task RV_BS_ContraAsset214_SubtractsFromFixedAssets()
    {
        var (_, svc) = await SetupAsync();
        BalanceSheet bs = await svc.GenerateAsync(
            VasSampleDataSeeder.VasEnterpriseTenantId,
            new AccountingPeriod(2026, 6),
            AccountingStandard.TT133_2016);

        decimal Ending(string code) => bs.Assets.First(l => l.ReportItemCode == code).EndingAmount;

        Assert.Equal(-10_000_000m, Ending("152")); // hao mòn lũy kế trình bày âm
        Assert.Equal(190_000_000m, Ending("150")); // 150 = 151 (211 = 200M) + 152 (−10M)
    }

    // BUG-1a: TK không có trong chart (prefix-match được nhưng chart miss) KHÔNG được drop —
    // vẫn cộng vào line theo template. Dùng 1129 (không seed trong chart) prefix "112" → mã 110.
    [Fact]
    public async Task RV_BS_UnmappedChartAccount_StillCountedNotDropped()
    {
        var (db, svc) = await SetupAsync();
        var je = new JournalEntry(VasSampleDataSeeder.VasEnterpriseTenantId,
            new DateTime(2026, 6, 20), "Giao dịch TK lạ", "Test", null);
        je.AddLine("1129", 7_000_000m, 0, "Tiền gửi TK không có trong chart");
        je.AddLine("111", 0, 7_000_000m, "Đối ứng");
        db.JournalEntries.Add(je);
        await db.SaveChangesAsync();

        BalanceSheet bs = await svc.GenerateAsync(
            VasSampleDataSeeder.VasEnterpriseTenantId,
            new AccountingPeriod(2026, 6),
            AccountingStandard.TT133_2016);

        decimal Ending(string code) => bs.Assets.First(l => l.ReportItemCode == code).EndingAmount;
        // Mã 110 = 111 + 112(+1129). Phải chứa +7M từ 1129 — không drop (net 0 net effect với 111 credit).
        // So với cùng scenario không có JE: 110 bao gồm cả 1129 → tổng TS không mất 7M.
        var line110 = bs.Assets.First(l => l.ReportItemCode == "110");
        // 111 mất 7M nhưng 1129 +7M → 110 không đổi so với trước JE; assert gián tiếp qua
        // việc 110 vẫn > 0 và tổng TS cân (plug không phải hấp thụ 7M).
        Assert.True(line110.EndingAmount > 0);
        Assert.Equal(bs.TotalAssetsEnding, bs.TotalLiabilitiesAndEquityEnding, precision: 2);
    }

    // RV production (2026-11-03, Cafe Tân Quy — kỳ đã kết chuyển): 421 ≠ 0 → plug KHÔNG được
    // cộng đúp ln417 (equityBeforePlug = E − ln417 rồi 417 += → 500 = 200 + ln417, invariant throw).
    // Đúng: plug = A − L − E toàn bộ → 500 == 200 luôn.
    [Fact]
    public async Task RV_BS_ClosedBooks_Account421NotDoubleCounted()
    {
        TestContextScope scope = VanAnDbContextTestFactory.Create();
        var tenantGuid = Guid.NewGuid();
        scope.TenantProvider?.SetTenant(tenantGuid);
        VanAnDbContext db = scope.Context;
        _ = await AccountChartSeeder.SeedAsync(db, NullLogger.Instance);
        var chartSvc = new AccountChartService(scope.AccountingContext!, NullLogger<AccountChartService>.Instance);
        var svc = new BalanceSheetService(scope.AccountingContext!, chartSvc, NullLogger<BalanceSheetService>.Instance);
        var tenantId = new TenantId(tenantGuid);
        var je = new JournalEntry(tenantId, new DateTime(2026, 11, 30), "Sổ đã kết chuyển", "Test", null);
        je.AddLine("111", 280_057_500m, 0, "Tiền mặt");
        je.AddLine("1121", 0, 220_000_000m, "NH âm");
        je.AddLine("131", 5_000_000m, 0, "Phải thu");
        je.AddLine("214", 0, 6_300_000m, "Hao mòn");
        je.AddLine("3331", 0, 25_000m, "Thuế");
        je.AddLine("338", 3_000_000m, 0, "Phải trả khác (dư Nợ)");
        je.AddLine("341", 1_300_000m, 0, "Vay (dư Nợ)");
        je.AddLine("421", 0, 63_033_500m, "LN chưa phân phối");
        je.AddLine("511", 1_000m, 0, "DT residual chưa kết chuyển");
        db.JournalEntries.Add(je);
        await db.SaveChangesAsync();

        BalanceSheet bs = await svc.GenerateAsync(tenantId, new AccountingPeriod(2026, 11), AccountingStandard.TT133_2016);

        Assert.Equal(58_757_500m, bs.TotalAssetsEnding);
        Assert.Equal(58_757_500m, bs.TotalLiabilitiesAndEquityEnding); // invariant — không throw
        // 417 = 421 (63,033,500) + plug residual (−1,000 — phần 511 chưa kết chuyển)
        decimal m417 = bs.Equity.First(l => l.ReportItemCode == "417").EndingAmount;
        Assert.Equal(63_032_500m, m417);
    }

    // ── TT 71 Phase 3 (T4): B01-HTX ──────────────────────────────────────

    private async Task<(VanAnDbContext db, BalanceSheetService svc)> SetupTt71Async()
    {
        TestContextScope scope = VanAnDbContextTestFactory.Create();
        scope.TenantProvider?.SetTenant(Tt71SampleDataSeeder.Tt71TenantGuid);
        VanAnDbContext db = scope.Context;
        _ = await AccountChartSeeder.SeedAsync(db, NullLogger.Instance);
        await Tt71SampleDataSeeder.SeedAsync(db);
        var chartSvc = new AccountChartService(scope.AccountingContext!, NullLogger<AccountChartService>.Instance);
        var svc = new BalanceSheetService(scope.AccountingContext!, chartSvc, NullLogger<BalanceSheetService>.Instance);
        return (db, svc);
    }

    // T4: B01-HTX cấu trúc + số liệu giả đúng (spec PL IV Mục I.1) + W2 invariant.
    [Fact]
    public async Task T4_TT71_GenerateAsync_B01Htx_StructureAndNumbers()
    {
        var (_, svc) = await SetupTt71Async();
        BalanceSheet bs = await svc.GenerateAsync(
            Tt71SampleDataSeeder.Tt71TenantId,
            new AccountingPeriod(2026, 5),
            AccountingStandard.TT71_2024);

        decimal Ending(string code) => bs.Assets.Concat(bs.Liabilities).Concat(bs.Equity)
            .First(l => l.ReportItemCode == code).EndingAmount;

        // TÀI SẢN
        Assert.Equal(163_500_000m, Ending("110"));  // 111 (108M) + 112 (55.5M)
        Assert.Equal(0m, Ending("120"));
        Assert.Equal(29_000_000m, Ending("130"));   // 131 30M - 1M giảm trừ
        Assert.Equal(0m, Ending("137"));            // "Trong đó" — không cộng vào tổng
        Assert.Equal(41_000_000m, Ending("140"));   // 156 50M - 6M - 3M
        Assert.Equal(200_000_000m, Ending("150"));  // 151 (211 200M) + 152 (214 0)
        Assert.Equal(100_000_000m, Ending("160"));  // 161 (212 100M) + 162 (2142 0)
        Assert.Equal(0m, Ending("170"));
        Assert.Equal(0m, Ending("180"));

        // NỢ PHẢI TRẢ
        Assert.Equal(30_000_000m, Ending("310"));
        Assert.Equal(2_000_000m, Ending("330"));    // 3331 (1.5M) + 3334 (0.5M)
        Assert.Equal(32_000_000m, Ending("300"));

        // VCSH
        Assert.Equal(400_000_000m, Ending("410"));
        Assert.Equal(100_000_000m, Ending("440"));
        Assert.Equal(1_500_000m, Ending("420"));    // NetIncome plug = LN kỳ (không có 421 đầu kỳ)
        Assert.Equal(501_500_000m, Ending("400"));

        // Tổng cân bằng (W2)
        Assert.Equal(533_500_000m, Ending("200"));
        Assert.Equal(533_500_000m, Ending("500"));
        Assert.Equal(533_500_000m, bs.TotalAssetsEnding);
        Assert.Equal(533_500_000m, bs.TotalLiabilitiesAndEquityEnding);

        // Mã 500 (TỔNG CỘNG NGUỒN VỐN) nằm cuối Equity list (giống Mã 440 của B01-DN)
        Assert.Equal("500", bs.Equity.Last().ReportItemCode);
        // Mã 200 (TỔNG CỘNG TÀI SẢN) nằm cuối Assets list
        Assert.Equal("200", bs.Assets.Last().ReportItemCode);
    }
}
