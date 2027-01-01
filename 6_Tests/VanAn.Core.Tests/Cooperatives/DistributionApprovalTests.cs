using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using VanAn.CoreHub.Infrastructure;
using VanAn.CoreHub.Services;
using VanAn.CoreHub.Services.Cooperative;
using VanAn.CoreHub.Tests.TestInfrastructure;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Aggregates.CooperativeEconomicAggregate;
using VanAn.Shared.Domain.Aggregates.MembershipAggregate;
using Xunit;
using TenantAggregate = VanAn.Shared.Domain.Aggregates.TenantAggregate.Tenant;

namespace VanAn.Core.Tests.Cooperatives;

/// <summary>
/// CEE CE-3.2 (2026-12-08): TDD cho approval workflow — maker≠checker (4-eyes),
/// TNCN withholding per member khi approve (reuse A1), phiếu chi PC (JournalEntry)
/// trước khi mark-paid. Re-run bị chặn khi run đã Approved/Paid.
/// </summary>
public class DistributionApprovalTests
{
    // ══════════════ Domain guards ══════════════

    [Fact]
    public void Approve_SameAsMaker_Throws()
    {
        var maker = Guid.NewGuid();
        var run = NewRun(maker);
        Assert.Throws<InvalidOperationException>(() => run.Approve(maker));
    }

    [Fact]
    public void Approve_OtherChecker_Ok()
    {
        var run = NewRun(Guid.NewGuid());
        var checker = Guid.NewGuid();
        run.Approve(checker);
        Assert.Equal(CoopDistributionRunStatus.Approved, run.Status);
        Assert.Equal(checker, run.ApprovedByUserId);
    }

    [Fact]
    public void Approve_Twice_Throws()
    {
        var run = NewRun(Guid.NewGuid());
        run.Approve(Guid.NewGuid());
        Assert.Throws<InvalidOperationException>(() => run.Approve(Guid.NewGuid()));
    }

    [Fact]
    public void MarkPaid_WithoutVoucher_Throws()
    {
        var run = NewRun(Guid.NewGuid());
        run.Approve(Guid.NewGuid());
        Assert.Throws<InvalidOperationException>(() => run.MarkPaid(Guid.NewGuid()));
    }

    [Fact]
    public void MarkPaid_FromProposed_Throws()
    {
        var run = NewRun(Guid.NewGuid());
        Assert.Throws<InvalidOperationException>(() => run.MarkPaid(Guid.NewGuid()));
    }

    [Fact]
    public void Detail_ApplyWithholding_Invariant()
    {
        var run = NewRun(Guid.NewGuid());
        var d = run.AddDetail(Guid.NewGuid(), "HTX-0001", 1m, 0m, 10_000_000m, 0m);
        Assert.Equal(10_000_000m, d.NetAmount); // default net = total
        d.ApplyWithholding(1_000_000m);
        Assert.Equal(1_000_000m, d.WithheldAmount);
        Assert.Equal(9_000_000m, d.NetAmount);
        Assert.Throws<ArgumentException>(() => d.ApplyWithholding(10_000_000m)); // net phải > 0
        Assert.Throws<ArgumentException>(() => d.ApplyWithholding(-1m));
    }

    // ══════════════ Helpers ══════════════

    private static CoopDistributionRun NewRun(Guid maker) =>
        CoopDistributionRun.Generate(new TenantId(Guid.NewGuid()), "2026-Q4",
            Guid.NewGuid(), "{}", 100m, 10m, 0m, 54m, 36m, 0m, "[]", 1, maker);

    private static async Task<(VanAnDbContext db, TenantId htxId)> SeedHtxAsync(TestContextScope scope)
    {
        VanAnDbContext db = scope.Context;
        var htxId = new TenantId(Guid.NewGuid());
        var htx = TenantAggregate.CreateCompany(htxId, "HTX Approve Test");
        htx.MarkAsHtx();
        db.Tenants.Add(htx);
        db.HtxProfiles.Add(HtxProfile.Create(htxId, "v1.0", "v1.0"));
        await db.SaveChangesAsync();
        return (db, htxId);
    }

