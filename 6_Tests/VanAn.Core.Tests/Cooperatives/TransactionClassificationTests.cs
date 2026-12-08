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
/// CEE CE-2.1 (2026-12-21): TDD cho TransactionClassification + classifier + reconcile.
/// Luật HTX 2023 Đ4.1: INTERNAL chỉ khi HTX cung cấp SP/DV cho thành viên CHÍNH THỨC
/// tại thời điểm giao dịch + thỏa thuận văn bản. Liên kết (góp vốn lẫn không) → EXTERNAL.
/// Q4 chốt: member→member qua sàn KHÔNG nội bộ. Conservative: nghi ngờ → EXTERNAL.
/// </summary>
public class TransactionClassificationTests
{
    // ══════════════ Domain entity ══════════════

    [Fact]
    public void Create_Internal_SetsFullInternalAmount()
    {
        var c = TransactionClassification.Create(
            new TenantId(Guid.NewGuid()), ClassificationSourceType.Order, Guid.NewGuid(),
            TransactionLabel.Internal, amount: 1_000_000m,
            internalAmount: 1_000_000m, externalAmount: 0m,
            buyerCustomerId: Guid.NewGuid(), buyerMemberId: Guid.NewGuid(),
            agreementRef: "MA:abc", ruleVersion: "cee-2.1@default",
            classifiedByUserId: Guid.NewGuid());

        Assert.Equal(TransactionLabel.Internal, c.Label);
        Assert.True(c.IsLatest);
        Assert.Equal(1_000_000m, c.InternalAmount);
    }

    [Fact]
    public void Create_Mixed_SplitMustEqualAmount()
    {
        var htx = new TenantId(Guid.NewGuid());
        var ok = TransactionClassification.Create(
            htx, ClassificationSourceType.Order, Guid.NewGuid(),
            TransactionLabel.Mixed, 1_000_000m, 600_000m, 400_000m,
            null, null, null, "v", Guid.NewGuid());
        Assert.Equal(600_000m, ok.InternalAmount);

        Assert.Throws<ArgumentException>(() => TransactionClassification.Create(
            htx, ClassificationSourceType.Order, Guid.NewGuid(),
            TransactionLabel.Mixed, 1_000_000m, 600_000m, 300_000m, // split ≠ total
            null, null, null, "v", Guid.NewGuid()));
    }

    [Fact]
    public void Create_PureLabel_RejectsPartialSplit()
    {
        Assert.Throws<ArgumentException>(() => TransactionClassification.Create(
            new TenantId(Guid.NewGuid()), ClassificationSourceType.Order, Guid.NewGuid(),
            TransactionLabel.Internal, 1_000_000m, 500_000m, 500_000m, // internal label nhưng split
            null, null, null, "v", Guid.NewGuid()));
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

    /// <summary>Customer row thật (Member.MemberCustomerId + Order.CustomerId đều FK → Customers.Id).</summary>
    private static Customer SeedCustomer(VanAnDbContext db, TenantId htxId, string phone = "0900000001")
    {
        var c = new Customer(htxId, "Buyer Test", phone);
        db.Customers.Add(c);
        return c;
    }

    private static Member SeedMember(VanAnDbContext db, TenantId htxId,
        MembershipType type, Guid? customerId = null, TenantId? memberTenantId = null,
        string memberNumber = "MEM-test-000001")
    {
        var m = Member.CreateActive(htxId, memberNumber, type,
            memberCustomerId: customerId, memberTenantId: memberTenantId);
        db.Members.Add(m);
        return m;
    }

    private static Order SeedOrder(VanAnDbContext db, TenantId htxId, Guid? customerId)
    {
        var order = Order.Create(Guid.NewGuid(), htxId, customerId, new List<OrderItem>());
        db.Orders.Add(order);
        return order;
    }

    private static TransactionClassifierService NewService(VanAnDbContext db) =>
        new(db, new MembershipStatusLookup(db), new DistributionResolutionService(db,
            NullLogger<DistributionResolutionService>.Instance),
            NullLogger<TransactionClassifierService>.Instance);

    // ══════════════ Classifier: Đ4.1 rules ══════════════

    [Fact]
    public async Task Classify_OfficialMemberBuyer_Internal()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var (db, htxId) = await SeedHtxAsync(scope);
        var customerId = SeedCustomer(db, htxId).Id;
        SeedMember(db, htxId, MembershipType.OfficialMember, customerId: customerId);
        var order = SeedOrder(db, htxId, customerId);
        await db.SaveChangesAsync();
        var svc = NewService(db);

        var result = await svc.ClassifyOrderAsync(htxId.Value, order.Id, Guid.NewGuid());

        Assert.Equal("Internal", result.Label);
        Assert.NotNull(result.BuyerMemberId);
        Assert.NotNull(result.AgreementRef);
        Assert.Equal(order.TotalAmount == 0 ? 0 : order.TotalAmount, result.InternalAmount + result.ExternalAmount);
    }

