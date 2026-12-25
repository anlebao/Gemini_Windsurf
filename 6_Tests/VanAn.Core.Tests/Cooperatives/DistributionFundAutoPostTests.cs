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
/// QC #222 (2026-12-25): ① trích quỹ của run phải TỰ phản ánh sổ quỹ khi MarkPaid
/// (trước đây operator ghi tay — quên là sổ quỹ sai); ② draft nghị quyết xóa được
/// (CreateDraft idempotent-return → không xóa thì không bao giờ nhập lại đúng).
/// </summary>
public class DistributionFundAutoPostTests
{
    private static async Task<(VanAnDbContext db, TenantId htxId)> SeedHtxAsync(TestContextScope scope)
    {
        VanAnDbContext db = scope.Context;
        var htxId = new TenantId(Guid.NewGuid());
        var htx = TenantAggregate.CreateCompany(htxId, "HTX Fund AutoPost Test");
        htx.MarkAsHtx();
        db.Tenants.Add(htx);
        db.HtxProfiles.Add(HtxProfile.Create(htxId, "v1.0", "v1.0"));
        await db.SaveChangesAsync();
        return (db, htxId);
    }

    private static CoopDistributionService NewSvc(VanAnDbContext db) =>
        new(db,
            new DistributionResolutionService(db, NullLogger<DistributionResolutionService>.Instance),
            new PatronageService(db,
                new DistributionResolutionService(db, NullLogger<DistributionResolutionService>.Instance),
                NullLogger<PatronageService>.Instance),
            new CoopCapitalLedgerService(db, NullLogger<CoopCapitalLedgerService>.Instance),
            NullLogger<CoopDistributionService>.Instance,
            voucherNumbers: new VoucherNumberService(db, NullLogger<VoucherNumberService>.Instance),
            fundService: new HtxFundService(db, NullLogger<HtxFundService>.Instance));

    /// <summary>Seed resolution approved + run có FundTrich — full chain tới Approved+voucher.</summary>
    private static async Task<CoopDistributionRun> SeedApprovedRunWithVoucherAsync(
        VanAnDbContext db, TenantId htxId, decimal fundTrich)
    {
        var resSvc = new DistributionResolutionService(db, NullLogger<DistributionResolutionService>.Instance);
        var draft = await resSvc.CreateDraftAsync(htxId.Value, "2027-Q1",
            10_000_000m, 0.20m, 0m, 0.60m, 0.40m, "NQ-FUND-01", new DateTime(2027, 1, 5),
            null, null, null, Guid.NewGuid());
        var approved = await resSvc.ApproveAsync(draft.Id, Guid.NewGuid());

        var remainder = 10_000_000m - fundTrich;
        var run = CoopDistributionRun.Generate(htxId, "2027-Q1", approved.Resolution.Id, "{}",
            10_000_000m, fundTrich, 0m,
            remainder * 0.6m, remainder * 0.4m, 0m, "[]", 1, Guid.NewGuid());
        var m = Member.CreateActive(htxId, "HTX-F001", MembershipType.OfficialMember, memberCustomerId: Guid.NewGuid());
        db.Members.Add(m);
        run.AddDetail(m.Id, m.MemberNumber, 1m, 1m, remainder * 0.6m, remainder * 0.4m);
        db.CoopDistributionRuns.Add(run);
        await db.SaveChangesAsync();

        var svc = NewSvc(db);
        await svc.ApproveRunAsync(run.Id, Guid.NewGuid());
        await svc.CreatePayoutVoucherAsync(run.Id, Guid.NewGuid());
        return run;
    }

    [Fact]
    public async Task MarkPaid_WithFundTrich_AutoPostsFundEntry()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var (db, htxId) = await SeedHtxAsync(scope);
        var run = await SeedApprovedRunWithVoucherAsync(db, htxId, 2_000_000m);

