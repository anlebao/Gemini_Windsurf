using Microsoft.Extensions.Logging.Abstractions;
using VanAn.CoreHub.Infrastructure;
using VanAn.CoreHub.Services.Cooperative;
using VanAn.CoreHub.Tests.TestInfrastructure;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Aggregates.CooperativeEconomicAggregate;
using VanAn.Shared.Domain.Aggregates.MembershipAggregate;
using Xunit;
using TenantAggregate = VanAn.Shared.Domain.Aggregates.TenantAggregate.Tenant;

namespace VanAn.Core.Tests.Cooperatives;

/// <summary>
/// CEE CE-2.2 (2026-12-21): TDD cho PatronageReport (computed) + HtxCommonFund.
/// Đ86.3a: patronage pool CHỈ OfficialMember; LinkedCapital → chỉ capital pool (CE-3);
/// non-contributing không xuất hiện. Đ4.9 usage / Đ4.10 labor · Đ84/Đ87.1 quỹ theo nguồn.
/// </summary>
public class PatronageFundTests
{
    // ══════════════ Domain: HtxCommonFund + FundEntry ══════════════

    [Fact]
    public void Fund_AddEntry_AppendsAndDerivesBalance()
    {
        var fund = HtxCommonFund.Create(new TenantId(Guid.NewGuid()));
        fund.AddEntry("2026-Q4", FundEntrySource.InternalIncomeTrich, 10_000_000m, "NQ-01", null, Guid.NewGuid());
        fund.AddEntry("2026-Q4", FundEntrySource.Donation, 2_000_000m, "Biên lai", "BL-01", Guid.NewGuid());
        fund.AddEntry("2026-Q4", FundEntrySource.Usage, -3_000_000m, "Chi quỹ", "PC-01", Guid.NewGuid());

        Assert.Equal(3, fund.Entries.Count);
        Assert.Equal(9_000_000m, fund.Balance);
    }

    [Fact]
    public void Fund_AddEntry_ZeroAmount_Throws()
    {
        var fund = HtxCommonFund.Create(new TenantId(Guid.NewGuid()));
        Assert.Throws<ArgumentException>(() =>
            fund.AddEntry("2026-Q4", FundEntrySource.Donation, 0m, "x", null, Guid.NewGuid()));
    }

    [Fact]
    public void Fund_AddEntry_InflowNegative_Throws()
    {
        var fund = HtxCommonFund.Create(new TenantId(Guid.NewGuid()));
        // Trích vào phải dương — chỉ Usage được âm
        Assert.Throws<ArgumentException>(() =>
            fund.AddEntry("2026-Q4", FundEntrySource.InternalIncomeTrich, -5m, "x", null, Guid.NewGuid()));
    }

    [Fact]
    public void Fund_DissolutionDisposition_Metadata()
    {
        var fund = HtxCommonFund.Create(new TenantId(Guid.NewGuid()));
        fund.SetDissolutionDisposition("Theo nghị quyết giải thể NQ-07 (Đ101)");
        Assert.Contains("NQ-07", fund.DissolutionDisposition);
    }

    // ══════════════ Helpers ══════════════

    private static async Task<(VanAnDbContext db, TenantId htxId)> SeedHtxAsync(TestContextScope scope)
    {
        VanAnDbContext db = scope.Context;
        var htxId = new TenantId(Guid.NewGuid());
        var htx = TenantAggregate.CreateCompany(htxId, "HTX Test");
        htx.MarkAsHtx();
        db.Tenants.Add(htx);
        db.HtxProfiles.Add(HtxProfile.Create(htxId, "v1.0", "v1.0"));
        await db.SaveChangesAsync();
        return (db, htxId);
    }

    private static Customer SeedCustomer(VanAnDbContext db, TenantId htxId, string phone)
    {
        var c = new Customer(htxId, "Member Buyer", phone);
        db.Customers.Add(c);
        return c;
    }

    private static Member SeedMember(VanAnDbContext db, TenantId htxId,
        MembershipType type, Guid customerId, string memberNumber)
    {
        var m = Member.CreateActive(htxId, memberNumber, type, memberCustomerId: customerId);
        db.Members.Add(m);
        return m;
    }

