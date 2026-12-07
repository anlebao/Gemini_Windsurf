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
/// CEE CE-1.1 (2026-12-20): tests cho sổ vốn góp append-only + point-in-time membership +
/// roster quản trị (Luật HTX 2023 Đ62, Đ74–Đ75). TDD contract spec v1.2 §7.
/// </summary>
public class CoopCapitalGovernanceTests
{
    // ══════════════ Domain: CoopCapitalEntry ══════════════

    [Fact]
    public void Record_Contribution_StoresPositive()
    {
        var entry = CoopCapitalEntry.Record(
            new TenantId(Guid.NewGuid()), Guid.NewGuid(), CoopCapitalEntryKind.Contribution,
            5_000_000m, CoopAssetType.Cash, DateTime.UtcNow, Guid.NewGuid(), "GCN-001");

        Assert.Equal(5_000_000m, entry.Amount);
        Assert.Equal(CoopCapitalEntryKind.Contribution, entry.Kind);
        Assert.Equal("GCN-001", entry.CertificateRef);
    }

    [Fact]
    public void Record_Return_FlipsNegative()
    {
        var entry = CoopCapitalEntry.Record(
            new TenantId(Guid.NewGuid()), Guid.NewGuid(), CoopCapitalEntryKind.Return,
            2_000_000m, CoopAssetType.Cash, DateTime.UtcNow, Guid.NewGuid());

        Assert.Equal(-2_000_000m, entry.Amount);
    }

    [Fact]
    public void Record_Adjustment_KeepsSign()
    {
        var entry = CoopCapitalEntry.Record(
            new TenantId(Guid.NewGuid()), Guid.NewGuid(), CoopCapitalEntryKind.Adjustment,
            -500_000m, CoopAssetType.Other, DateTime.UtcNow, Guid.NewGuid());

        Assert.Equal(-500_000m, entry.Amount);
    }

    [Fact]
    public void Record_ZeroOrNegativeContribution_Throws()
    {
        Assert.Throws<ArgumentException>(() => CoopCapitalEntry.Record(
            new TenantId(Guid.NewGuid()), Guid.NewGuid(), CoopCapitalEntryKind.Contribution,
            0m, CoopAssetType.Cash, DateTime.UtcNow, Guid.NewGuid()));
    }

    [Fact]
    public void Record_EmptyMember_Throws()
    {
        Assert.Throws<ArgumentException>(() => CoopCapitalEntry.Record(
            new TenantId(Guid.NewGuid()), Guid.Empty, CoopCapitalEntryKind.Contribution,
            1m, CoopAssetType.Cash, DateTime.UtcNow, Guid.NewGuid()));
    }

    // ══════════════ Domain: CoopGovernanceTerm + Position (Đ62) ══════════════

    [Fact]
    public void Term_Create_EndBeforeStart_Throws()
    {
        var start = new DateTime(2026, 1, 1);
        Assert.Throws<ArgumentException>(() => CoopGovernanceTerm.Create(
            new TenantId(Guid.NewGuid()), "NK-I", start, start.AddDays(-1)));
    }

    [Fact]
    public void Appoint_ExternalBoardMember_Throws_D622a()
    {
        // Đ62.2a: CHỈ Director được thuê ngoài.
        Assert.Throws<InvalidOperationException>(() => CoopGovernancePosition.Appoint(
            new TenantId(Guid.NewGuid()), Guid.NewGuid(), CoopGovernanceRole.BoardMember,
            memberId: null, externalName: "Nguyễn Văn A", appointedAt: DateTime.UtcNow));
    }

    [Fact]
    public void Appoint_ExternalDirector_OK()
    {
        var p = CoopGovernancePosition.Appoint(
            new TenantId(Guid.NewGuid()), Guid.NewGuid(), CoopGovernanceRole.Director,
            memberId: null, externalName: "Nguyễn Văn A", appointedAt: DateTime.UtcNow);

        Assert.Null(p.MemberId);
        Assert.Equal("Nguyễn Văn A", p.ExternalName);
        Assert.True(p.IsActive);
    }

    [Fact]
    public void Appoint_BothParties_Throws()
    {
        Assert.Throws<InvalidOperationException>(() => CoopGovernancePosition.Appoint(
            new TenantId(Guid.NewGuid()), Guid.NewGuid(), CoopGovernanceRole.Director,
            memberId: Guid.NewGuid(), externalName: "Người ngoài", appointedAt: DateTime.UtcNow));
    }

