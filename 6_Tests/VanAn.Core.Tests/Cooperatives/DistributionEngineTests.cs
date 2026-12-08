using Microsoft.EntityFrameworkCore;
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
/// CEE CE-3.1 (2026-12-08): TDD cho distribution engine.
/// Revenue/cost ledgers append-only + idempotent · proposal: trích quỹ trước →
/// patronage pool theo WeightedShare (chỉ OfficialMember) · capital pool theo V_i/ΣV
/// (Official + LinkedCapital). Re-run cùng resolution = idempotent; resolution mới →
/// run cũ Cancelled, version+1. Payout/approval = CE-3.2.
/// </summary>
public class DistributionEngineTests
{
    // ══════════════ Domain guards ══════════════

    [Fact]
    public void RevenueEntry_ZeroAmount_Throws()
    {
        Assert.Throws<ArgumentException>(() =>
            CoopRevenueEntry.Record(new TenantId(Guid.NewGuid()), "2026-Q4",
                CoopRevenueSource.Commission, 0m, "R1", "x", Guid.NewGuid()));
    }

    [Fact]
    public void RevenueEntry_Record_Ok()
    {
        var e = CoopRevenueEntry.Record(new TenantId(Guid.NewGuid()), "2026-Q4",
            CoopRevenueSource.PlatformFee, 5_000_000m, "PF-1", "phí nền tảng", Guid.NewGuid());
        Assert.Equal(5_000_000m, e.Amount);
        Assert.Equal("PF-1", e.SourceRef);
    }

    [Fact]
    public void CostEntry_ZeroAmount_Throws()
    {
        Assert.Throws<ArgumentException>(() =>
            CoopCostEntry.Record(new TenantId(Guid.NewGuid()), "2026-Q4",
                CoopCostCategory.PaymentFee, 0m, "C1", "x", Guid.NewGuid()));
    }

    [Fact]
    public void DistributionRun_EmptyResolution_Throws()
    {
        Assert.Throws<ArgumentException>(() =>
            CoopDistributionRun.Generate(new TenantId(Guid.NewGuid()), "2026-Q4",
                Guid.Empty, "{}", 100m, 10m, 0m, 54m, 36m, 0m, "[]", 1, Guid.NewGuid()));
    }

    [Fact]
    public void Run_Cancel_Twice_Throws()
    {
        var run = CoopDistributionRun.Generate(new TenantId(Guid.NewGuid()), "2026-Q4",
            Guid.NewGuid(), "{}", 100m, 10m, 0m, 54m, 36m, 0m, "[]", 1, Guid.NewGuid());
        run.Cancel();
        Assert.Throws<InvalidOperationException>(() => run.Cancel());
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

    private static void SeedCapital(VanAnDbContext db, TenantId htxId,
        Guid memberId, decimal amount, DateTime effectiveAt)
    {
        db.CoopCapitalEntries.Add(CoopCapitalEntry.Record(
            htxId, memberId, CoopCapitalEntryKind.Contribution, amount,
            CoopAssetType.Cash, effectiveAt, Guid.NewGuid()));
    }

    private static DistributionResolutionService NewResolutionSvc(VanAnDbContext db) =>
        new(db, NullLogger<DistributionResolutionService>.Instance);

    private static PatronageService NewPatronageSvc(VanAnDbContext db) =>
        new(db, NewResolutionSvc(db), NullLogger<PatronageService>.Instance);

    private static CoopCapitalLedgerService NewCapitalSvc(VanAnDbContext db) =>
        new(db, NullLogger<CoopCapitalLedgerService>.Instance);

    private static CoopRevenueCostService NewLedgerSvc(VanAnDbContext db) =>
        new(db, NullLogger<CoopRevenueCostService>.Instance);

    private static CoopDistributionService NewDistSvc(VanAnDbContext db) =>
        new(db, NewResolutionSvc(db), NewPatronageSvc(db), NewCapitalSvc(db),
            NullLogger<CoopDistributionService>.Instance);

    private static async Task<Guid> SeedApprovedResolutionAsync(
        VanAnDbContext db, Guid htxId, string period = "2026-Q4",
        decimal total = 100_000_000m, decimal fundPct = 0.10m, decimal otherPct = 0m,
        decimal patronagePct = 0.60m, decimal capitalPct = 0.40m)
    {
        var resSvc = NewResolutionSvc(db);
        var draft = await resSvc.CreateDraftAsync(htxId, period, total,
            fundPct, otherPct, patronagePct, capitalPct,
            "NQ-01", new DateTime(2026, 12, 15), null, null, null, Guid.NewGuid());
        var approved = await resSvc.ApproveAsync(draft.Id, Guid.NewGuid());
        return approved.Resolution.Id;
    }

    // ══════════════ Revenue/cost ledger ══════════════

    [Fact]
    public async Task Ledger_Record_Idempotent_BySourceRef()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var (db, htxId) = await SeedHtxAsync(scope);
        var svc = NewLedgerSvc(db);
        var user = Guid.NewGuid();

        var first = await svc.RecordRevenueAsync(htxId.Value, "2026-Q4",
            CoopRevenueSource.PlatformFee, 5_000_000m, "INV-1", "phí nền tảng", user);
        var second = await svc.RecordRevenueAsync(htxId.Value, "2026-Q4",
            CoopRevenueSource.PlatformFee, 5_000_000m, "INV-1", "phí nền tảng", user);

        Assert.Equal(first, second); // idempotent — không duplicate
        var report = await svc.GetReportAsync(htxId.Value, "2026-Q4");
        Assert.Equal(5_000_000m, report.TotalRevenue);
        Assert.Single(report.Revenues);
    }