    /// <summary>Order + classification INTERNAL latest cho member (giả lập kết quả CE-2.1).</summary>
    private static void SeedInternalOrder(VanAnDbContext db, TenantId htxId,
        Guid customerId, Guid memberId, decimal amount, DateTime orderDate, Guid classifierUser)
    {
        var order = Order.Create(Guid.NewGuid(), htxId, customerId, new List<OrderItem>());
        typeof(Order).GetProperty(nameof(Order.OrderDate))!.SetValue(order, orderDate);
        db.Orders.Add(order);
        db.TransactionClassifications.Add(TransactionClassification.Create(
            htxId, ClassificationSourceType.Order, order.Id,
            TransactionLabel.Internal, amount, amount, 0m,
            customerId, memberId, "MBR:test", "cee-2.1@default", classifierUser));
    }

    private static void SeedCommission(VanAnDbContext db, TenantId htxId,
        Guid salesmanCustomerId, decimal gross, DateTime finalizedAt)
    {
        var entry = new CommissionLedgerEntry(
            htxId, CommissionSourceType.Order, salesmanCustomerId,
            "{}", baseAmount: gross * 10, grossCommissionAmount: gross,
            taxWithheldAmount: 0, netCommissionAmount: gross);
        entry.MarkEarned();
        typeof(CommissionLedgerEntry).GetProperty(nameof(CommissionLedgerEntry.FinalizedAt))!
            .SetValue(entry, finalizedAt);
        db.CommissionLedgerEntries.Add(entry);
    }

    private static PatronageService NewPatronageSvc(VanAnDbContext db) =>
        new(db, new DistributionResolutionService(db,
            NullLogger<DistributionResolutionService>.Instance),
            NullLogger<PatronageService>.Instance);

    private static HtxFundService NewFundSvc(VanAnDbContext db) =>
        new(db, NullLogger<HtxFundService>.Instance);

    // ══════════════ Patronage compute ══════════════

    [Fact]
    public async Task Compute_TwoOfficialMembers_CorrectWeightedShares()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var (db, htxId) = await SeedHtxAsync(scope);
        var admin = Guid.NewGuid();
        var from = new DateTime(2026, 10, 1);
        var to = new DateTime(2027, 1, 1);

        // Member A: usage 30tr + labor 10tr · Member B: usage 10tr + labor 30tr
        var cA = SeedCustomer(db, htxId, "0901111111");
        var mA = SeedMember(db, htxId, MembershipType.OfficialMember, cA.Id, "MEM-test-0000A1");
        var cB = SeedCustomer(db, htxId, "0902222222");
        var mB = SeedMember(db, htxId, MembershipType.OfficialMember, cB.Id, "MEM-test-0000B2");
        SeedInternalOrder(db, htxId, cA.Id, mA.Id, 30_000_000m, new DateTime(2026, 11, 1), admin);
        SeedInternalOrder(db, htxId, cB.Id, mB.Id, 10_000_000m, new DateTime(2026, 11, 2), admin);
        SeedCommission(db, htxId, cA.Id, 10_000_000m, new DateTime(2026, 11, 15));
        SeedCommission(db, htxId, cB.Id, 30_000_000m, new DateTime(2026, 11, 16));
        await db.SaveChangesAsync();

        var svc = NewPatronageSvc(db);
        var report = await svc.ComputeAsync(htxId.Value, from, to);