    [Fact]
    public void Appoint_NoParty_Throws()
    {
        Assert.Throws<InvalidOperationException>(() => CoopGovernancePosition.Appoint(
            new TenantId(Guid.NewGuid()), Guid.NewGuid(), CoopGovernanceRole.Controller,
            memberId: null, externalName: null, appointedAt: DateTime.UtcNow));
    }

    // ══════════════ Helpers: seed HTX + member ══════════════

    private static async Task<(VanAnDbContext db, TenantId htxId, Member member)> SeedHtxWithMemberAsync(
        TestContextScope scope,
        MembershipType membershipType = MembershipType.OfficialMember,
        decimal? charterCapital = null)
    {
        VanAnDbContext db = scope.Context;
        var htxId = new TenantId(Guid.NewGuid());
        var htx = TenantAggregate.CreateCompany(htxId, "HTX Test");
        htx.MarkAsHtx();
        db.Tenants.Add(htx);
        var profile = HtxProfile.Create(htxId, "v1.0", "v1.0");
        profile.SetCharterCapital(charterCapital);
        db.HtxProfiles.Add(profile);

        var memberTenantId = new TenantId(Guid.NewGuid());
        db.Tenants.Add(TenantAggregate.CreateCompany(memberTenantId, "HKD Member"));
        var member = Member.CreateActive(
            htxId, "MEM-test-000001", membershipType,
            memberTenantId: memberTenantId, capitalContributionAmount: 5_000_000m);
        db.Members.Add(member);
        await db.SaveChangesAsync();
        return (db, htxId, member);
    }

    // ══════════════ Service: CoopCapitalLedgerService ══════════════

