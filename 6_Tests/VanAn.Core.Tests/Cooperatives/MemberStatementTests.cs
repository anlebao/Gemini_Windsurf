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
/// CEE CE-2.3 (2026-12-21): TDD cho MemberStatement (UC-POR-02/04, UC-CAP-04 hiển thị).
/// IDOR-safe: chỉ chủ member (MemberCustomerId == customerId) mới đọc được.
/// Copy rule: LinkedNonCapital KHÔNG thấy pool phân phối; mọi số "chưa quyết toán".
/// </summary>
public class MemberStatementTests
{
    private static async Task<(VanAnDbContext db, TenantId htxId)> SeedHtxAsync(TestContextScope scope, bool publishFinancials = false)
    {
        VanAnDbContext db = scope.Context;
        var htxId = new TenantId(Guid.NewGuid());
        var htx = TenantAggregate.CreateCompany(htxId, "HTX Test");
        htx.MarkAsHtx();
        db.Tenants.Add(htx);
        var profile = HtxProfile.Create(htxId, "v1.0", "v1.0");
        if (publishFinancials) profile.SetPublishFinancials(true);
        db.HtxProfiles.Add(profile);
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
        MembershipType type, Guid customerId, string memberNumber, decimal? committed = null)
    {
        var m = Member.CreateActive(htxId, memberNumber, type,
            memberCustomerId: customerId, capitalContributionAmount: committed);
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

    private static MemberStatementService NewSvc(VanAnDbContext db) =>
        new(db,
            new CoopCapitalLedgerService(db, NullLogger<CoopCapitalLedgerService>.Instance),
            new PatronageService(db,
                new DistributionResolutionService(db, NullLogger<DistributionResolutionService>.Instance),
                NullLogger<PatronageService>.Instance),
            new HtxFundService(db, NullLogger<HtxFundService>.Instance),
            NullLogger<MemberStatementService>.Instance);

    // ══════════════ Statement DTO theo member type ══════════════

    [Fact]
    public async Task Statement_OfficialMember_FullSections()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var (db, htxId) = await SeedHtxAsync(scope, publishFinancials: true);
        var admin = Guid.NewGuid();
        var from = new DateTime(2026, 10, 1);
        var to = new DateTime(2027, 1, 1);

        var customer = SeedCustomer(db, htxId, "0901111111");
        var member = SeedMember(db, htxId, MembershipType.OfficialMember, customer.Id,
            "MEM-test-0000A1", committed: 10_000_000m);
        // Vốn đã góp 4tr / cam kết 10tr
        db.CoopCapitalEntries.Add(CoopCapitalEntry.Record(htxId, member.Id,
            CoopCapitalEntryKind.Contribution, 4_000_000m, CoopAssetType.Cash,
            new DateTime(2026, 10, 15), admin, "GCN-001"));
        SeedInternalOrder(db, htxId, customer.Id, member.Id, 20_000_000m,
            new DateTime(2026, 11, 1), admin);
        await db.SaveChangesAsync();

        var svc = NewSvc(db);
        var s = await svc.GetStatementAsync(member.Id, customer.Id, from, to);

        Assert.NotNull(s);
        Assert.Equal("OfficialMember", s!.LegalMemberType);
        Assert.Equal(10_000_000m, s.CommittedCapital);
        Assert.Equal(4_000_000m, s.ContributedCapital);
        Assert.Equal(6_000_000m, s.RemainingCapital);
        Assert.Equal(20_000_000m, s.UsageAmount);
        Assert.Equal(0m, s.LaborAmount);
        Assert.Equal(0.7m, s.WeightedShare);     // usage 100%, labor 0 → .7*1 + .3*0
        Assert.Null(s.EstimatedBenefit);          // chưa có NQ approved
        Assert.True(s.FinancialsPublished);
        Assert.Contains(s.Disclaimers, d => d.Contains("quyết toán"));
    }