    private static Customer SeedCustomer(VanAnDbContext db, TenantId htxId, string phone, string? taxCode = null)
    {
        var c = new Customer(htxId, "Member", phone);
        c.SetTaxCode(taxCode);
        db.Customers.Add(c);
        return c;
    }

    private static async Task<CoopDistributionRun> SeedRunWithDetailsAsync(
        VanAnDbContext db, TenantId htxId, Guid maker,
        params (Member member, decimal patronage, decimal capital)[] details)
    {
        var resSvc = new DistributionResolutionService(db, NullLogger<DistributionResolutionService>.Instance);
        var draft = await resSvc.CreateDraftAsync(htxId.Value, "2026-Q4",
            details.Sum(d => d.patronage + d.capital) + 1m,
            0m, 0m, 0.60m, 0.40m, "NQ-01", new DateTime(2026, 12, 15),
            null, null, null, Guid.NewGuid());
        var approved = await resSvc.ApproveAsync(draft.Id, Guid.NewGuid());

        var run = CoopDistributionRun.Generate(htxId, "2026-Q4", approved.Resolution.Id, "{}",
            details.Sum(d => d.patronage + d.capital), 0m, 0m,
            details.Sum(d => d.patronage), details.Sum(d => d.capital), 0m, "[]", 1, maker);
        foreach (var (m, patronage, capital) in details)
            run.AddDetail(m.Id, m.MemberNumber, 1m, 1m, patronage, capital);
        db.CoopDistributionRuns.Add(run);
        await db.SaveChangesAsync();
        return run;
    }

    private static CoopDistributionService NewSvc(
        VanAnDbContext db,
        ITncnWithholdingService? tncn = null,
        IVoucherNumberService? voucherNumbers = null) =>
        new(db,
            new DistributionResolutionService(db, NullLogger<DistributionResolutionService>.Instance),
            new PatronageService(db,
                new DistributionResolutionService(db, NullLogger<DistributionResolutionService>.Instance),
                NullLogger<PatronageService>.Instance),
            new CoopCapitalLedgerService(db, NullLogger<CoopCapitalLedgerService>.Instance),
            NullLogger<CoopDistributionService>.Instance,
            tncn,
            voucherNumbers);

    private static TncnWithholdingService NewTncnSvc(VanAnDbContext db, Guid tenantId) =>
        new(db, new StubTenantProvider(tenantId), NullLogger<TncnWithholdingService>.Instance);

    private static VoucherNumberService NewVoucherNumberSvc(VanAnDbContext db) =>
        new(db, NullLogger<VoucherNumberService>.Instance);

    // ══════════════ Approve → TNCN withholding ══════════════

    [Fact]
    public async Task Approve_ComputesTncn_PerDetail()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var (db, htxId) = await SeedHtxAsync(scope);
        var tncn = NewTncnSvc(db, htxId.Value);
        await tncn.SaveConfigAsync(htxId.Value, new TncnWithholdingConfig(true, 0.10m, 2_000_000m));

        var c1 = SeedCustomer(db, htxId, "0901111111");                     // cá nhân → withhold
        var c2 = SeedCustomer(db, htxId, "0902222222", "0123456789");       // có MST → không withhold
        var m1 = Member.CreateActive(htxId, "HTX-0001", MembershipType.OfficialMember, memberCustomerId: c1.Id);
        var m2 = Member.CreateActive(htxId, "HTX-0002", MembershipType.OfficialMember, memberCustomerId: c2.Id);
        db.Members.AddRange(m1, m2);
        await db.SaveChangesAsync();

        var maker = Guid.NewGuid();
        var run = await SeedRunWithDetailsAsync(db, htxId, maker, (m1, 10_000_000m, 0m), (m2, 8_000_000m, 0m));

        var svc = NewSvc(db, tncn: tncn);
        var checker = Guid.NewGuid();
        var dto = await svc.ApproveRunAsync(run.Id, checker);

