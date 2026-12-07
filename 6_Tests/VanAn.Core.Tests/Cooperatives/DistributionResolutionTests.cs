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
/// CEE CE-1.2 (2026-12-08): TDD cho DistributionResolution + HtxDistributionConfig.
/// Luật HTX 2023: Đ59.7 quorum · Đ61.3 &gt;50% phiếu · Đ61.6 biên bản · Đ86.2 quỹ khác ·
/// Đ86.3a pool patronage ≥51%. Validate = WARN-not-block (spec §2.3).
/// </summary>
public class DistributionResolutionTests
{
    // ══════════════ Domain ══════════════

    [Fact]
    public void CreateDraft_Valid_SetsDraft()
    {
        var r = DistributionResolution.CreateDraft(
            new TenantId(Guid.NewGuid()), "2026-Q4", 100_000_000m,
            fundAllocationPct: 0.10m, otherFundPct: 0.05m,
            patronagePoolPct: 0.60m, capitalPoolPct: 0.40m,
            resolutionRef: "NQ-01", effectiveDate: new DateTime(2027, 1, 15),
            quorumPct: 0.72m, approvalPct: 0.85m, minutesRef: "BB-01",
            enteredByUserId: Guid.NewGuid());

        Assert.Equal(DistributionResolutionStatus.Draft, r.Status);
        Assert.Equal(100_000_000m, r.TotalDistributable);
        Assert.Null(r.ApprovedByUserId);
    }

    [Fact]
    public void CreateDraft_EmptyPeriod_Throws()
    {
        Assert.Throws<ArgumentException>(() => DistributionResolution.CreateDraft(
            new TenantId(Guid.NewGuid()), "", 1m, 0.1m, 0m, 0.6m, 0.4m,
            null, DateTime.UtcNow, null, null, null, Guid.NewGuid()));
    }

    [Fact]
    public void CreateDraft_PctOutOfRange_Throws()
    {
        Assert.Throws<ArgumentException>(() => DistributionResolution.CreateDraft(
            new TenantId(Guid.NewGuid()), "2026-Q4", 1m, 1.5m, 0m, 0.6m, 0.4m,
            null, DateTime.UtcNow, null, null, null, Guid.NewGuid()));
    }

    [Fact]
    public void Approve_FromDraft_SetsApprovedBy()
    {
        var r = DraftFixture();
        var approver = Guid.NewGuid();
        r.Approve(approver);

        Assert.Equal(DistributionResolutionStatus.Approved, r.Status);
        Assert.Equal(approver, r.ApprovedByUserId);
        Assert.NotNull(r.ApprovedAt);
    }

    [Fact]
    public void Approve_AlreadyApproved_Throws()
    {
        var r = DraftFixture();
        r.Approve(Guid.NewGuid());
        Assert.Throws<InvalidOperationException>(() => r.Approve(Guid.NewGuid()));
    }

    private static DistributionResolution DraftFixture() => DistributionResolution.CreateDraft(
        new TenantId(Guid.NewGuid()), "2026-Q4", 100_000_000m, 0.10m, 0m, 0.60m, 0.40m,
        "NQ-01", DateTime.UtcNow, 0.72m, 0.85m, "BB-01", Guid.NewGuid());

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

    private static DistributionResolutionService NewService(VanAnDbContext db) =>
        new(db, NullLogger<DistributionResolutionService>.Instance);

    // ══════════════ Config (versioned per Điều lệ) ══════════════

    [Fact]
    public async Task Config_Defaults_WhenNoneSaved()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var (db, htxId) = await SeedHtxAsync(scope);
        var svc = NewService(db);

        var cfg = await svc.GetConfigAsync(htxId.Value);