    [Fact]
    public async Task Statement_LinkedNonCapital_NoPoolNoCapital()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var (db, htxId) = await SeedHtxAsync(scope);
        var customer = SeedCustomer(db, htxId, "0902222222");
        var member = SeedMember(db, htxId, MembershipType.LinkedNonCapitalMember,
            customer.Id, "MEM-test-0000B2");
        await db.SaveChangesAsync();

        var svc = NewSvc(db);
        var s = await svc.GetStatementAsync(member.Id, customer.Id,
            new DateTime(2026, 10, 1), new DateTime(2027, 1, 1));

        Assert.NotNull(s);
        Assert.Equal("LinkedNonCapitalMember", s!.LegalMemberType);
        Assert.Null(s.CommittedCapital);          // không có sổ vốn (D6)
        Assert.Null(s.WeightedShare);             // KHÔNG thấy pool phân phối
        Assert.Null(s.EstimatedBenefit);
        Assert.Null(s.UsageAmount);
        Assert.Null(s.FundClosingBalance);        // fund section chỉ khi publish VÀ member có quyền xem
    }

    [Fact]
    public async Task Statement_FundBalance_OnlyWhenPublished()
    {
        using var scope = VanAnDbContextTestFactory.Create(); // publish = false
        var (db, htxId) = await SeedHtxAsync(scope, publishFinancials: false);
        var customer = SeedCustomer(db, htxId, "0903333333");
        var member = SeedMember(db, htxId, MembershipType.OfficialMember,
            customer.Id, "MEM-test-0000C3");
        var fundSvc = new HtxFundService(db, NullLogger<HtxFundService>.Instance);
        await fundSvc.RecordEntryAsync(htxId.Value, "2026-Q4",
            FundEntrySource.Donation, 5_000_000m, "x", null, Guid.NewGuid());

        var svc = NewSvc(db);
        var s = await svc.GetStatementAsync(member.Id, customer.Id,
            new DateTime(2026, 10, 1), new DateTime(2027, 1, 1));

        Assert.NotNull(s);
        Assert.False(s!.FinancialsPublished);
        Assert.Null(s.FundClosingBalance);        // GOV-03 off → ẩn số dư quỹ
    }

    // ══════════════ IDOR / tenant isolation ══════════════

    [Fact]
    public async Task Statement_OtherCustomer_Forbidden()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var (db, htxId) = await SeedHtxAsync(scope);
        var owner = SeedCustomer(db, htxId, "0901111111");
        var member = SeedMember(db, htxId, MembershipType.OfficialMember,
            owner.Id, "MEM-test-0000A1");
        await db.SaveChangesAsync();

        var svc = NewSvc(db);
        var s = await svc.GetStatementAsync(member.Id, Guid.NewGuid(),   // customerId khác
            new DateTime(2026, 10, 1), new DateTime(2027, 1, 1));

        Assert.Null(s); // IDOR-safe — member A không đọc được statement member B
    }

    // ══════════════ Transactions ══════════════

    [Fact]
    public async Task Transactions_InternalOrdersPlusCommissions()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var (db, htxId) = await SeedHtxAsync(scope);
        var admin = Guid.NewGuid();
        var customer = SeedCustomer(db, htxId, "0901111111");
        var member = SeedMember(db, htxId, MembershipType.OfficialMember,
            customer.Id, "MEM-test-0000A1");
        SeedInternalOrder(db, htxId, customer.Id, member.Id, 5_000_000m,
            new DateTime(2026, 11, 5), admin);
        var entry = new CommissionLedgerEntry(htxId, CommissionSourceType.Order, customer.Id,
            "{}", 10_000_000m, 1_000_000m, 0, 1_000_000m);
        entry.MarkEarned();
        typeof(CommissionLedgerEntry).GetProperty(nameof(CommissionLedgerEntry.FinalizedAt))!
            .SetValue(entry, new DateTime(2026, 11, 20));
        db.CommissionLedgerEntries.Add(entry);
        await db.SaveChangesAsync();

        var svc = NewSvc(db);
        var txs = await svc.GetTransactionsAsync(member.Id, customer.Id,
            new DateTime(2026, 10, 1), new DateTime(2027, 1, 1));

        Assert.Equal(2, txs.Count);
        Assert.Contains(txs, t => t.Kind == "InternalOrder" && t.Amount == 5_000_000m);
        Assert.Contains(txs, t => t.Kind == "Commission" && t.Amount == 1_000_000m);
    }

    [Fact]
    public async Task Transactions_OtherCustomer_Empty()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var (db, htxId) = await SeedHtxAsync(scope);
        var customer = SeedCustomer(db, htxId, "0901111111");
        var member = SeedMember(db, htxId, MembershipType.OfficialMember,
            customer.Id, "MEM-test-0000A1");
        await db.SaveChangesAsync();

        var svc = NewSvc(db);
        var txs = await svc.GetTransactionsAsync(member.Id, Guid.NewGuid(),
            new DateTime(2026, 10, 1), new DateTime(2027, 1, 1));

        Assert.Empty(txs);
    }

    // ── CE-3.2: đã quyết toán ──

    [Fact]
    public async Task Statement_SettledRun_ShowsNetPaid()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var (db, htxId) = await SeedHtxAsync(scope);
        var customer = SeedCustomer(db, htxId, "0901111111");
        var member = SeedMember(db, htxId, MembershipType.OfficialMember,
            customer.Id, "MEM-test-0000B2");
        await db.SaveChangesAsync();

        var resSvc = new DistributionResolutionService(db, NullLogger<DistributionResolutionService>.Instance);
        var draft = await resSvc.CreateDraftAsync(htxId.Value, "2026-Q4", 10_000_000m,
            0m, 0m, 0.60m, 0.40m, "NQ-01", DateTime.UtcNow.Date, null, null, null, Guid.NewGuid());
        var approved = await resSvc.ApproveAsync(draft.Id, Guid.NewGuid());

        var run = CoopDistributionRun.Generate(htxId, "2026-Q4", approved.Resolution.Id, "{}",
            4_500_000m, 0m, 0m, 4_500_000m, 0m, 0m, "[]", 1, Guid.NewGuid());
        var detail = run.AddDetail(member.Id, member.MemberNumber, 1m, 0m, 4_500_000m, 0m);
        detail.ApplyWithholding(500_000m); // net 4tr — sau TNCN
        run.Approve(Guid.NewGuid());
        run.SetPayoutVoucher(Guid.NewGuid(), "PC-2026-00001");
        run.MarkPaid(Guid.NewGuid());
        db.CoopDistributionRuns.Add(run);
        await db.SaveChangesAsync();

        var svc = NewSvc(db);
        var s = await svc.GetStatementAsync(member.Id, customer.Id,
            DateTime.UtcNow.AddDays(-30), DateTime.UtcNow.AddDays(1));

        Assert.NotNull(s);
        Assert.Equal(4_000_000m, s!.SettledAmount);
        Assert.Contains("2026-Q4", s.SettledPeriods);
        Assert.Contains(s.Disclaimers, d => d.Contains("Đã quyết toán"));
    }

    [Fact]
    public async Task Statement_ProposedRun_NotSettled()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var (db, htxId) = await SeedHtxAsync(scope);
        var customer = SeedCustomer(db, htxId, "0901111111");
        var member = SeedMember(db, htxId, MembershipType.OfficialMember,
            customer.Id, "MEM-test-0000C3");
        await db.SaveChangesAsync();

        var resSvc = new DistributionResolutionService(db, NullLogger<DistributionResolutionService>.Instance);
        var draft = await resSvc.CreateDraftAsync(htxId.Value, "2026-Q4", 10_000_000m,
            0m, 0m, 0.60m, 0.40m, "NQ-01", DateTime.UtcNow.Date, null, null, null, Guid.NewGuid());
        var approved = await resSvc.ApproveAsync(draft.Id, Guid.NewGuid());

        // run chỉ Approved (chưa Paid) → chưa quyết toán
        var run = CoopDistributionRun.Generate(htxId, "2026-Q4", approved.Resolution.Id, "{}",
            4_500_000m, 0m, 0m, 4_500_000m, 0m, 0m, "[]", 1, Guid.NewGuid());
        run.AddDetail(member.Id, member.MemberNumber, 1m, 0m, 4_500_000m, 0m);
        run.Approve(Guid.NewGuid());
        db.CoopDistributionRuns.Add(run);
        await db.SaveChangesAsync();

        var svc = NewSvc(db);
        var s = await svc.GetStatementAsync(member.Id, customer.Id,
            DateTime.UtcNow.AddDays(-30), DateTime.UtcNow.AddDays(1));

        Assert.NotNull(s);
        Assert.Null(s!.SettledAmount);
        Assert.Empty(s.SettledPeriods);
    }

    // ══════════════ Dashboard P1: Money story waterfall ══════════════

    [Fact]
    public async Task MoneyStory_PaidRun_ShowsWaterfallAndMyShare()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var (db, htxId) = await SeedHtxAsync(scope);
        var customer = SeedCustomer(db, htxId, "0901111111");
        var member = SeedMember(db, htxId, MembershipType.OfficialMember,
            customer.Id, "MEM-test-0000D4");
        await db.SaveChangesAsync();

        var resSvc = new DistributionResolutionService(db, NullLogger<DistributionResolutionService>.Instance);
        var draft = await resSvc.CreateDraftAsync(htxId.Value, "2026-Q4", 10_000_000m,
            0.20m, 0m, 0.60m, 0.40m, "NQ-2026-042", DateTime.UtcNow.Date, null, null, null, Guid.NewGuid());
        var approved = await resSvc.ApproveAsync(draft.Id, Guid.NewGuid());

        // 10tr − 2tr quỹ = 8tr chia: 5.6tr pool đóng góp + 2.4tr pool vốn
        var run = CoopDistributionRun.Generate(htxId, "2026-Q4", approved.Resolution.Id, "{}",
            10_000_000m, 2_000_000m, 0m, 5_600_000m, 2_400_000m, 0m, "[]", 1, Guid.NewGuid());
        var detail = run.AddDetail(member.Id, member.MemberNumber, 0.72m, 0m, 4_032_000m, 0m);
        detail.ApplyWithholding(400_000m); // net 3,632,000
        run.Approve(Guid.NewGuid());
        run.SetPayoutVoucher(Guid.NewGuid(), "PC-2026-00001");
        run.MarkPaid(Guid.NewGuid());
        db.CoopDistributionRuns.Add(run);
        await db.SaveChangesAsync();

        var svc = NewSvc(db);
        var s = await svc.GetStatementAsync(member.Id, customer.Id,
            DateTime.UtcNow.AddDays(-30), DateTime.UtcNow.AddDays(1));

        Assert.NotNull(s?.MoneyStory);
        var story = s!.MoneyStory!;
        Assert.Equal("2026-Q4", story.Period);
        Assert.Equal("Paid", story.RunStatus);
        Assert.Equal("NQ-2026-042", story.ResolutionRef);
        Assert.Equal(10_000_000m, story.TotalDistributable);
        Assert.Equal(2_000_000m, story.FundTrich);
        Assert.Equal(8_000_000m, story.Remainder);
        Assert.Equal(5_600_000m, story.PatronagePool);
        Assert.Equal(2_400_000m, story.CapitalPool);
        Assert.Equal(4_032_000m, story.MyPatronageAmount);
        Assert.Equal(0m, story.MyCapitalAmount);
        Assert.Equal(400_000m, story.MyWithheldAmount);
        Assert.Equal(3_632_000m, story.MyNetAmount);
        Assert.Equal(0.72m, story.MyWeightedShare);
        Assert.Equal(0m, story.MyCapitalShare);
    }

    [Fact]
    public async Task MoneyStory_NoRun_EstimatedFromApprovedResolution()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var (db, htxId) = await SeedHtxAsync(scope);
        var admin = Guid.NewGuid();
        var customer = SeedCustomer(db, htxId, "0901111111");
        var member = SeedMember(db, htxId, MembershipType.OfficialMember,
            customer.Id, "MEM-test-0000E5");
        SeedInternalOrder(db, htxId, customer.Id, member.Id, 20_000_000m,
            new DateTime(2026, 11, 1), admin);
        await db.SaveChangesAsync();

        var resSvc = new DistributionResolutionService(db, NullLogger<DistributionResolutionService>.Instance);
        var draft = await resSvc.CreateDraftAsync(htxId.Value, "2026-Q4", 10_000_000m,
            0.20m, 0m, 0.70m, 0.30m, "NQ-2026-043", DateTime.UtcNow.Date, null, null, null, Guid.NewGuid());
        await resSvc.ApproveAsync(draft.Id, Guid.NewGuid());
        // KHÔNG có run — story phải chiếu "Estimated" theo NQ

        var svc = NewSvc(db);
        var s = await svc.GetStatementAsync(member.Id, customer.Id,
            new DateTime(2026, 10, 1), new DateTime(2027, 1, 1));

        Assert.NotNull(s?.MoneyStory);
        var story = s!.MoneyStory!;
        Assert.Equal("Estimated", story.RunStatus);
        Assert.Equal("NQ-2026-043", story.ResolutionRef);
        Assert.Equal(10_000_000m, story.TotalDistributable);
        Assert.Equal(2_000_000m, story.FundTrich);            // 10tr × 20%
        Assert.Equal(8_000_000m, story.Remainder);
        Assert.Equal(5_600_000m, story.PatronagePool);        // 8tr × 70%
        Assert.Equal(2_400_000m, story.CapitalPool);          // 8tr × 30%
        Assert.NotNull(story.MyPatronageAmount);              // = estimated benefit của member
        Assert.Null(story.MyCapitalAmount);
        Assert.Null(story.MyNetAmount);
    }

    [Fact]
    public async Task MoneyStory_LinkedNonCapital_NullMyShares()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var (db, htxId) = await SeedHtxAsync(scope);
        var customer = SeedCustomer(db, htxId, "0902222222");
        var member = SeedMember(db, htxId, MembershipType.LinkedNonCapitalMember,
            customer.Id, "MEM-test-0000F6");
        await db.SaveChangesAsync();

        var resSvc = new DistributionResolutionService(db, NullLogger<DistributionResolutionService>.Instance);
        var draft = await resSvc.CreateDraftAsync(htxId.Value, "2026-Q4", 10_000_000m,
            0.20m, 0m, 0.70m, 0.30m, "NQ-2026-044", DateTime.UtcNow.Date, null, null, null, Guid.NewGuid());
        await resSvc.ApproveAsync(draft.Id, Guid.NewGuid());

        var svc = NewSvc(db);
        var s = await svc.GetStatementAsync(member.Id, customer.Id,
            new DateTime(2026, 10, 1), new DateTime(2027, 1, 1));

        Assert.NotNull(s);
        // Linked member vẫn thấy cấu trúc pool (transparency) nhưng KHÔNG có phần của mình
        if (s!.MoneyStory is not null)
        {
            Assert.Null(s.MoneyStory!.MyPatronageAmount);
            Assert.Null(s.MoneyStory!.MyCapitalAmount);
            Assert.Null(s.MoneyStory!.MyNetAmount);
            Assert.Null(s.MoneyStory!.MyWeightedShare);
        }
    }

    [Fact]
    public async Task MoneyStory_NoRunNoResolution_Null()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var (db, htxId) = await SeedHtxAsync(scope);
        var customer = SeedCustomer(db, htxId, "0901111111");
        var member = SeedMember(db, htxId, MembershipType.OfficialMember,
            customer.Id, "MEM-test-0000G7");
        await db.SaveChangesAsync();

        var svc = NewSvc(db);
        var s = await svc.GetStatementAsync(member.Id, customer.Id,
            new DateTime(2026, 10, 1), new DateTime(2027, 1, 1));

        Assert.NotNull(s);
        Assert.Null(s!.MoneyStory);
    }

    [Fact]
    public async Task MoneyStory_Isolation_HtxBRunNotVisibleToHtxAMember()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var (db, htxA) = await SeedHtxAsync(scope);
        var customer = SeedCustomer(db, htxA, "0901111111");
        var member = SeedMember(db, htxA, MembershipType.OfficialMember,
            customer.Id, "MEM-test-0000H8");
        await db.SaveChangesAsync();

        // HTX B có run Paid — member HTX A KHÔNG được thấy
        var htxB = new TenantId(Guid.NewGuid());
        var tenantB = TenantAggregate.CreateCompany(htxB, "HTX Khác");
        tenantB.MarkAsHtx();
        db.Tenants.Add(tenantB);
        db.HtxProfiles.Add(HtxProfile.Create(htxB, "v1.0", "v1.0"));
        await db.SaveChangesAsync();
        var resSvcB = new DistributionResolutionService(db, NullLogger<DistributionResolutionService>.Instance);
        var draftB = await resSvcB.CreateDraftAsync(htxB.Value, "2026-Q4", 99_000_000m,
            0.20m, 0m, 0.70m, 0.30m, "NQ-B", DateTime.UtcNow.Date, null, null, null, Guid.NewGuid());
        var approvedB = await resSvcB.ApproveAsync(draftB.Id, Guid.NewGuid());
        var runB = CoopDistributionRun.Generate(htxB, "2026-Q4", approvedB.Resolution.Id, "{}",
            99_000_000m, 0m, 0m, 99_000_000m, 0m, 0m, "[]", 1, Guid.NewGuid());
        runB.Approve(Guid.NewGuid());
        runB.SetPayoutVoucher(Guid.NewGuid(), "PC-B");
        runB.MarkPaid(Guid.NewGuid());
        db.CoopDistributionRuns.Add(runB);
        await db.SaveChangesAsync();

        var svc = NewSvc(db);
        var s = await svc.GetStatementAsync(member.Id, customer.Id,
            DateTime.UtcNow.AddDays(-30), DateTime.UtcNow.AddDays(1));

        Assert.NotNull(s);
        Assert.Null(s!.MoneyStory);          // run của HTX B bị lọc theo TenantId
        Assert.Null(s.SettledAmount);
    }

    // ══════════════ Member-as-User: resolve theo MemberUserId + tenant ══════════════

    [Fact]
    public async Task StatementForUser_ResolvesByMemberUserId_SameDto()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var (db, htxId) = await SeedHtxAsync(scope);
        var customer = SeedCustomer(db, htxId, "0902222222");
        var member = SeedMember(db, htxId, MembershipType.OfficialMember,
            customer.Id, "MEM-test-0000U1", committed: 5_000_000m);
        var userId = Guid.NewGuid();
        member.AssignUserAccount(userId);
        await db.SaveChangesAsync();

        var svc = NewSvc(db);
        var from = new DateTime(2026, 1, 1);
        var to = new DateTime(2027, 1, 1);
        var viaUser = await svc.GetStatementForUserAsync(userId, htxId.Value, from, to);
        var viaCustomer = await svc.GetStatementAsync(member.Id, customer.Id, from, to);

        Assert.NotNull(viaUser);
        Assert.Equal(viaCustomer!.MemberId, viaUser!.MemberId);
        Assert.Equal(viaCustomer.MemberNumber, viaUser.MemberNumber);
        Assert.Equal(viaCustomer.CommittedCapital, viaUser.CommittedCapital);
    }

    [Fact]
    public async Task StatementForUser_Isolation_WrongTenantReturnsNull()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var (db, htxA) = await SeedHtxAsync(scope);
        var customer = SeedCustomer(db, htxA, "0903333333");
        var member = SeedMember(db, htxA, MembershipType.OfficialMember,
            customer.Id, "MEM-test-0000U2");
        var userId = Guid.NewGuid();
        member.AssignUserAccount(userId);
        await db.SaveChangesAsync();

        var svc = NewSvc(db);
        // tenant_id claim của HTX khác → KHÔNG resolve được member (isolation).
        Assert.Null(await svc.GetStatementForUserAsync(userId, Guid.NewGuid(),
            DateTime.UtcNow.AddDays(-30), DateTime.UtcNow.AddDays(1)));
        // user chưa link member → null.
        Assert.Null(await svc.GetStatementForUserAsync(Guid.NewGuid(), htxA.Value,
            DateTime.UtcNow.AddDays(-30), DateTime.UtcNow.AddDays(1)));
    }

    [Fact]
    public async Task TransactionsForUser_ResolvesByMemberUserId()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var (db, htxId) = await SeedHtxAsync(scope);
        var customer = SeedCustomer(db, htxId, "0904444444");
        var member = SeedMember(db, htxId, MembershipType.OfficialMember,
            customer.Id, "MEM-test-0000U3");
        var userId = Guid.NewGuid();
        member.AssignUserAccount(userId);
        SeedInternalOrder(db, htxId, customer.Id, member.Id, 3_000_000m,
            DateTime.UtcNow.AddDays(-10), Guid.NewGuid());
        await db.SaveChangesAsync();

        var svc = NewSvc(db);
        var list = await svc.GetTransactionsForUserAsync(userId, htxId.Value,
            DateTime.UtcNow.AddDays(-30), DateTime.UtcNow.AddDays(1));

        Assert.Single(list);
        Assert.Equal("InternalOrder", list[0].Kind);
        Assert.Equal(3_000_000m, list[0].Amount);
    }

    // ══════════════ Officer "xem hộ": resolve theo memberId + tenant claim ══════════════

    [Fact]
    public async Task StatementForOfficer_ResolvesWithinOwnHtx_SameDto()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var (db, htxId) = await SeedHtxAsync(scope);
        var customer = SeedCustomer(db, htxId, "0905555555");
        var member = SeedMember(db, htxId, MembershipType.OfficialMember,
            customer.Id, "MEM-test-0000O1", committed: 2_000_000m);
        await db.SaveChangesAsync();

        var svc = NewSvc(db);
        var from = new DateTime(2026, 1, 1);
        var to = new DateTime(2027, 1, 1);
        var viaOfficer = await svc.GetStatementForOfficerAsync(member.Id, htxId.Value, from, to);
        var viaCustomer = await svc.GetStatementAsync(member.Id, customer.Id, from, to);

        Assert.NotNull(viaOfficer);
        Assert.Equal(viaCustomer!.MemberId, viaOfficer!.MemberId);
        Assert.Equal(viaCustomer.CommittedCapital, viaOfficer.CommittedCapital);
    }

    [Fact]
    public async Task StatementForOfficer_Isolation_WrongTenantReturnsNull()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var (db, htxA) = await SeedHtxAsync(scope);
        var customer = SeedCustomer(db, htxA, "0906666666");
        var member = SeedMember(db, htxA, MembershipType.OfficialMember,
            customer.Id, "MEM-test-0000O2");
        await db.SaveChangesAsync();

        var svc = NewSvc(db);
        // Officer của HTX B gọi member HTX A → null (không lộ member tồn tại).
        Assert.Null(await svc.GetStatementForOfficerAsync(member.Id, Guid.NewGuid(),
            DateTime.UtcNow.AddDays(-30), DateTime.UtcNow.AddDays(1)));
        // memberId không tồn tại → null.
        Assert.Null(await svc.GetStatementForOfficerAsync(Guid.NewGuid(), htxA.Value,
            DateTime.UtcNow.AddDays(-30), DateTime.UtcNow.AddDays(1)));
    }
}