    [Fact]
    public async Task Ledger_Report_BySourceAndCategory()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var (db, htxId) = await SeedHtxAsync(scope);
        var svc = NewLedgerSvc(db);
        var user = Guid.NewGuid();

        await svc.RecordRevenueAsync(htxId.Value, "2026-Q4", CoopRevenueSource.PlatformFee, 10m, "R1", "x", user);
        await svc.RecordRevenueAsync(htxId.Value, "2026-Q4", CoopRevenueSource.Commission, 5m, "R2", "x", user);
        await svc.RecordRevenueAsync(htxId.Value, "2026-Q3", CoopRevenueSource.PlatformFee, 99m, "R3", "kỳ trước", user);
        await svc.RecordCostAsync(htxId.Value, "2026-Q4", CoopCostCategory.PaymentFee, 2m, "C1", "x", user);
        await svc.RecordCostAsync(htxId.Value, "2026-Q4", CoopCostCategory.PlatformSaasFee, 3m, "C2", "x", user);

        var report = await svc.GetReportAsync(htxId.Value, "2026-Q4");
        Assert.Equal(15m, report.TotalRevenue);
        Assert.Equal(5m, report.TotalCost);
        Assert.Equal(10m, report.Net);           // 15 − 5
        Assert.Equal(2, report.Revenues.Count);  // Q3 entry ngoài kỳ
        Assert.Equal(2, report.CostByCategory.Count);
    }

    [Fact]
    public async Task Ledger_NonHtx_Throws()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var svc = NewLedgerSvc(scope.Context);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            svc.RecordRevenueAsync(Guid.NewGuid(), "2026-Q4",
                CoopRevenueSource.PlatformFee, 1m, null, "x", Guid.NewGuid()));
    }

    [Fact]
    public async Task Collect_Commissions_AsRevenue_Idempotent()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var (db, htxId) = await SeedHtxAsync(scope);
        var c = SeedCustomer(db, htxId, "0901111111");
        SeedCommission(db, htxId, c.Id, 2_000_000m, new DateTime(2026, 11, 15));
        SeedCommission(db, htxId, c.Id, 3_000_000m, new DateTime(2026, 11, 20));
        await db.SaveChangesAsync();

        var svc = NewLedgerSvc(db);
        var from = new DateTime(2026, 10, 1);
        var to = new DateTime(2027, 1, 1);

        var first = await svc.CollectCommissionsAsync(htxId.Value, "2026-Q4", from, to, Guid.NewGuid());
        var second = await svc.CollectCommissionsAsync(htxId.Value, "2026-Q4", from, to, Guid.NewGuid());

        Assert.Equal(2, first);
        Assert.Equal(0, second); // idempotent — đã import
        var report = await svc.GetReportAsync(htxId.Value, "2026-Q4");
        Assert.Equal(5_000_000m, report.TotalRevenue);
        Assert.All(report.Revenues, x => Assert.Equal(CoopRevenueSource.Commission.ToString(), x.Source));
    }

    // ══════════════ Distribution run ══════════════

    [Fact]
    public async Task Generate_NoApprovedResolution_Throws()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var (db, htxId) = await SeedHtxAsync(scope);
        var svc = NewDistSvc(db);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            svc.GenerateProposalAsync(htxId.Value, "2026-Q4",
                new DateTime(2026, 10, 1), new DateTime(2027, 1, 1), Guid.NewGuid()));
    }

    [Fact]
    public async Task Generate_GoldenSplit_FundThenPools()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var (db, htxId) = await SeedHtxAsync(scope);
        var admin = Guid.NewGuid();
        var from = new DateTime(2026, 10, 1);
        var to = new DateTime(2027, 1, 1);
        await SeedApprovedResolutionAsync(db, htxId.Value); // 100tr · quỹ 10% · 60/40

        // Patronage: A usage 30tr+labor 10tr → .60 · B usage 10tr+labor 30tr → .40
        var cA = SeedCustomer(db, htxId, "0901111111");
        var mA = SeedMember(db, htxId, MembershipType.OfficialMember, cA.Id, "MEM-test-0000A1");
        var cB = SeedCustomer(db, htxId, "0902222222");
        var mB = SeedMember(db, htxId, MembershipType.OfficialMember, cB.Id, "MEM-test-0000B2");
        var cC = SeedCustomer(db, htxId, "0903333333");
        var mC = SeedMember(db, htxId, MembershipType.LinkedCapitalMember, cC.Id, "MEM-test-0000C3");
        SeedInternalOrder(db, htxId, cA.Id, mA.Id, 30_000_000m, new DateTime(2026, 11, 1), admin);
        SeedInternalOrder(db, htxId, cB.Id, mB.Id, 10_000_000m, new DateTime(2026, 11, 2), admin);
        SeedCommission(db, htxId, cA.Id, 10_000_000m, new DateTime(2026, 11, 15));
        SeedCommission(db, htxId, cB.Id, 30_000_000m, new DateTime(2026, 11, 16));
        // Capital: A official 60tr · C linked-capital 40tr (B không góp vốn)
        SeedCapital(db, htxId, mA.Id, 60_000_000m, new DateTime(2026, 1, 1));
        SeedCapital(db, htxId, mC.Id, 40_000_000m, new DateTime(2026, 1, 1));
        await db.SaveChangesAsync();

        var svc = NewDistSvc(db);
        var run = await svc.GenerateProposalAsync(htxId.Value, "2026-Q4", from, to, admin);

        Assert.Equal(100_000_000m, run.TotalDistributable);
        Assert.Equal(10_000_000m, run.FundTrich);          // 10% trước
        Assert.Equal(90_000_000m, run.Remainder);
        Assert.Equal(54_000_000m, run.PatronagePool);      // 60% của P
        Assert.Equal(36_000_000m, run.CapitalPool);        // 40% của P
        Assert.Equal(0m, run.Undistributed);
        Assert.Equal(3, run.Details.Count);

        var dA = run.Details.Single(d => d.MemberId == mA.Id);
        var dB = run.Details.Single(d => d.MemberId == mB.Id);
        var dC = run.Details.Single(d => d.MemberId == mC.Id);
        Assert.Equal(32_400_000m, dA.PatronageAmount);     // .60 × 54tr
        Assert.Equal(21_600_000m, dA.CapitalAmount);       // .60 × 36tr
        Assert.Equal(54_000_000m, dA.TotalAmount);
        Assert.Equal(21_600_000m, dB.PatronageAmount);     // .40 × 54tr
        Assert.Equal(0m, dB.CapitalAmount);                // B không góp vốn
        Assert.Equal(0m, dC.PatronageAmount);              // linked → không patronage (Đ86.3a)
        Assert.Equal(14_400_000m, dC.CapitalAmount);       // .40 × 36tr
        // Invariant: Σ details + undistributed = P ; + trích = total
        Assert.Equal(90_000_000m, run.Details.Sum(d => d.TotalAmount) + run.Undistributed);
    }

    [Fact]
    public async Task Generate_Idempotent_SameResolution_SameRun()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var (db, htxId) = await SeedHtxAsync(scope);
        var admin = Guid.NewGuid();
        var from = new DateTime(2026, 10, 1);
        var to = new DateTime(2027, 1, 1);
        await SeedApprovedResolutionAsync(db, htxId.Value);

        var svc = NewDistSvc(db);
        var first = await svc.GenerateProposalAsync(htxId.Value, "2026-Q4", from, to, admin);
        var second = await svc.GenerateProposalAsync(htxId.Value, "2026-Q4", from, to, admin);

        Assert.Equal(first.Id, second.Id);
        Assert.Equal(1, await db.CoopDistributionRuns.IgnoreQueryFilters().CountAsync());
    }

    [Fact]
    public async Task Regenerate_AfterCancel_Version2()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var (db, htxId) = await SeedHtxAsync(scope);
        var admin = Guid.NewGuid();
        var from = new DateTime(2026, 10, 1);
        var to = new DateTime(2027, 1, 1);
        var svc = NewDistSvc(db);

        await SeedApprovedResolutionAsync(db, htxId.Value);
        var first = await svc.GenerateProposalAsync(htxId.Value, "2026-Q4", from, to, admin);
        Assert.Equal("Proposed", first.Status);

        await svc.CancelRunAsync(first.Id);
        var second = await svc.GenerateProposalAsync(htxId.Value, "2026-Q4", from, to, admin);

        Assert.NotEqual(first.Id, second.Id);
        Assert.Equal(2, second.Version); // re-run version+1
        Assert.Equal(2, await db.CoopDistributionRuns.IgnoreQueryFilters().CountAsync()); // run cũ giữ lại audit
    }

    [Fact]
    public async Task Generate_Undistributed_WhenPoolsBelow100()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var (db, htxId) = await SeedHtxAsync(scope);
        var admin = Guid.NewGuid();
        var from = new DateTime(2026, 10, 1);
        var to = new DateTime(2027, 1, 1);
        // pools chỉ 50+30=80% của P → 20% undistributed
        await SeedApprovedResolutionAsync(db, htxId.Value,
            total: 100_000_000m, fundPct: 0m, patronagePct: 0.50m, capitalPct: 0.30m);

        var svc = NewDistSvc(db);
        var run = await svc.GenerateProposalAsync(htxId.Value, "2026-Q4", from, to, admin);

        Assert.Equal(20_000_000m, run.Undistributed);
        Assert.Contains(run.Warnings, w => w.Contains("phân bổ") || w.Contains("undistributed", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Generate_NoContributors_WarnsButSucceeds()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var (db, htxId) = await SeedHtxAsync(scope);
        await SeedApprovedResolutionAsync(db, htxId.Value);
        var svc = NewDistSvc(db);

        var run = await svc.GenerateProposalAsync(htxId.Value, "2026-Q4",
            new DateTime(2026, 10, 1), new DateTime(2027, 1, 1), Guid.NewGuid());

        Assert.Empty(run.Details);
        Assert.NotEmpty(run.Warnings); // không có contributor → warn
    }

    [Fact]
    public async Task Generate_NonHtx_Throws()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var svc = NewDistSvc(scope.Context);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            svc.GenerateProposalAsync(Guid.NewGuid(), "2026-Q4",
                new DateTime(2026, 10, 1), new DateTime(2027, 1, 1), Guid.NewGuid()));
    }

    [Fact]
    public async Task Runs_TenantIsolation()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var (db, htxId) = await SeedHtxAsync(scope);
        await SeedApprovedResolutionAsync(db, htxId.Value);
        var svc = NewDistSvc(db);
        await svc.GenerateProposalAsync(htxId.Value, "2026-Q4",
            new DateTime(2026, 10, 1), new DateTime(2027, 1, 1), Guid.NewGuid());

        var otherRuns = await svc.ListRunsAsync(Guid.NewGuid(), null);
        Assert.Empty(otherRuns);
        var ownRuns = await svc.ListRunsAsync(htxId.Value, null);
        Assert.Single(ownRuns);
    }
}