        var svc = NewSvc(db);
        var payer = Guid.NewGuid();
        await svc.MarkPaidAsync(run.Id, payer);

        var entries = await db.FundEntries.IgnoreQueryFilters().ToListAsync();
        var entry = Assert.Single(entries);
        Assert.Equal(2_000_000m, entry.Amount);
        Assert.Equal("2027-Q1", entry.Period);
        Assert.Equal("NQ-FUND-01", entry.DocumentRef);
        Assert.Equal(FundEntrySource.InternalIncomeTrich, entry.Source);
    }

    [Fact]
    public async Task MarkPaid_ZeroFundTrich_NoFundEntry()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var (db, htxId) = await SeedHtxAsync(scope);
        var run = await SeedApprovedRunWithVoucherAsync(db, htxId, 0m);

        var svc = NewSvc(db);
        await svc.MarkPaidAsync(run.Id, Guid.NewGuid());

        Assert.Empty(await db.FundEntries.IgnoreQueryFilters().ToListAsync());
    }

    [Fact]
    public async Task DeleteDraft_RemovesDraft()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var (db, htxId) = await SeedHtxAsync(scope);
        var resSvc = new DistributionResolutionService(db, NullLogger<DistributionResolutionService>.Instance);
        var draft = await resSvc.CreateDraftAsync(htxId.Value, "2027-Q2",
            5_000_000m, 0.20m, 0m, 0.60m, 0.40m, null, new DateTime(2027, 4, 5),
            null, null, null, Guid.NewGuid());

        await resSvc.DeleteDraftAsync(draft.Id, Guid.NewGuid());

        Assert.False(await db.DistributionResolutions.IgnoreQueryFilters().AnyAsync(r => r.Id == draft.Id));
    }

    [Fact]
    public async Task DeleteDraft_Approved_Throws()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var (db, htxId) = await SeedHtxAsync(scope);
        var resSvc = new DistributionResolutionService(db, NullLogger<DistributionResolutionService>.Instance);
        var draft = await resSvc.CreateDraftAsync(htxId.Value, "2027-Q3",
            5_000_000m, 0.20m, 0m, 0.60m, 0.40m, null, new DateTime(2027, 7, 5),
            null, null, null, Guid.NewGuid());
        var approved = await resSvc.ApproveAsync(draft.Id, Guid.NewGuid());

        // Approved bất biến CE-3 — không được xóa
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => resSvc.DeleteDraftAsync(approved.Resolution.Id, Guid.NewGuid()));
        Assert.True(await db.DistributionResolutions.IgnoreQueryFilters().AnyAsync(r => r.Id == approved.Resolution.Id));
    }

    [Fact]
    public async Task DeleteThenRecreate_SamePeriod_AllowsCorrectedDraft()
    {
        // Đây là use-case gốc của #222.2: nhập sai → xóa → nhập lại đúng
        // (CreateDraft idempotent-return draft cũ — không xóa thì kẹt mãi).
        using var scope = VanAnDbContextTestFactory.Create();
        var (db, htxId) = await SeedHtxAsync(scope);
        var resSvc = new DistributionResolutionService(db, NullLogger<DistributionResolutionService>.Instance);
        var wrong = await resSvc.CreateDraftAsync(htxId.Value, "2027-Q4",
            999m, 0.05m, 0m, 0.60m, 0.40m, null, new DateTime(2027, 10, 5),
            null, null, null, Guid.NewGuid());

        await resSvc.DeleteDraftAsync(wrong.Id, Guid.NewGuid());
        var corrected = await resSvc.CreateDraftAsync(htxId.Value, "2027-Q4",
            10_000_000m, 0.20m, 0m, 0.60m, 0.40m, "NQ-DUNG-01", new DateTime(2027, 10, 5),
            null, null, null, Guid.NewGuid());

        Assert.NotEqual(wrong.Id, corrected.Id);
        Assert.Equal(10_000_000m, corrected.TotalDistributable);
    }
}