    [Fact]
    public async Task CapitalRecord_LinkedNonCapital_Blocked_D6()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var (db, htxId, member) = await SeedHtxWithMemberAsync(scope, MembershipType.LinkedNonCapitalMember);
        var svc = new CoopCapitalLedgerService(db, NullLogger<CoopCapitalLedgerService>.Instance);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => svc.RecordAsync(
            htxId.Value, member.Id, CoopCapitalEntryKind.Contribution, 1_000_000m,
            CoopAssetType.Cash, DateTime.UtcNow, Guid.NewGuid()));
        Assert.Contains("Linked non-capital", ex.Message);
    }

    [Fact]
    public async Task CapitalRecord_NegativeBalance_Blocked()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var (db, htxId, member) = await SeedHtxWithMemberAsync(scope);
        var svc = new CoopCapitalLedgerService(db, NullLogger<CoopCapitalLedgerService>.Instance);

        await svc.RecordAsync(htxId.Value, member.Id, CoopCapitalEntryKind.Contribution,
            5_000_000m, CoopAssetType.Cash, DateTime.UtcNow, Guid.NewGuid());

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => svc.RecordAsync(
            htxId.Value, member.Id, CoopCapitalEntryKind.Return, 6_000_000m,
            CoopAssetType.Cash, DateTime.UtcNow, Guid.NewGuid()));
        Assert.Contains("negative", ex.Message);
    }

    [Fact]
    public async Task CapitalRecord_Exceeds30PctCharter_WarnsNotBlocks_D74_1()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        // Vốn điều lệ 10tr → trần 30% = 3tr; góp 4tr → warning, vẫn ghi sổ.
        var (db, htxId, member) = await SeedHtxWithMemberAsync(scope, charterCapital: 10_000_000m);
        var svc = new CoopCapitalLedgerService(db, NullLogger<CoopCapitalLedgerService>.Instance);

        var result = await svc.RecordAsync(htxId.Value, member.Id, CoopCapitalEntryKind.Contribution,
            4_000_000m, CoopAssetType.Cash, DateTime.UtcNow, Guid.NewGuid());

        Assert.Single(result.Warnings);
        Assert.Contains("Đ74.1", result.Warnings[0]);
        Assert.Equal(4_000_000m, result.Entry.Amount);
    }

    [Fact]
    public async Task GetCapitalAt_PointInTime_Correct()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var (db, htxId, member) = await SeedHtxWithMemberAsync(scope);
        var svc = new CoopCapitalLedgerService(db, NullLogger<CoopCapitalLedgerService>.Instance);

        var t1 = new DateTime(2026, 1, 10);
        var t2 = new DateTime(2026, 3, 10);
        await svc.RecordAsync(htxId.Value, member.Id, CoopCapitalEntryKind.Contribution,
            5_000_000m, CoopAssetType.Cash, t1, Guid.NewGuid());
        await svc.RecordAsync(htxId.Value, member.Id, CoopCapitalEntryKind.Contribution,
            3_000_000m, CoopAssetType.Cash, t2, Guid.NewGuid());

        Assert.Equal(0m, await svc.GetCapitalAtAsync(member.Id, t1.AddDays(-1)));
        Assert.Equal(5_000_000m, await svc.GetCapitalAtAsync(member.Id, t2.AddDays(-1)));
        Assert.Equal(8_000_000m, await svc.GetCapitalAtAsync(member.Id, DateTime.UtcNow));
    }

    // ══════════════ Service: MembershipStatusLookup ══════════════

    [Fact]
    public async Task Lookup_PointInTime_EffectiveAndTerminated()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var (db, htxId, member) = await SeedHtxWithMemberAsync(scope);
        var lookup = new MembershipStatusLookup(db);

        var now = DateTime.UtcNow;
        Assert.True(await lookup.IsOfficialMemberAtAsync(
            htxId.Value, memberCustomerId: null, memberTenantId: member.MemberTenantId!.Value, at: now));
        // Trước khi join → không phải member.
        Assert.False(await lookup.IsOfficialMemberAtAsync(
            htxId.Value, null, member.MemberTenantId!.Value, member.JoinedAt.AddDays(-1)));

        // Terminate → sau TerminatedAt không còn hiệu lực.
        member.Terminate("test");
        await db.SaveChangesAsync();
        Assert.False(await lookup.IsOfficialMemberAtAsync(
            htxId.Value, null, member.MemberTenantId!.Value, now.AddDays(1)));
    }

    [Fact]
    public async Task Lookup_TenantIsolation_WrongHtx_NotFound()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var (db, _, member) = await SeedHtxWithMemberAsync(scope);
        var lookup = new MembershipStatusLookup(db);

        var snapshot = await lookup.FindMembershipAtAsync(
            Guid.NewGuid(), null, member.MemberTenantId!.Value, DateTime.UtcNow);
        Assert.Null(snapshot);
    }

    // ══════════════ Service: CoopGovernanceService (Đ62) ══════════════

    [Fact]
    public async Task Appoint_BoardMember_RequiresOfficialMember()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var (db, htxId, member) = await SeedHtxWithMemberAsync(scope, MembershipType.LinkedCapitalMember);
        var svc = new CoopGovernanceService(db, new MembershipStatusLookup(db),
            NullLogger<CoopGovernanceService>.Instance);

        var termId = await svc.CreateTermAsync(htxId.Value, "NK-I", DateTime.UtcNow);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => svc.AppointAsync(
            htxId.Value, termId, CoopGovernanceRole.BoardMember,
            member.Id, null, DateTime.UtcNow, Guid.NewGuid()));
        Assert.Contains("OfficialMember", ex.Message);
    }

    [Fact]
    public async Task Appoint_Controller_ConcurrentBlock_D62()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var (db, htxId, member) = await SeedHtxWithMemberAsync(scope);
        var svc = new CoopGovernanceService(db, new MembershipStatusLookup(db),
            NullLogger<CoopGovernanceService>.Instance);

        var termId = await svc.CreateTermAsync(htxId.Value, "NK-I", DateTime.UtcNow);
        await svc.AppointAsync(htxId.Value, termId, CoopGovernanceRole.BoardMember,
            member.Id, null, DateTime.UtcNow, Guid.NewGuid());

        // BoardMember → Controller: kiêm nhiệm cấm (Đ62.3b).
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => svc.AppointAsync(
            htxId.Value, termId, CoopGovernanceRole.Controller,
            member.Id, null, DateTime.UtcNow, Guid.NewGuid()));
        Assert.Contains("Controller", ex.Message);
    }

    [Fact]
    public async Task CloseTerm_EndsActivePositions()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var (db, htxId, member) = await SeedHtxWithMemberAsync(scope);
        var svc = new CoopGovernanceService(db, new MembershipStatusLookup(db),
            NullLogger<CoopGovernanceService>.Instance);

        var termId = await svc.CreateTermAsync(htxId.Value, "NK-I", DateTime.UtcNow);
        var result = await svc.AppointAsync(htxId.Value, termId, CoopGovernanceRole.Chairperson,
            member.Id, null, DateTime.UtcNow, Guid.NewGuid());

        await svc.CloseTermAsync(termId, "NQ-ĐH-99");

        var positions = await svc.ListRosterAsync(htxId.Value, termId);
        Assert.Single(positions);
        Assert.False(positions[0].IsActive);

        var terms = await svc.ListTermsAsync(htxId.Value);
        Assert.True(terms[0].IsClosed);
    }
}