        Assert.Equal(0.51m, cfg.PatronagePoolMinPct);
        Assert.Equal(0.05m, cfg.FundMinPctExternal);
        Assert.Equal(0.7m, cfg.UsageWeight);
        Assert.Equal(0.3m, cfg.LaborWeight);
        Assert.False(cfg.IsCustom);
    }

    [Fact]
    public async Task Config_Versioned_LatestEffectiveWins()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var (db, htxId) = await SeedHtxAsync(scope);
        var svc = NewService(db);

        await svc.SaveConfigAsync(htxId.Value,
            patronagePoolMinPct: 0.55m, fundMinPctExternal: 0.05m,
            usageWeight: 0.8m, laborWeight: 0.2m,
            effectiveFrom: new DateTime(2026, 6, 1), enteredByUserId: Guid.NewGuid());
        await svc.SaveConfigAsync(htxId.Value,
            patronagePoolMinPct: 0.60m, fundMinPctExternal: 0.05m,
            usageWeight: 0.9m, laborWeight: 0.1m,
            effectiveFrom: new DateTime(2027, 1, 1), enteredByUserId: Guid.NewGuid());

        var cfgNow = await svc.GetConfigAsync(htxId.Value, new DateTime(2026, 7, 1));
        Assert.Equal(0.55m, cfgNow.PatronagePoolMinPct);
        Assert.True(cfgNow.IsCustom);

        var cfgFuture = await svc.GetConfigAsync(htxId.Value, new DateTime(2027, 2, 1));
        Assert.Equal(0.60m, cfgFuture.PatronagePoolMinPct);
    }

    // ══════════════ Service: create/validate/approve ══════════════

    [Fact]
    public async Task CreateDraft_Idempotent_SamePeriodReturnsExisting()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var (db, htxId) = await SeedHtxAsync(scope);
        var svc = NewService(db);
        var userId = Guid.NewGuid();

        var first = await svc.CreateDraftAsync(htxId.Value, "2026-Q4", 50_000_000m,
            0.10m, 0m, 0.60m, 0.40m, null, DateTime.UtcNow, null, null, null, userId);
        var second = await svc.CreateDraftAsync(htxId.Value, "2026-Q4", 99_000_000m,
            0.20m, 0m, 0.50m, 0.50m, null, DateTime.UtcNow, null, null, null, userId);

        Assert.Equal(first.Id, second.Id);            // idempotent — trả draft cũ
        Assert.Equal(50_000_000m, second.TotalDistributable);
    }

    [Fact]
    public async Task Validate_PatronagePoolBelow51_WarnsNotBlocks()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var (db, htxId) = await SeedHtxAsync(scope);
        var svc = NewService(db);

        var draft = await svc.CreateDraftAsync(htxId.Value, "2026-Q4", 50_000_000m,
            0.10m, 0m, 0.40m, 0.60m, "NQ-01", DateTime.UtcNow, 0.72m, 0.85m, "BB-01", Guid.NewGuid());
        var result = await svc.ValidateAsync(draft.Id);

        Assert.False(result.PatronagePoolOk);
        Assert.Contains(result.Warnings, w => w.Contains("51"));
        Assert.True(result.QuorumOk);
        Assert.True(result.ApprovalOk);
    }

    [Fact]
    public async Task Validate_QuorumAndApprovalBelowLaw_Warns()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var (db, htxId) = await SeedHtxAsync(scope);
        var svc = NewService(db);

        var draft = await svc.CreateDraftAsync(htxId.Value, "2026-Q4", 50_000_000m,
            0.10m, 0m, 0.60m, 0.40m, "NQ-01", DateTime.UtcNow,
            quorumPct: 0.30m, approvalPct: 0.45m, null, Guid.NewGuid());
        var result = await svc.ValidateAsync(draft.Id);

        Assert.False(result.QuorumOk);       // Đ59.7 lần 1 ≥50%
        Assert.False(result.ApprovalOk);     // Đ61.3 >50%
        Assert.True(result.PatronagePoolOk);
        Assert.Contains(result.Warnings, w => w.Contains("Đ61.6") || w.Contains("biên bản") || w.Contains("Minutes"));
    }

    [Fact]
    public async Task Approve_MakerEqualsChecker_Warns()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var (db, htxId) = await SeedHtxAsync(scope);
        var svc = NewService(db);
        var sameUser = Guid.NewGuid();

        var draft = await svc.CreateDraftAsync(htxId.Value, "2026-Q4", 50_000_000m,
            0.10m, 0m, 0.60m, 0.40m, "NQ-01", DateTime.UtcNow, null, null, null, sameUser);
        var result = await svc.ApproveAsync(draft.Id, sameUser);

        Assert.Equal("Approved", result.Resolution.Status);
        Assert.Contains(result.Warnings, w => w.Contains("maker") || w.Contains("cùng người") || w.Contains("EnteredBy"));
    }

    [Fact]
    public async Task Approve_SecondApprovedSamePeriod_Rejected()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var (db, htxId) = await SeedHtxAsync(scope);
        var svc = NewService(db);

        var first = await svc.CreateDraftAsync(htxId.Value, "2026-Q4", 50_000_000m,
            0.10m, 0m, 0.60m, 0.40m, "NQ-01", DateTime.UtcNow, null, null, null, Guid.NewGuid());
        await svc.ApproveAsync(first.Id, Guid.NewGuid());

        // Draft mới cùng kỳ (khác user tạo → bản draft riêng) — approve phải bị từ chối.
        var other = await svc.CreateDraftAsync(htxId.Value, "2026-Q4", 60_000_000m,
            0.10m, 0m, 0.60m, 0.40m, "NQ-02", DateTime.UtcNow, null, null, null, Guid.NewGuid());
        Assert.NotEqual(first.Id, other.Id); // draft khác vì first đã Approved (không còn Draft để reuse)

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(
            () => svc.ApproveAsync(other.Id, Guid.NewGuid()));
        Assert.Contains("already", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task GetByPeriod_ReturnsApproved()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var (db, htxId) = await SeedHtxAsync(scope);
        var svc = NewService(db);

        var draft = await svc.CreateDraftAsync(htxId.Value, "2026-Q4", 50_000_000m,
            0.10m, 0m, 0.60m, 0.40m, "NQ-01", DateTime.UtcNow, null, null, null, Guid.NewGuid());
        Assert.Null(await svc.GetByPeriodAsync(htxId.Value, "2026-Q4")); // Draft chưa Approved

        await svc.ApproveAsync(draft.Id, Guid.NewGuid());
        var approved = await svc.GetByPeriodAsync(htxId.Value, "2026-Q4");
        Assert.NotNull(approved);
        Assert.Equal(draft.Id, approved!.Id);
    }
}
