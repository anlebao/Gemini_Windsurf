using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using VanAn.CoreHub.Infrastructure;
using VanAn.CoreHub.Services.Compliance;
using VanAn.CoreHub.Tests.TestInfrastructure;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Aggregates.ComplianceAggregate;
using VanAn.Shared.Domain.Aggregates.CooperativeEconomicAggregate;
using VanAn.Shared.Domain.Aggregates.MembershipAggregate;
using VanAn.Shared.Domain.Aggregates.WalletAggregate;
using Xunit;
using TenantAggregate = VanAn.Shared.Domain.Aggregates.TenantAggregate.Tenant;

namespace VanAn.Core.Tests.Compliance;

/// <summary>
/// A2 (task_p1_invoice_obligation): TDD cho InvoiceObligationMatrix versioned +
/// InvoiceObligationService compliance checklist. Nguyên tắc: mỗi flow tiền phải
/// map được → ai xuất chứng từ gì cho ai; HKD Group1 (≤1B) không bắt buộc HĐGTGT
/// từng giao dịch nhưng Group2+ thì có (Q1 → group-aware rule).
/// </summary>
public class InvoiceObligationTests
{
    // ══════════════ Domain matrix (pure) ══════════════

    [Fact]
    public void Matrix_OrderSale_EnterpriseSeller_VatInvoice()
    {
        var r = InvoiceObligationMatrix.Resolve(
            ObligationFlow.OrderSale, PartyKind.Enterprise, PartyKind.Individual,
            hkdGroup: null, DateTime.UtcNow);
        Assert.Equal(RequiredDocKind.VatInvoice, r.DocKind);
        Assert.Equal(PartyKind.Enterprise, r.Issuer);
        Assert.Equal(PartyKind.Individual, r.Recipient);
    }

    [Fact]
    public void Matrix_OrderSale_HkdGroup1_NoVatInvoice()
    {
        var r = InvoiceObligationMatrix.Resolve(
            ObligationFlow.OrderSale, PartyKind.HouseholdBusiness, PartyKind.Individual,
            HKDRevenueGroup.Group1, DateTime.UtcNow);
        Assert.Equal(RequiredDocKind.None, r.DocKind); // ≤1B — không bắt buộc HĐ từng giao dịch
    }

    [Fact]
    public void Matrix_OrderSale_HkdGroup2Plus_VatInvoice()
    {
        foreach (var g in new[] { HKDRevenueGroup.Group2, HKDRevenueGroup.Group3, HKDRevenueGroup.Group4 })
        {
            var r = InvoiceObligationMatrix.Resolve(
                ObligationFlow.OrderSale, PartyKind.HouseholdBusiness, PartyKind.Individual,
                g, DateTime.UtcNow);
            Assert.Equal(RequiredDocKind.VatInvoice, r.DocKind);
        }
    }

    [Fact]
    public void Matrix_OrderSale_HkdGroupUnknown_NeedsGroup()
    {
        // HKD nhưng chưa biết revenue group → không đoán, trả flag cần xác định
        var r = InvoiceObligationMatrix.Resolve(
            ObligationFlow.OrderSale, PartyKind.HouseholdBusiness, PartyKind.Individual,
            hkdGroup: null, DateTime.UtcNow);
        Assert.True(r.NeedsHkdGroup);
    }

    [Fact]
    public void Matrix_CommissionPayout_PlatformToIndividual_WithholdingCert()
    {
        var r = InvoiceObligationMatrix.Resolve(
            ObligationFlow.CommissionPayout, PartyKind.Platform, PartyKind.Individual,
            null, DateTime.UtcNow);
        Assert.Equal(RequiredDocKind.WithholdingCertificate, r.DocKind);
        Assert.Equal(PartyKind.Platform, r.Issuer);      // platform khấu trừ + xuất chứng từ
        Assert.Equal(PartyKind.Individual, r.Recipient);
    }