    [Fact]
    public async Task Classify_LinkedMemberBuyer_External()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var (db, htxId) = await SeedHtxAsync(scope);
        var customerId = SeedCustomer(db, htxId).Id;
        SeedMember(db, htxId, MembershipType.LinkedCapitalMember, customerId: customerId);
        var order = SeedOrder(db, htxId, customerId);
        await db.SaveChangesAsync();
        var svc = NewService(db);

        var result = await svc.ClassifyOrderAsync(htxId.Value, order.Id, Guid.NewGuid());

        Assert.Equal("External", result.Label); // M1: liên kết góp vốn KHÔNG nội bộ (Đ4.1)
    }

    [Fact]
    public async Task Classify_NonMemberBuyer_External()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var (db, htxId) = await SeedHtxAsync(scope);
        var order = SeedOrder(db, htxId, SeedCustomer(db, htxId).Id);
        await db.SaveChangesAsync();
        var svc = NewService(db);

        var result = await svc.ClassifyOrderAsync(htxId.Value, order.Id, Guid.NewGuid());

        Assert.Equal("External", result.Label);
        Assert.Null(result.BuyerMemberId);
    }

    [Fact]
    public async Task Classify_MemberJoinedAfterOrder_External()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var (db, htxId) = await SeedHtxAsync(scope);
        var customerId = SeedCustomer(db, htxId).Id;
        var order = SeedOrder(db, htxId, customerId); // order trước
        await db.SaveChangesAsync();
        await Task.Delay(10); // đảm bảo JoinedAt > OrderDate
        SeedMember(db, htxId, MembershipType.OfficialMember, customerId: customerId); // join SAU đơn
        await db.SaveChangesAsync();
        var svc = NewService(db);

        var result = await svc.ClassifyOrderAsync(htxId.Value, order.Id, Guid.NewGuid());

        Assert.Equal("External", result.Label); // point-in-time: chưa là member tại T
    }

    [Fact]
    public async Task Classify_MemberTerminatedBeforeOrder_External()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var (db, htxId) = await SeedHtxAsync(scope);
        var customerId = SeedCustomer(db, htxId).Id;
        var member = SeedMember(db, htxId, MembershipType.OfficialMember, customerId: customerId);
        member.Terminate("test");
        var order = SeedOrder(db, htxId, customerId); // đơn SAU terminate
        await db.SaveChangesAsync();
        var svc = NewService(db);

        var result = await svc.ClassifyOrderAsync(htxId.Value, order.Id, Guid.NewGuid());

        Assert.Equal("External", result.Label);
    }

    [Fact]
    public async Task Classify_BuyerTenantMember_Internal()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var (db, htxId) = await SeedHtxAsync(scope);
        var customerId = SeedCustomer(db, htxId).Id;
        // Buyer = tenant do customer sở hữu (path MemberTenantId — OrderService.IsBuyerHtxMemberAsync pattern)
        var buyerTenantId = new TenantId(Guid.NewGuid());
        var buyerTenant = TenantAggregate.CreateCompany(buyerTenantId, "HKD Buyer");
        buyerTenant.AssignOwnerCustomer(customerId);
        db.Tenants.Add(buyerTenant);
        SeedMember(db, htxId, MembershipType.OfficialMember, memberTenantId: buyerTenantId);
        var order = SeedOrder(db, htxId, customerId); // order.CustomerId = customer (không phải member trực tiếp)
        await db.SaveChangesAsync();
        var svc = NewService(db);

        var result = await svc.ClassifyOrderAsync(htxId.Value, order.Id, Guid.NewGuid());

        Assert.Equal("Internal", result.Label);
    }

    [Fact]
    public async Task Classify_OrderOnOtherTenant_NotFound()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var (db, htxId) = await SeedHtxAsync(scope);
        var otherTenantId = new TenantId(Guid.NewGuid());
        db.Tenants.Add(TenantAggregate.CreateCompany(otherTenantId, "Shop khác"));
        var order = SeedOrder(db, otherTenantId, SeedCustomer(db, htxId).Id); // đơn trên tenant khác
        await db.SaveChangesAsync();
        var svc = NewService(db);

        // Tenant isolation: đơn không thuộc HTX → not found, KHÔNG nhìn sang tenant khác
        await Assert.ThrowsAsync<KeyNotFoundException>(
            () => svc.ClassifyOrderAsync(htxId.Value, order.Id, Guid.NewGuid()));
    }

    [Fact]
    public async Task Classify_IdempotentLatest_SameResultKeepsEntry()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var (db, htxId) = await SeedHtxAsync(scope);
        var customerId = SeedCustomer(db, htxId).Id;
        SeedMember(db, htxId, MembershipType.OfficialMember, customerId: customerId);
        var order = SeedOrder(db, htxId, customerId);
        await db.SaveChangesAsync();
        var svc = NewService(db);

        var first = await svc.ClassifyOrderAsync(htxId.Value, order.Id, Guid.NewGuid());
        var second = await svc.ClassifyOrderAsync(htxId.Value, order.Id, Guid.NewGuid());

        Assert.Equal(first.Id, second.Id); // idempotent — không tạo entry mới khi kết quả giống
    }

    [Fact]
    public async Task Classify_LabelChanged_SupersedesKeepsHistory()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var (db, htxId) = await SeedHtxAsync(scope);
        var customerId = SeedCustomer(db, htxId).Id;
        var order = SeedOrder(db, htxId, customerId); // buyer chưa là member → External
        await db.SaveChangesAsync();
        var svc = NewService(db);

        var first = await svc.ClassifyOrderAsync(htxId.Value, order.Id, Guid.NewGuid());
        Assert.Equal("External", first.Label);

        // Giả lập sửa sổ: member được ghi nhận với EffectiveAt backdate trước đơn
        // (hiếm nhưng cần history). CreateActive không cho backdate → reflection test-only.
        var member = Member.CreateActive(htxId, "MEM-test-000002", MembershipType.OfficialMember,
            memberCustomerId: customerId);
        typeof(Member).GetProperty(nameof(Member.EffectiveAt))!
            .SetValue(member, order.OrderDate.AddDays(-1));
        db.Members.Add(member);
        await db.SaveChangesAsync();

        var second = await svc.ClassifyOrderAsync(htxId.Value, order.Id, Guid.NewGuid());
        Assert.Equal("Internal", second.Label);
        Assert.NotEqual(first.Id, second.Id); // entry mới supersede

        var all = await svc.ListAsync(htxId.Value, null, null, null, includeHistory: true);
        Assert.Equal(2, all.Count); // giữ history
        var latest = await svc.ListAsync(htxId.Value, null, null, null);
        Assert.Single(latest);
        Assert.Equal(second.Id, latest[0].Id);
    }

    // ══════════════ Classify period (batch re-run) ══════════════

    [Fact]
    public async Task ClassifyPeriod_ClassifiesAllOrdersInRange()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var (db, htxId) = await SeedHtxAsync(scope);
        var memberCustomer = SeedCustomer(db, htxId).Id;
        SeedMember(db, htxId, MembershipType.OfficialMember, customerId: memberCustomer);
        var internalOrder = SeedOrder(db, htxId, memberCustomer);
        var externalOrder = SeedOrder(db, htxId, SeedCustomer(db, htxId, "0900000002").Id);
        await db.SaveChangesAsync();
        var svc = NewService(db);

        var count = await svc.ClassifyPeriodAsync(htxId.Value, null, null, Guid.NewGuid());

        Assert.Equal(2, count);
        var list = await svc.ListAsync(htxId.Value, null, null, null);
        Assert.Equal(2, list.Count);
        Assert.Single(list, x => x.Label == "Internal" && x.SourceId == internalOrder.Id);
        Assert.Single(list, x => x.Label == "External" && x.SourceId == externalOrder.Id);
    }

    // ══════════════ Reconcile vs B02 (511/512) ══════════════

    [Fact]
    public async Task Reconcile_FlagMatchesClassification_NoDiff()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var (db, htxId) = await SeedHtxAsync(scope);
        var customerId = SeedCustomer(db, htxId).Id;
        SeedMember(db, htxId, MembershipType.OfficialMember, customerId: customerId);
        var order = SeedOrder(db, htxId, customerId);
        order.SetHtxInternalFlag(true); // account-level flag khớp legal classification
        await db.SaveChangesAsync();
        var svc = NewService(db);
        await svc.ClassifyOrderAsync(htxId.Value, order.Id, Guid.NewGuid());

        var report = await svc.ReconcileAsync(htxId.Value, null, null);

        Assert.Equal(1, report.OrderCount);
        Assert.Equal(0, report.FlagMismatchCount); // flag + classification đồng nhất
    }

    [Fact]
    public async Task Reconcile_LinkedMemberFlaggedInternal_ReportsDiff()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var (db, htxId) = await SeedHtxAsync(scope);
        var customerId = SeedCustomer(db, htxId).Id;
        SeedMember(db, htxId, MembershipType.LinkedCapitalMember, customerId: customerId);
        var order = SeedOrder(db, htxId, customerId);
        order.SetHtxInternalFlag(true); // legacy flag: Active member (mọi loại) → internal
        await db.SaveChangesAsync();
        var svc = NewService(db);
        await svc.ClassifyOrderAsync(htxId.Value, order.Id, Guid.NewGuid()); // legal: External

        var report = await svc.ReconcileAsync(htxId.Value, null, null);

        Assert.Equal(1, report.FlagMismatchCount); // flag nội bộ nhưng legal = ngoại (Đ4.1)
        Assert.Single(report.Mismatches);
        Assert.Contains("LinkedCapitalMember", report.Mismatches[0].Reason); // ASCII — tránh NFC/NFD mismatch
    }

    [Fact]
    public async Task Reconcile_JournalTotals_Included()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var (db, htxId) = await SeedHtxAsync(scope);
        var order = SeedOrder(db, htxId, SeedCustomer(db, htxId).Id);
        await db.SaveChangesAsync();
        // JE: nợ 131 15tr / có 512 nội bộ 10tr / có 511 ngoại 5tr
        var je = JournalEntry.Create(htxId, "131", 15_000_000m, DateTime.UtcNow, "Doanh thu kỳ",
            new AccountingPeriod(DateTime.UtcNow.Year, DateTime.UtcNow.Month));
        je.AddLine("512", 0, 10_000_000m, "DT nội bộ");
        je.AddLine("511", 0, 5_000_000m, "DT ngoại");
        db.JournalEntries.Add(je);
        await db.SaveChangesAsync();
        var svc = NewService(db);
        await svc.ClassifyOrderAsync(htxId.Value, order.Id, Guid.NewGuid());

        var report = await svc.ReconcileAsync(htxId.Value, null, null);

        Assert.Equal(10_000_000m, report.JournalInternalTotal);   // Σ credit 512
        Assert.Equal(5_000_000m, report.JournalExternalTotal);    // Σ credit 511
    }
}