        Assert.Equal(2, report.Rows.Count);
        var rowA = report.Rows.Single(r => r.MemberId == mA.Id);
        var rowB = report.Rows.Single(r => r.MemberId == mB.Id);
        // Usage: A 30/40=75%, B 10/40=25% · Labor: A 10/40=25%, B 30/40=75%
        Assert.Equal(0.75m, rowA.UsageShare, 4);
        Assert.Equal(0.25m, rowB.UsageShare, 4);
        Assert.Equal(0.25m, rowA.LaborShare, 4);
        Assert.Equal(0.75m, rowB.LaborShare, 4);
        // Default weights 70/30: A = .7*.75 + .3*.25 = .60 ; B = .7*.25 + .3*.75 = .40
        Assert.Equal(0.60m, rowA.WeightedShare, 4);
        Assert.Equal(0.40m, rowB.WeightedShare, 4);
    }

    [Fact]
    public async Task Compute_LinkedMember_ExcludedFromPool()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var (db, htxId) = await SeedHtxAsync(scope);
        var admin = Guid.NewGuid();
        var from = new DateTime(2026, 10, 1);
        var to = new DateTime(2027, 1, 1);

        var cOff = SeedCustomer(db, htxId, "0901111111");
        var mOff = SeedMember(db, htxId, MembershipType.OfficialMember, cOff.Id, "MEM-test-0000A1");
        var cLnk = SeedCustomer(db, htxId, "0903333333");
        var mLnk = SeedMember(db, htxId, MembershipType.LinkedCapitalMember, cLnk.Id, "MEM-test-0000C3");
        SeedInternalOrder(db, htxId, cOff.Id, mOff.Id, 10_000_000m, new DateTime(2026, 11, 1), admin);
        // Commission của linked member — labor chỉ tính official (Đ86.3a)
        SeedCommission(db, htxId, cLnk.Id, 50_000_000m, new DateTime(2026, 11, 15));
        await db.SaveChangesAsync();

        var svc = NewPatronageSvc(db);
        var report = await svc.ComputeAsync(htxId.Value, from, to);

        Assert.Single(report.Rows);                    // linked KHÔNG vào patronage pool
        Assert.Equal(mOff.Id, report.Rows[0].MemberId);
        Assert.Equal(1m, report.Rows[0].UsageShare);   // chỉ mình official → 100%
        Assert.Equal(0m, report.Rows[0].LaborShare);   // official không có labor → 0 (mẫu số labor = 0 của official)
    }

    [Fact]
    public async Task Compute_EmptyPeriod_EmptyRows()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var (db, htxId) = await SeedHtxAsync(scope);
        var svc = NewPatronageSvc(db);

        var report = await svc.ComputeAsync(htxId.Value,
            new DateTime(2020, 1, 1), new DateTime(2020, 2, 1));

        Assert.Empty(report.Rows);
    }

    [Fact]
    public async Task Compute_CustomWeights_ChangeResult()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var (db, htxId) = await SeedHtxAsync(scope);
        var admin = Guid.NewGuid();
        var from = new DateTime(2026, 10, 1);
        var to = new DateTime(2027, 1, 1);

        // Config 50/50 thay vì default 70/30
        var resSvc = new DistributionResolutionService(db, NullLogger<DistributionResolutionService>.Instance);
        await resSvc.SaveConfigAsync(htxId.Value, 0.51m, 0.05m,
            usageWeight: 0.5m, laborWeight: 0.5m,
            effectiveFrom: new DateTime(2026, 1, 1), enteredByUserId: admin);

        var cA = SeedCustomer(db, htxId, "0901111111");
        var mA = SeedMember(db, htxId, MembershipType.OfficialMember, cA.Id, "MEM-test-0000A1");
        SeedInternalOrder(db, htxId, cA.Id, mA.Id, 30_000_000m, new DateTime(2026, 11, 1), admin);
        SeedCommission(db, htxId, cA.Id, 10_000_000m, new DateTime(2026, 11, 15));
        await db.SaveChangesAsync();

        var svc = NewPatronageSvc(db);
        var report = await svc.ComputeAsync(htxId.Value, from, to);

        var rowA = report.Rows.Single();
        // usage share = 1 (chỉ mình), labor share = 1 → weighted = .5*1 + .5*1 = 1
        Assert.Equal(1m, rowA.WeightedShare, 4);
        Assert.Equal(0.5m, report.UsageWeight);
    }

    [Fact]
    public async Task Compute_WithApprovedResolution_EstimatesBenefit()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var (db, htxId) = await SeedHtxAsync(scope);
        var admin = Guid.NewGuid();
        var from = new DateTime(2026, 10, 1);
        var to = new DateTime(2027, 1, 1);

        var resSvc = new DistributionResolutionService(db, NullLogger<DistributionResolutionService>.Instance);
        // Resolution: 100tr, quỹ 10%, patronage 60% / capital 40%
        var draft = await resSvc.CreateDraftAsync(htxId.Value, "2026-Q4", 100_000_000m,
            0.10m, 0m, 0.60m, 0.40m, "NQ-01", new DateTime(2026, 12, 15), null, null, null, admin);
        await resSvc.ApproveAsync(draft.Id, Guid.NewGuid());

        var cA = SeedCustomer(db, htxId, "0901111111");
        var mA = SeedMember(db, htxId, MembershipType.OfficialMember, cA.Id, "MEM-test-0000A1");
        SeedInternalOrder(db, htxId, cA.Id, mA.Id, 10_000_000m, new DateTime(2026, 11, 1), admin);
        await db.SaveChangesAsync();

        var svc = NewPatronageSvc(db);
        var report = await svc.ComputeAsync(htxId.Value, from, to);

        var rowA = report.Rows.Single();
        // pool = 100tr*(1-0.10)*0.60 = 54tr; A weighted = .7*usage(1) + .3*labor(0) = .7 → 37.8tr
        Assert.Equal(37_800_000m, rowA.EstimatedAmount);
        Assert.True(report.IsEstimate);
    }

    // ══════════════ Fund service ══════════════

    [Fact]
    public async Task Fund_RecordEntry_Idempotent()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var (db, htxId) = await SeedHtxAsync(scope);
        var svc = NewFundSvc(db);
        var user = Guid.NewGuid();

        var first = await svc.RecordEntryAsync(htxId.Value, "2026-Q4",
            FundEntrySource.InternalIncomeTrich, 10_000_000m, "NQ-01", "BL-01", user);
        var second = await svc.RecordEntryAsync(htxId.Value, "2026-Q4",
            FundEntrySource.InternalIncomeTrich, 10_000_000m, "NQ-01", "BL-01", user);

        Assert.Equal(first.Id, second.Id); // idempotent — không duplicate
        var report = await svc.GetReportAsync(htxId.Value, null);
        Assert.Equal(10_000_000m, report.ClosingBalance);
    }

    [Fact]
    public async Task Fund_Report_BySourceAndPeriod()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var (db, htxId) = await SeedHtxAsync(scope);
        var svc = NewFundSvc(db);
        var user = Guid.NewGuid();

        await svc.RecordEntryAsync(htxId.Value, "2026-Q3", FundEntrySource.InternalIncomeTrich, 5_000_000m, "NQ-00", null, user);
        await svc.RecordEntryAsync(htxId.Value, "2026-Q4", FundEntrySource.InternalIncomeTrich, 10_000_000m, "NQ-01", null, user);
        await svc.RecordEntryAsync(htxId.Value, "2026-Q4", FundEntrySource.Donation, 2_000_000m, "BL-02", null, user);
        await svc.RecordEntryAsync(htxId.Value, "2026-Q4", FundEntrySource.Usage, -1_000_000m, "PC-01", null, user);

        var report = await svc.GetReportAsync(htxId.Value, "2026-Q4");

        Assert.Equal(5_000_000m, report.OpeningBalance);   // trước Q4
        Assert.Equal(16_000_000m, report.ClosingBalance);  // 5 + 10 + 2 - 1
        Assert.Equal(2, report.BySource.Count);            // InternalIncomeTrich + Donation (Usage cùng nhóm outflow? per source)
        Assert.Equal(3, report.Entries.Count);             // entries trong Q4
    }

    [Fact]
    public async Task Fund_TenantIsolation_OtherTenantEmpty()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var (db, htxId) = await SeedHtxAsync(scope);
        var svc = NewFundSvc(db);
        await svc.RecordEntryAsync(htxId.Value, "2026-Q4",
            FundEntrySource.Donation, 1_000_000m, "x", null, Guid.NewGuid());

        var other = Guid.NewGuid();
        var report = await svc.GetReportAsync(other, null);
        Assert.Equal(0m, report.ClosingBalance);
        Assert.Empty(report.Entries);
    }

    [Fact]
    public async Task Fund_RecordEntry_NotHtx_Throws()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        VanAnDbContext db = scope.Context;
        var svc = NewFundSvc(db);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            svc.RecordEntryAsync(Guid.NewGuid(), "2026-Q4",
                FundEntrySource.Donation, 1m, "x", null, Guid.NewGuid()));
    }

    // ══════════════ UC-GOV-03 flag ══════════════

    [Fact]
    public async Task PublishFinancials_Toggle_Persists()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var (db, htxId) = await SeedHtxAsync(scope);
        var svc = NewFundSvc(db);

        Assert.False(await svc.GetPublishFinancialsAsync(htxId.Value));
        await svc.SetPublishFinancialsAsync(htxId.Value, true);
        Assert.True(await svc.GetPublishFinancialsAsync(htxId.Value));
    }
}