    [Fact]
    public void Matrix_SaasFee_PlatformToCoop_VatInvoice()
    {
        var r = InvoiceObligationMatrix.Resolve(
            ObligationFlow.SaasFeeBilling, PartyKind.Platform, PartyKind.Cooperative,
            null, DateTime.UtcNow);
        Assert.Equal(RequiredDocKind.VatInvoice, r.DocKind);
        Assert.Equal(PartyKind.Platform, r.Issuer);
    }

    [Fact]
    public void Matrix_Patronage_CoopToMember_PaymentVoucher()
    {
        var r = InvoiceObligationMatrix.Resolve(
            ObligationFlow.PatronageDistribution, PartyKind.Cooperative, PartyKind.Individual,
            null, DateTime.UtcNow);
        Assert.Equal(RequiredDocKind.PaymentVoucher, r.DocKind);
        Assert.Equal(PartyKind.Cooperative, r.Issuer);
        Assert.Equal(PartyKind.Individual, r.Recipient);
    }

    [Fact]
    public void Matrix_WithdrawalPayout_PlatformToIndividual_PaymentVoucherPlusTncn()
    {
        var r = InvoiceObligationMatrix.Resolve(
            ObligationFlow.WithdrawalPayout, PartyKind.Platform, PartyKind.Individual,
            null, DateTime.UtcNow);
        Assert.Equal(RequiredDocKind.PaymentVoucher, r.DocKind);
    }

    [Fact]
    public void Matrix_Versioned_BeforeEffective_UsesOldRule()
    {
        // Rule v2 effective 2027: HKD Group1 vẫn None; nhưng rule có EffectiveFrom —
        // query trước hiệu lực phải dùng version cũ (regulation-versioned).
        var at = new DateTime(2026, 6, 1);
        var r = InvoiceObligationMatrix.Resolve(
            ObligationFlow.OrderSale, PartyKind.Enterprise, PartyKind.Individual,
            null, at);
        Assert.NotNull(r.RuleVersion);
        Assert.True(r.EffectiveFrom <= at);
    }

    // ══════════════ Service checklist ══════════════

    private static async Task<(VanAnDbContext db, TenantId htxId)> SeedTenantAsync(
        TestContextScope scope, TenantType type)
    {
        VanAnDbContext db = scope.Context;
        var tid = new TenantId(Guid.NewGuid());
        var t = TenantAggregate.CreateCompany(tid, $"Tenant {type}");
        t.SetTenantType(type);
        if (type == TenantType.HTX)
        {
            t.MarkAsHtx();
            db.HtxProfiles.Add(HtxProfile.Create(tid, "v1.0", "v1.0"));
        }
        db.Tenants.Add(t);
        await db.SaveChangesAsync();
        return (db, tid);
    }

    private sealed class StubRevenueClassification(HKDRevenueGroup group)
        : VanAn.CoreHub.Services.Orchestration.IHKDRevenueClassificationService
    {
        public Task<HKDRevenueGroup> CalculateRevenueGroupAsync(
            TenantId tenantId, AccountingPeriod period, CancellationToken ct = default)
            => Task.FromResult(group);

        public Task<bool> ValidateComplianceAsync(TenantId tenantId, AccountingPeriod period, CancellationToken ct = default)
            => Task.FromResult(true);

        public Task<List<string>> GetThresholdWarningsAsync(TenantId tenantId, AccountingPeriod period, CancellationToken ct = default)
            => Task.FromResult(new List<string>());
    }

    private static InvoiceObligationService NewSvc(VanAnDbContext db,
        VanAn.CoreHub.Services.Orchestration.IHKDRevenueClassificationService? hkd = null) =>
        new(db, hkd, NullLogger<InvoiceObligationService>.Instance);

    [Fact]
    public async Task Checklist_Order_WithoutEInvoice_Missing()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var (db, tid) = await SeedTenantAsync(scope, TenantType.Enterprise_SME);
        var order = Order.Create(Guid.NewGuid(), tid, null, new List<OrderItem>());
        db.Orders.Add(order);
        await db.SaveChangesAsync();