        Assert.Equal("Approved", dto.Status);
        Assert.Equal(checker, dto.ApprovedByUserId);
        var d1 = dto.Details.Single(d => d.MemberId == m1.Id);
        var d2 = dto.Details.Single(d => d.MemberId == m2.Id);
        Assert.Equal(1_000_000m, d1.WithheldAmount);      // 10% của 10tr
        Assert.Equal(9_000_000m, d1.NetAmount);
        Assert.Equal(0m, d2.WithheldAmount);              // có MST → tự kê khai
        Assert.Equal(8_000_000m, d2.NetAmount);
    }

    [Fact]
    public async Task Approve_MemberNoCustomer_TreatedAsIndividual()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var (db, htxId) = await SeedHtxAsync(scope);
        var tncn = NewTncnSvc(db, htxId.Value);
        await tncn.SaveConfigAsync(htxId.Value, new TncnWithholdingConfig(true, 0.10m, 2_000_000m));

        // business member (memberTenantId, không MemberCustomerId) → coi như không MST → khấu trừ
        var bizId = new TenantId(Guid.NewGuid());
        db.Tenants.Add(TenantAggregate.CreateCompany(bizId, "Doanh nghiệp thành viên"));
        var m = Member.CreateActive(htxId, "HTX-0003", MembershipType.OfficialMember, memberTenantId: bizId);
        db.Members.Add(m);
        await db.SaveChangesAsync();

        var run = await SeedRunWithDetailsAsync(db, htxId, Guid.NewGuid(), (m, 5_000_000m, 0m));

        var svc = NewSvc(db, tncn: tncn);
        var dto = await svc.ApproveRunAsync(run.Id, Guid.NewGuid());

        var d = dto.Details.Single();
        Assert.Equal(500_000m, d.WithheldAmount);
        Assert.Equal(4_500_000m, d.NetAmount);
    }

    [Fact]
    public async Task Approve_TncnDisabled_NoWithholding()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var (db, htxId) = await SeedHtxAsync(scope);
        // config mặc định OFF — không cần seed
        var tncn = NewTncnSvc(db, htxId.Value);

        var c = SeedCustomer(db, htxId, "0903333333");
        var m = Member.CreateActive(htxId, "HTX-0004", MembershipType.OfficialMember, memberCustomerId: c.Id);
        db.Members.Add(m);
        await db.SaveChangesAsync();

        var run = await SeedRunWithDetailsAsync(db, htxId, Guid.NewGuid(), (m, 10_000_000m, 0m));

        var svc = NewSvc(db, tncn: tncn);
        var dto = await svc.ApproveRunAsync(run.Id, Guid.NewGuid());

        var d = dto.Details.Single();
        Assert.Equal(0m, d.WithheldAmount);
        Assert.Equal(10_000_000m, d.NetAmount);
    }

    [Fact]
    public async Task Approve_MakerEqualsChecker_Throws()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var (db, htxId) = await SeedHtxAsync(scope);
        var maker = Guid.NewGuid();
        var c = SeedCustomer(db, htxId, "0904444444");
        var m = Member.CreateActive(htxId, "HTX-0005", MembershipType.OfficialMember, memberCustomerId: c.Id);
        db.Members.Add(m);
        await db.SaveChangesAsync();
        var run = await SeedRunWithDetailsAsync(db, htxId, maker, (m, 1_000_000m, 0m));

        var svc = NewSvc(db);
        await Assert.ThrowsAsync<InvalidOperationException>(() => svc.ApproveRunAsync(run.Id, maker));
    }

    // ══════════════ Voucher ══════════════

    [Fact]
    public async Task Voucher_RequiresApproved()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var (db, htxId) = await SeedHtxAsync(scope);
        var run = await SeedRunWithDetailsAsync(db, htxId, Guid.NewGuid());
        var svc = NewSvc(db, voucherNumbers: NewVoucherNumberSvc(db));
        await Assert.ThrowsAsync<InvalidOperationException>(() => svc.CreatePayoutVoucherAsync(run.Id, Guid.NewGuid()));
    }

    [Fact]
    public async Task Voucher_BalancedJournalEntry_WithTncn()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var (db, htxId) = await SeedHtxAsync(scope);
        var tncn = NewTncnSvc(db, htxId.Value);
        await tncn.SaveConfigAsync(htxId.Value, new TncnWithholdingConfig(true, 0.10m, 2_000_000m));

        var c1 = SeedCustomer(db, htxId, "0901111111");
        var c2 = SeedCustomer(db, htxId, "0902222222", "0123456789");
        var m1 = Member.CreateActive(htxId, "HTX-0001", MembershipType.OfficialMember, memberCustomerId: c1.Id);
        var m2 = Member.CreateActive(htxId, "HTX-0002", MembershipType.OfficialMember, memberCustomerId: c2.Id);
        db.Members.AddRange(m1, m2);
        await db.SaveChangesAsync();

        var run = await SeedRunWithDetailsAsync(db, htxId, Guid.NewGuid(),
            (m1, 10_000_000m, 0m), (m2, 8_000_000m, 0m));

        var voucherNumbers = NewVoucherNumberSvc(db);
        var svc = NewSvc(db, tncn: tncn, voucherNumbers: voucherNumbers);
        await svc.ApproveRunAsync(run.Id, Guid.NewGuid());

        var voucher = await svc.CreatePayoutVoucherAsync(run.Id, Guid.NewGuid());

        Assert.NotEqual(Guid.Empty, voucher.JournalEntryId);
        // Year rész a számozás során DateTime.UtcNow-ből jön — ne hardcode-oljuk az évet.
        var expectedNumber = $"PC-{DateTime.UtcNow.Year}-00001";
        Assert.Equal(expectedNumber, voucher.VoucherNumber);

        var je = await db.JournalEntries.IgnoreQueryFilters()
            .Include(j => j.Lines)
            .SingleAsync(j => j.Id == voucher.JournalEntryId);
        var debit421 = je.Lines.Where(l => l.AccountNumber == "421").Sum(l => l.DebitAmount);
        var credit111 = je.Lines.Where(l => l.AccountNumber == "111").Sum(l => l.CreditAmount);
        var credit3335 = je.Lines.Where(l => l.AccountNumber == "3335").Sum(l => l.CreditAmount);
        Assert.Equal(18_000_000m, debit421);          // Σ gross
        Assert.Equal(17_000_000m, credit111);         // Σ net
        Assert.Equal(1_000_000m, credit3335);         // Σ withheld

        var updated = await svc.GetRunAsync(run.Id);
        Assert.Equal(voucher.JournalEntryId, updated!.PayoutJournalEntryId);
        Assert.Equal(expectedNumber, updated.PayoutVoucherNumber);
    }

    [Fact]
    public async Task Voucher_Idempotent_ReturnsExisting()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var (db, htxId) = await SeedHtxAsync(scope);
        var c = SeedCustomer(db, htxId, "0901111111");
        var m = Member.CreateActive(htxId, "HTX-0001", MembershipType.OfficialMember, memberCustomerId: c.Id);
        db.Members.Add(m);
        await db.SaveChangesAsync();
        var run = await SeedRunWithDetailsAsync(db, htxId, Guid.NewGuid(), (m, 1_000_000m, 0m));

        var svc = NewSvc(db, voucherNumbers: NewVoucherNumberSvc(db));
        await svc.ApproveRunAsync(run.Id, Guid.NewGuid());

        var v1 = await svc.CreatePayoutVoucherAsync(run.Id, Guid.NewGuid());
        var v2 = await svc.CreatePayoutVoucherAsync(run.Id, Guid.NewGuid());

        Assert.Equal(v1.JournalEntryId, v2.JournalEntryId);
        Assert.Equal(1, await db.JournalEntries.IgnoreQueryFilters().CountAsync(j => j.ReferenceId == run.Id));
    }

    // ══════════════ MarkPaid ══════════════

    [Fact]
    public async Task MarkPaid_RequiresVoucher()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var (db, htxId) = await SeedHtxAsync(scope);
        var run = await SeedRunWithDetailsAsync(db, htxId, Guid.NewGuid());
        var svc = NewSvc(db);
        await svc.ApproveRunAsync(run.Id, Guid.NewGuid());
        // chưa tạo voucher
        await Assert.ThrowsAsync<InvalidOperationException>(() => svc.MarkPaidAsync(run.Id, Guid.NewGuid()));
    }

    [Fact]
    public async Task MarkPaid_FullFlow_Approved_Voucher_Paid()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var (db, htxId) = await SeedHtxAsync(scope);
        var c = SeedCustomer(db, htxId, "0901111111");
        var m = Member.CreateActive(htxId, "HTX-0001", MembershipType.OfficialMember, memberCustomerId: c.Id);
        db.Members.Add(m);
        await db.SaveChangesAsync();
        var run = await SeedRunWithDetailsAsync(db, htxId, Guid.NewGuid(), (m, 1_000_000m, 0m));

        var svc = NewSvc(db, voucherNumbers: NewVoucherNumberSvc(db));
        await svc.ApproveRunAsync(run.Id, Guid.NewGuid());
        await svc.CreatePayoutVoucherAsync(run.Id, Guid.NewGuid());
        var dto = await svc.MarkPaidAsync(run.Id, Guid.NewGuid());

        Assert.Equal("Paid", dto.Status);
        Assert.NotNull(dto.PaidAt);
    }

    [Fact]
    public async Task MarkPaid_IdempotentOrThrow_OnSecondCall()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var (db, htxId) = await SeedHtxAsync(scope);
        var c = SeedCustomer(db, htxId, "0901111111");
        var m = Member.CreateActive(htxId, "HTX-0001", MembershipType.OfficialMember, memberCustomerId: c.Id);
        db.Members.Add(m);
        await db.SaveChangesAsync();
        var run = await SeedRunWithDetailsAsync(db, htxId, Guid.NewGuid(), (m, 1_000_000m, 0m));

        var svc = NewSvc(db, voucherNumbers: NewVoucherNumberSvc(db));
        await svc.ApproveRunAsync(run.Id, Guid.NewGuid());
        await svc.CreatePayoutVoucherAsync(run.Id, Guid.NewGuid());
        await svc.MarkPaidAsync(run.Id, Guid.NewGuid());
        // gọi lại → đã Paid, domain throw
        await Assert.ThrowsAsync<InvalidOperationException>(() => svc.MarkPaidAsync(run.Id, Guid.NewGuid()));
    }

    // ══════════════ Re-run block ══════════════

    [Fact]
    public async Task Regenerate_Blocked_WhenApproved()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var (db, htxId) = await SeedHtxAsync(scope);
        // cần Approved resolution để generate — nhưng re-run guard check run sống trước
        var c = SeedCustomer(db, htxId, "0901111111");
        var m = Member.CreateActive(htxId, "HTX-0001", MembershipType.OfficialMember, memberCustomerId: c.Id);
        db.Members.Add(m);
        await db.SaveChangesAsync();

        var run = await SeedRunWithDetailsAsync(db, htxId, Guid.NewGuid(), (m, 1_000_000m, 0m));
        var svc = NewSvc(db);
        await svc.ApproveRunAsync(run.Id, Guid.NewGuid());

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            svc.GenerateProposalAsync(htxId.Value, "2026-Q4",
                new DateTime(2026, 10, 1), new DateTime(2027, 1, 1), Guid.NewGuid()));
    }

    [Fact]
    public async Task Cancel_Approved_Throws()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var (db, htxId) = await SeedHtxAsync(scope);
        var c = SeedCustomer(db, htxId, "0901111111");
        var m = Member.CreateActive(htxId, "HTX-0001", MembershipType.OfficialMember, memberCustomerId: c.Id);
        db.Members.Add(m);
        await db.SaveChangesAsync();
        var run = await SeedRunWithDetailsAsync(db, htxId, Guid.NewGuid(), (m, 1_000_000m, 0m));
        var svc = NewSvc(db);
        await svc.ApproveRunAsync(run.Id, Guid.NewGuid());
        await Assert.ThrowsAsync<InvalidOperationException>(() => svc.CancelRunAsync(run.Id));
    }

    private sealed class StubTenantProvider : VanAn.Shared.Domain.Common.ITenantProvider
    {
        public StubTenantProvider(Guid tenantId) => TenantId = tenantId;
        public Guid TenantId { get; private set; }
        public string? CurrentUser => "test";
        public bool HasTenant => true;
        public void SetTenant(Guid tenantId) => TenantId = tenantId;
    }
}