        var svc = NewSvc(db);
        var items = await svc.GetChecklistAsync(tid.Value,
            DateTime.UtcNow.AddDays(-1), DateTime.UtcNow.AddDays(1));

        var i = items.Single(x => x.SourceId == order.Id && x.Flow == ObligationFlow.OrderSale);
        Assert.Equal(RequiredDocKind.VatInvoice, i.DocKind);
        Assert.Equal(ObligationStatus.Missing, i.Status);
    }

    [Fact]
    public async Task Checklist_Order_WithApprovedEInvoice_Present()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var (db, tid) = await SeedTenantAsync(scope, TenantType.Enterprise_SME);
        var order = Order.Create(Guid.NewGuid(), tid, null, new List<OrderItem>());
        db.Orders.Add(order);
        await db.SaveChangesAsync();

        // invoice TaxApproved cho order → doc present
        var inv = new ElectronicInvoice(tid, new OrderId(order.Id),
            new InvoiceIdempotencyKey($"test-{order.Id}"), InvoiceType.Goods,
            100_000m, 0m, 100_000m, "Khách mua", "", "");
        inv.Submit();
        inv.MarkAsSentToProvider(new ProviderId("misa"));
        inv.MarkAsTaxApproved("INV-0001");
        db.ElectronicInvoices.Add(inv);
        await db.SaveChangesAsync();

        var svc = NewSvc(db);
        var items = await svc.GetChecklistAsync(tid.Value,
            DateTime.UtcNow.AddDays(-1), DateTime.UtcNow.AddDays(1));

        var i = items.Single(x => x.SourceId == order.Id);
        Assert.Equal(ObligationStatus.Present, i.Status);
    }

    [Fact]
    public async Task Checklist_WithdrawalPaid_PaymentVoucherMissing_TncnPresent()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var (db, tid) = await SeedTenantAsync(scope, TenantType.HTX);
        var wr = new WithdrawalRequest(tid, Guid.NewGuid(), 5_000_000m);
        wr.Approve(Guid.NewGuid());
        wr.MarkPaid(Guid.NewGuid(), "BANK-1", Guid.NewGuid());
        db.WithdrawalRequests.Add(wr);
        // A1: withholding record → TNCN cert present
        db.TncnWithholdings.Add(new TncnWithholding(
            tid, wr.Id, wr.OwnerId, 5_000_000m, 500_000m, 4_500_000m, 0.10m));
        await db.SaveChangesAsync();

        var svc = NewSvc(db);
        var items = await svc.GetChecklistAsync(tid.Value,
            DateTime.UtcNow.AddDays(-1), DateTime.UtcNow.AddDays(1))
            .ContinueWith(t => t.Result.Where(x => x.SourceId == wr.Id).ToList());

        var voucher = items.Single(x => x.DocKind == RequiredDocKind.PaymentVoucher);
        var tncn = items.Single(x => x.DocKind == RequiredDocKind.WithholdingCertificate);
        Assert.Equal(ObligationStatus.Missing, voucher.Status);   // phiếu chi thủ công — chưa link
        Assert.Equal(ObligationStatus.Present, tncn.Status);      // A1 đã ghi khấu trừ
    }

    [Fact]
    public async Task Checklist_PaidDistribution_AllDocsPresent()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var (db, htxId) = await SeedTenantAsync(scope, TenantType.HTX);
        var cust = new Customer(htxId, "Member", "0909999999");
        db.Customers.Add(cust);
        var member = VanAn.Shared.Domain.Aggregates.MembershipAggregate.Member.CreateActive(
            htxId, "HTX-0001", VanAn.Shared.Domain.Aggregates.MembershipAggregate.MembershipType.OfficialMember,
            memberCustomerId: cust.Id);
        db.Members.Add(member);
        await db.SaveChangesAsync();

        var resSvc = new VanAn.CoreHub.Services.Cooperative.DistributionResolutionService(
            db, NullLogger<VanAn.CoreHub.Services.Cooperative.DistributionResolutionService>.Instance);
        var draft = await resSvc.CreateDraftAsync(htxId.Value, "2026-Q4", 4_500_000m,
            0m, 0m, 0.60m, 0.40m, "NQ-01", DateTime.UtcNow.Date, null, null, null, Guid.NewGuid());
        var approved = await resSvc.ApproveAsync(draft.Id, Guid.NewGuid());

        var run = CoopDistributionRun.Generate(htxId, "2026-Q4", approved.Resolution.Id, "{}",
            4_500_000m, 0m, 0m, 4_500_000m, 0m, 0m, "[]", 1, Guid.NewGuid());
        var detail = run.AddDetail(member.Id, member.MemberNumber, 1m, 0m, 4_500_000m, 0m);
        detail.ApplyWithholding(500_000m);
        run.Approve(Guid.NewGuid());
        run.SetPayoutVoucher(Guid.NewGuid(), "PC-2026-00001");
        run.MarkPaid(Guid.NewGuid());
        db.CoopDistributionRuns.Add(run);
        await db.SaveChangesAsync();

        var svc = NewSvc(db);
        var items = (await svc.GetChecklistAsync(htxId.Value,
            DateTime.UtcNow.AddDays(-1), DateTime.UtcNow.AddDays(1)))
            .Where(x => x.Flow == ObligationFlow.PatronageDistribution).ToList();

        Assert.NotEmpty(items);
        Assert.All(items, i => Assert.Equal(ObligationStatus.Present, i.Status));
        Assert.Contains(items, i => i.DocKind == RequiredDocKind.PaymentVoucher);
        Assert.Contains(items, i => i.DocKind == RequiredDocKind.WithholdingCertificate);
        Assert.Contains(items, i => i.DocKind == RequiredDocKind.Resolution);
    }

    [Fact]
    public async Task Checklist_HkdOrder_Group1_NotRequired()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var (db, tid) = await SeedTenantAsync(scope, TenantType.HKD);
        var order = Order.Create(Guid.NewGuid(), tid, null, new List<OrderItem>());
        db.Orders.Add(order);
        await db.SaveChangesAsync();

        // stub: HKD đã phân nhóm Group1 (≤1B)
        var svc = NewSvc(db, new StubRevenueClassification(HKDRevenueGroup.Group1));
        var items = await svc.GetChecklistAsync(tid.Value,
            DateTime.UtcNow.AddDays(-1), DateTime.UtcNow.AddDays(1));

        var i = items.Single(x => x.SourceId == order.Id);
        Assert.Equal(ObligationStatus.NotRequired, i.Status);
    }

    [Fact]
    public async Task Checklist_HkdOrder_UnknownGroup_Unknown()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var (db, tid) = await SeedTenantAsync(scope, TenantType.HKD);
        // không classification → group unknown → Unknown status (cần xác định)
        var order = Order.Create(Guid.NewGuid(), tid, null, new List<OrderItem>());
        db.Orders.Add(order);
        await db.SaveChangesAsync();

        var svc = NewSvc(db);
        var items = await svc.GetChecklistAsync(tid.Value,
            DateTime.UtcNow.AddDays(-1), DateTime.UtcNow.AddDays(1));

        var i = items.Single(x => x.SourceId == order.Id);
        Assert.Equal(ObligationStatus.Unknown, i.Status);
    }

    [Fact]
    public async Task Checklist_TenantIsolation()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        var (db, tid) = await SeedTenantAsync(scope, TenantType.Enterprise_SME);
        var other = new TenantId(Guid.NewGuid());
        db.Tenants.Add(TenantAggregate.CreateCompany(other, "Other"));
        var otherOrder = Order.Create(Guid.NewGuid(), other, null, new List<OrderItem>());
        db.Orders.Add(otherOrder);
        await db.SaveChangesAsync();

        var svc = NewSvc(db);
        var items = await svc.GetChecklistAsync(tid.Value,
            DateTime.UtcNow.AddDays(-1), DateTime.UtcNow.AddDays(1));

        Assert.DoesNotContain(items, i => i.SourceId == otherOrder.Id);
    }
}
