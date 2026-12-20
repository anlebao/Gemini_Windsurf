using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using VanAn.CoreHub.Infrastructure;
using VanAn.CoreHub.Repositories;
using VanAn.CoreHub.Services;
using VanAn.CoreHub.Services.Priority;
using VanAn.CoreHub.Tests.TestInfrastructure;
using VanAn.Shared.Domain;
using Xunit;
using TenantEntity = VanAn.Shared.Domain.Aggregates.TenantAggregate.Tenant;

namespace VanAn.Core.Tests.Priority;

/// <summary>
/// PR2D TDD — TenantPriorityConfig domain/EF + fee compute + checkout apply + accounting.
/// Card: docs/AI/tasks/vanan_priority/task_pr2d_service_fee_checkout.md (T1–T22).
/// Real SQLite shared-cache in-memory via VanAnDbContextTestFactory — never EF InMemory.
/// </summary>
public class PriorityServiceFeeTests
{
    private static readonly Guid TenantA = Guid.Parse("20000000-0000-0000-0000-0000000000a1");
    private static readonly Guid TenantB = Guid.Parse("20000000-0000-0000-0000-0000000000b2");
    private static readonly Guid OwnerUser = Guid.Parse("30000000-0000-0000-0000-000000000001");

    // ── helpers ─────────────────────────────────────────────────────────────

    private static TenantPriorityConfig NewConfig(
        Guid? tenantId = null,
        ServiceFeeMode mode = ServiceFeeMode.PercentOfOrder,
        decimal? percent = 5m,
        decimal? fixedVnd = null,
        int version = 1,
        DateTime? effectiveFrom = null,
        DateTime? effectiveTo = null)
        => TenantPriorityConfig.Create(
            new TenantId(tenantId ?? TenantA),
            mode, percent, fixedVnd,
            effectiveFrom ?? DateTime.UtcNow.AddHours(-1),
            version,
            reason: $"v{version} test",
            changedBy: OwnerUser,
            effectiveTo: effectiveTo);

    private static TenantPriorityConfigService NewService(TestContextScope scope)
        => new(scope.Context, NullLogger<TenantPriorityConfigService>.Instance);

    private static async Task SeedTenantAsync(TestContextScope scope, Guid tenantId)
    {
        scope.TenantProvider!.SetTenant(tenantId);
        if (!await scope.Context.Tenants.IgnoreQueryFilters().AnyAsync(t => t.Id == new TenantId(tenantId)))
        {
            scope.Context.Tenants.Add(TenantEntity.CreateCompany(new TenantId(tenantId), $"Tenant {tenantId:N}"));
            await scope.Context.SaveChangesAsync();
            scope.Context.ChangeTracker.Clear();
        }
    }

    private static Order NewOrder(decimal unitPrice = 200_000m, int qty = 1, decimal vatRate = 0.10m)
    {
        Guid orderId = Guid.NewGuid();
        var item = OrderItem.Create(Guid.NewGuid(), new TenantId(TenantA), orderId,
            Guid.NewGuid(), quantity: qty, unitPrice: unitPrice, productName: "Cà phê", vatRate: vatRate);
        return Order.Create(orderId, new TenantId(TenantA), null, [item]);
    }

    // ── T1–T4: domain validation + version chain ────────────────────────────

    [Fact(DisplayName = "T1: Create valid config — fields set, single-identity, audit")]
    public void T1_Create_Valid_PercentOfOrder()
    {
        var cfg = NewConfig(mode: ServiceFeeMode.PercentOfOrder, percent: 5m, fixedVnd: null);

        cfg.ServiceFeeMode.Should().Be(ServiceFeeMode.PercentOfOrder);
        cfg.ServiceFeePercent.Should().Be(5m);
        cfg.ServiceFeeFixedVnd.Should().BeNull();
        cfg.Version.Should().Be(1);
        cfg.EffectiveTo.Should().BeNull();
        cfg.Id.Should().Be(cfg.TenantPriorityConfigId.Value); // single-identity rule
        cfg.TenantId.Value.Should().Be(TenantA);
    }

    [Fact(DisplayName = "T2: percent > 10 → FEE-CEILING-GUARD reject")]
    public void T2_PercentCeiling_Rejected()
    {
        var act = () => NewConfig(percent: 10.01m);
        act.Should().Throw<ArgumentException>().WithMessage("*percent*");

        var actMax = () => NewConfig(percent: 100m);
        actMax.Should().Throw<ArgumentException>();

        // Boundary: exactly 10% is allowed.
        var ok = NewConfig(percent: 10m);
        ok.ServiceFeePercent.Should().Be(10m);
    }

    [Fact(DisplayName = "T3: fixed > 1.000.000đ → FEE-CEILING-GUARD reject")]
    public void T3_FixedCeiling_Rejected()
    {
        var act = () => NewConfig(mode: ServiceFeeMode.FixedPerOrder, percent: null, fixedVnd: 1_000_001m);
        act.Should().Throw<ArgumentException>().WithMessage("*fixed*");

        var ok = NewConfig(mode: ServiceFeeMode.FixedPerOrder, percent: null, fixedVnd: 1_000_000m);
        ok.ServiceFeeFixedVnd.Should().Be(1_000_000m);
    }

    [Fact(DisplayName = "T4: create guards — negative/mismatch params + bad dates rejected")]
    public void T4_Create_Guards()
    {
        // Negative values rejected.
        Assert.Throws<ArgumentException>(() => NewConfig(percent: -1m));
        Assert.Throws<ArgumentException>(() =>
            NewConfig(mode: ServiceFeeMode.FixedPerOrder, percent: null, fixedVnd: -500m));

        // Percent mode REQUIRES ServiceFeePercent (null → reject).
        Assert.Throws<ArgumentException>(() =>
            NewConfig(mode: ServiceFeeMode.PercentOfOrder, percent: null));

        // Fixed modes REQUIRE ServiceFeeFixedVnd.
        Assert.Throws<ArgumentException>(() =>
            NewConfig(mode: ServiceFeeMode.FixedPerOrder, percent: null, fixedVnd: null));
        Assert.Throws<ArgumentException>(() =>
            NewConfig(mode: ServiceFeeMode.FixedPerVisit, percent: null, fixedVnd: null));

        // None mode requires BOTH null.
        Assert.Throws<ArgumentException>(() =>
            NewConfig(mode: ServiceFeeMode.None, percent: 5m));
        Assert.Throws<ArgumentException>(() =>
            NewConfig(mode: ServiceFeeMode.None, percent: null, fixedVnd: 1000m));

        // EffectiveTo before EffectiveFrom → reject.
        var from = DateTime.UtcNow;
        Assert.Throws<ArgumentException>(() =>
            TenantPriorityConfig.Create(new TenantId(TenantA), ServiceFeeMode.PercentOfOrder,
                5m, null, from, 1, "bad range", OwnerUser, effectiveTo: from.AddMinutes(-1)));
    }

    // ── T5–T9: Order.ApplyPriorityServiceFee + gating ───────────────────────

    [Fact(DisplayName = "T5: ApplyPriorityServiceFee → snapshot fields + TotalAmount bump")]
    public void T5_ApplyFee_Snapshot_And_Total()
    {
        var order = NewOrder(unitPrice: 200_000m); // SubTotal 200k, VAT 20k → Total 220k
        decimal before = order.TotalAmount;

        order.ApplyPriorityServiceFee(10_000m, configVersion: 3, sessionId: Guid.NewGuid());

        order.PriorityServiceFee.Should().Be(10_000m);
        order.PriorityServiceFeeConfigVersion.Should().Be(3);
        order.TotalAmount.Should().Be(before + 10_000m);
        order.PrioritySessionId.Should().NotBeNull();
    }

    [Fact(DisplayName = "T6: PercentOfOrder 5% on (subTotal−discount)")]
    public void T6_Percent_Compute()
    {
        var cfg = NewConfig(percent: 5m);
        var svc = NewService(VanAnDbContextTestFactory.Create());

        // 5% of 200,000 − 20,000 discount = 5% of 180,000 = 9,000
        svc.ComputeFee(cfg, subTotal: 200_000m, discountAmount: 20_000m).Should().Be(9_000m);
    }

    [Fact(DisplayName = "T7: FixedPerOrder flat 15k regardless of order size")]
    public void T7_Fixed_Compute()
    {
        var cfg = NewConfig(mode: ServiceFeeMode.FixedPerOrder, percent: null, fixedVnd: 15_000m);
        var svc = NewService(VanAnDbContextTestFactory.Create());

        svc.ComputeFee(cfg, subTotal: 50_000m, discountAmount: 0m).Should().Be(15_000m);
        svc.ComputeFee(cfg, subTotal: 5_000_000m, discountAmount: 0m).Should().Be(15_000m);
    }

    [Fact(DisplayName = "T8: tenant flag OFF → service returns no-fee (zero) even with config")]
    public async Task T8_FlagOff_NoFee()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        await SeedTenantAsync(scope, TenantA);
        scope.Context.TenantPriorityConfigs.Add(NewConfig(percent: 5m));
        await scope.Context.SaveChangesAsync();
        scope.Context.ChangeTracker.Clear();

        var svc = NewService(scope);
        // flagOff=true simulates Priority_Enabled OFF → no fee, no throw.
        var result = await svc.ResolveAndComputeAsync(new TenantId(TenantA), DateTime.UtcNow,
            subTotal: 200_000m, discountAmount: 0m, tenantFlagOn: false);
        result.Applies.Should().BeFalse();
        result.FeeAmount.Should().Be(0m);
    }

    [Fact(DisplayName = "T9: no config → fee không áp dụng")]
    public async Task T9_NoConfig_NoFee()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        await SeedTenantAsync(scope, TenantA);
        var svc = NewService(scope);

        var result = await svc.ResolveAndComputeAsync(new TenantId(TenantA), DateTime.UtcNow,
            200_000m, 0m, tenantFlagOn: true);
        result.Applies.Should().BeFalse();
        result.FeeAmount.Should().Be(0m);
    }

    // ── T10–T13: rounding + resolution ─────────────────────────────────────

    [Fact(DisplayName = "T10: rounding AwayFromZero to whole đồng")]
    public void T10_Rounding_AwayFromZero()
    {
        var svc = NewService(VanAnDbContextTestFactory.Create());
        // 7.5% of 999đ = 74.925 → 75 (AwayFromZero)
        var cfg = NewConfig(percent: 7.5m);
        svc.ComputeFee(cfg, subTotal: 999m, discountAmount: 0m).Should().Be(75m);

        // 5% of 10,010 = 500.5 → 501
        var cfg5 = NewConfig(percent: 5m);
        svc.ComputeFee(cfg5, subTotal: 10_010m, discountAmount: 0m).Should().Be(501m);
    }

    [Fact(DisplayName = "T11: percent=0 → fee 0; None mode → 0; base<=0 → 0")]
    public void T11_Zero_Cases()
    {
        var svc = NewService(VanAnDbContextTestFactory.Create());

        svc.ComputeFee(NewConfig(percent: 0m), 200_000m, 0m).Should().Be(0m);
        svc.ComputeFee(NewConfig(mode: ServiceFeeMode.None, percent: null), 200_000m, 0m).Should().Be(0m);
        // Discount ≥ subTotal → base 0 → fee 0 (không âm).
        svc.ComputeFee(NewConfig(percent: 5m), 100_000m, 200_000m).Should().Be(0m);
    }

    [Fact(DisplayName = "T12: resolve newest effective version — v2 thay v1, future v3 chưa áp")]
    public async Task T12_Resolve_LatestEffective()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        await SeedTenantAsync(scope, TenantA);
        var now = DateTime.UtcNow;

        var svc = NewService(scope);
        await svc.UpsertConfigAsync(new TenantId(TenantA), ServiceFeeMode.PercentOfOrder,
            3m, null, now.AddHours(-2), "v1", OwnerUser);
        await svc.UpsertConfigAsync(new TenantId(TenantA), ServiceFeeMode.PercentOfOrder,
            5m, null, now.AddHours(-1), "v2", OwnerUser);

        scope.Context.ChangeTracker.Clear();
        var resolved = await svc.ResolveConfigAsync(new TenantId(TenantA), now);
        resolved.Should().NotBeNull();
        resolved!.Version.Should().Be(2);
        resolved.ServiceFeePercent.Should().Be(5m);

        // Prior version closed by the new row's EffectiveFrom.
        var v1 = await scope.Context.TenantPriorityConfigs
            .IgnoreQueryFilters()
            .SingleAsync(c => c.TenantId == new TenantId(TenantA) && c.Version == 1);
        v1.EffectiveTo.Should().NotBeNull();
        v1.EffectiveTo.Should().Be(resolved.EffectiveFrom);
    }

    [Fact(DisplayName = "T13: tenant isolation — config tenant A không lọt sang tenant B")]
    public async Task T13_TenantIsolation()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        await SeedTenantAsync(scope, TenantA);
        var svc = NewService(scope);
        await svc.UpsertConfigAsync(new TenantId(TenantA), ServiceFeeMode.PercentOfOrder,
            5m, null, DateTime.UtcNow.AddHours(-1), "v1", OwnerUser);

        // Tenant B resolves nothing (global filter).
        scope.TenantProvider!.SetTenant(TenantB);
        (await svc.ResolveConfigAsync(new TenantId(TenantB), DateTime.UtcNow)).Should().BeNull();

        // Even with IgnoreQueryFilters cross-tenant reads only return A's rows.
        var all = await scope.Context.TenantPriorityConfigs.IgnoreQueryFilters().ToListAsync();
        all.Should().OnlyContain(c => c.TenantId == new TenantId(TenantA));
    }

    // ── T14–T15: determinism + flag-OFF byte-identical ─────────────────────

    [Fact(DisplayName = "T14: repeated resolve/compute deterministic — same snapshot")]
    public async Task T14_Deterministic_Resolve()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        await SeedTenantAsync(scope, TenantA);
        var svc = NewService(scope);
        await svc.UpsertConfigAsync(new TenantId(TenantA), ServiceFeeMode.PercentOfOrder,
            5m, null, DateTime.UtcNow.AddHours(-1), "v1", OwnerUser);
        // PR3A: fee chỉ thu sau khi kế toán trưởng xác nhận checklist.
        await svc.ConfirmAccountantChecklistAsync(new TenantId(TenantA), "Người KT", OwnerUser);
        scope.Context.ChangeTracker.Clear();

        var at = DateTime.UtcNow;
        var r1 = await svc.ResolveAndComputeAsync(new TenantId(TenantA), at, 200_000m, 0m, tenantFlagOn: true);
        var r2 = await svc.ResolveAndComputeAsync(new TenantId(TenantA), at, 200_000m, 0m, tenantFlagOn: true);
        r1.FeeAmount.Should().Be(r2.FeeAmount);
        r1.ConfigVersion.Should().Be(r2.ConfigVersion);
        r1.FeeAmount.Should().Be(10_000m);
    }

    [Fact(DisplayName = "T15: no-fee path leaves order totals byte-identical (regression)")]
    public void T15_NoFee_ByteIdentical()
    {
        var order = NewOrder(unitPrice: 123_456m, qty: 2);
        decimal subTotal = order.SubTotal, vat = order.TotalVatAmount, total = order.TotalAmount;

        // Không gọi ApplyPriorityServiceFee → snapshot null, totals nguyên.
        order.PriorityServiceFee.Should().BeNull();
        order.PriorityServiceFeeConfigVersion.Should().BeNull();
        order.PrioritySessionId.Should().BeNull();
        order.SubTotal.Should().Be(subTotal);
        order.TotalVatAmount.Should().Be(vat);
        order.TotalAmount.Should().Be(total);
    }

    // ── T16–T19: accounting -FEE / -FEE-VAT / -FEE-REV ─────────────────────

    private readonly Mock<IOrderRepository> _orderRepo = new();
    private readonly Mock<IAccountingService> _acct = new();
    private readonly Mock<IHKDBookRepository> _hkd = new();
    private readonly Mock<IAccountingEntryRepository> _entryRepo = new();
    private readonly List<(string? Ref, string? Account, decimal Amount)> _revenueCalls = [];

    private OrderService BuildOrderService(VanAn.CoreHub.Infrastructure.IAccountingDbContext? db)
    {
        _acct.Setup(a => a.CreateRevenueEntryAsync(
                It.IsAny<TenantId>(), It.IsAny<AccountingPeriod>(), It.IsAny<decimal>(), It.IsAny<string>(),
                It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<IndustrySector?>(), It.IsAny<DateTime?>(),
                It.IsAny<string?>(), It.IsAny<string?>()))
            .Callback<TenantId, AccountingPeriod, decimal, string, string?, string?, IndustrySector?, DateTime?, string?, string?>(
                (_, _, amount, _, account, reference, _, _, _, _) => _revenueCalls.Add((reference, account, amount)))
            .ReturnsAsync(new VanAn.Shared.DTOs.AccountingEntryDto { AccountCode = "" });
        return new OrderService(_orderRepo.Object, _acct.Object, _hkd.Object, _entryRepo.Object,
            NullLogger<OrderService>.Instance, accountingDbContext: db);
    }

    [Fact(DisplayName = "T16: payment trên đơn fee → -FEE + -FEE-VAT entries, tổng = PriorityServiceFee")]
    public async Task T16_Fee_Accounting_Entries()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        scope.TenantProvider!.SetTenant(TenantA);
        var svc = BuildOrderService(scope.AccountingContext!);
        var order = NewOrder(unitPrice: 100_000m); // net 100k, VAT 10k → 110k + fee 11k = 121k
        order.ApplyPriorityServiceFee(11_000m, configVersion: 1, sessionId: null);

        var payment = await svc.RecordOrderPaymentAsync(order, 121_000m, "CASH", "TXN-FEE");
        await svc.GenerateForPaymentAsync(order, payment!, new TenantId(TenantA));

        string pmtRef = $"{order.Id}-PMT-{payment!.Id:N}";
        var feeLine = _revenueCalls.SingleOrDefault(c => c.Ref == $"{pmtRef}-FEE");
        var feeVat = _revenueCalls.SingleOrDefault(c => c.Ref == $"{pmtRef}-FEE-VAT");
        feeLine.Should().NotBeNull("-FEE entry phải được tạo");
        feeVat.Should().NotBeNull("-FEE-VAT entry phải được tạo");
        feeLine!.Amount.Should().Be(10_000m);   // net = 11,000 / 1.1
        feeVat!.Amount.Should().Be(1_000m);     // vat = remainder
        feeLine.Amount.Should().BeGreaterThan(0);
        (feeLine.Amount + feeVat.Amount).Should().Be(11_000m);
        feeVat.Account.Should().Be("3331");
    }

    [Fact(DisplayName = "T17: refund → fee entries reversed (-FEE-REV)")]
    public async Task T17_Fee_Reversal_On_Refund()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        scope.TenantProvider!.SetTenant(TenantA);
        var svc = BuildOrderService(scope.AccountingContext!);
        var order = NewOrder(unitPrice: 100_000m);
        order.ApplyPriorityServiceFee(11_000m, configVersion: 1, sessionId: null);

        var payment = await svc.RecordOrderPaymentAsync(order, 121_000m, "CASH", "TXN-FEE-REV");
        await svc.GenerateForPaymentAsync(order, payment!, new TenantId(TenantA));

        // Refund → reversal entries reference gốc + -REV suffix.
        await svc.GenerateRefundForPaymentAsync(order, payment!, new TenantId(TenantA), "test refund");

        var revs = _revenueCalls.Where(c => c.Ref != null && c.Ref.Contains("-FEE") && c.Ref.Contains("-REV")).ToList();
        revs.Should().HaveCount(2, "cả -FEE và -FEE-VAT phải có reversal");
        revs.Sum(r => r.Amount).Should().Be(-11_000m);
    }

    [Fact(DisplayName = "T18: đơn KHÔNG fee → không entry -FEE nào (byte-identical)")]
    public async Task T18_NoFee_NoFeeEntries()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        scope.TenantProvider!.SetTenant(TenantA);
        var svc = BuildOrderService(scope.AccountingContext!);
        var order = NewOrder(unitPrice: 100_000m); // no fee applied

        var payment = await svc.RecordOrderPaymentAsync(order, 110_000m, "CASH", "TXN-NOFEE");
        await svc.GenerateForPaymentAsync(order, payment!, new TenantId(TenantA));

        _revenueCalls.Where(c => c.Ref != null && c.Ref.Contains("-FEE")).Should().BeEmpty();
    }

    [Fact(DisplayName = "T19: partial payment phân bổ fee sau net+VAT — fee line đúng số")]
    public async Task T19_PartialPayment_FeeAllocation()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        scope.TenantProvider!.SetTenant(TenantA);
        var svc = BuildOrderService(scope.AccountingContext!);
        var order = NewOrder(unitPrice: 100_000m); // cashOwed = 110k + fee 11k = 121k
        order.ApplyPriorityServiceFee(11_000m, configVersion: 1, sessionId: null);

        // Payment 1: 60k → VAT 10k + net 50k; fee chưa được trả → KHÔNG có -FEE.
        var p1 = await svc.RecordOrderPaymentAsync(order, 60_000m, "CASH", "TXN-P1");
        await svc.GenerateForPaymentAsync(order, p1!, new TenantId(TenantA));
        _revenueCalls.Where(c => c.Ref != null && c.Ref.Contains("-FEE")).Should().BeEmpty();

        // Payment 2: 61k → net 50k còn lại + fee 11k → -FEE net 10k + -FEE-VAT 1k.
        var p2 = await svc.RecordOrderPaymentAsync(order, 61_000m, "CASH", "TXN-P2");
        await svc.GenerateForPaymentAsync(order, p2!, new TenantId(TenantA));
        string pmtRef = $"{order.Id}-PMT-{p2!.Id:N}";
        _revenueCalls.SingleOrDefault(c => c.Ref == $"{pmtRef}-FEE")!.Amount.Should().Be(10_000m);
        _revenueCalls.SingleOrDefault(c => c.Ref == $"{pmtRef}-FEE-VAT")!.Amount.Should().Be(1_000m);
    }

    // ── T20–T22: upsert append-only + isolation ─────────────────────────────

    [Fact(DisplayName = "T20: UpsertConfigAsync append-only — row cũ không bị sửa, chỉ đóng EffectiveTo")]
    public async Task T20_Upsert_AppendOnly()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        await SeedTenantAsync(scope, TenantA);
        var svc = NewService(scope);

        var v1 = await svc.UpsertConfigAsync(new TenantId(TenantA), ServiceFeeMode.PercentOfOrder,
            3m, null, DateTime.UtcNow.AddHours(-2), "v1", OwnerUser);
        var v1Percent = v1.ServiceFeePercent;
        var v1From = v1.EffectiveFrom;

        var v2 = await svc.UpsertConfigAsync(new TenantId(TenantA), ServiceFeeMode.FixedPerOrder,
            null, 20_000m, DateTime.UtcNow.AddHours(-1), "v2", OwnerUser);

        scope.Context.ChangeTracker.Clear();
        var reread = await scope.Context.TenantPriorityConfigs
            .IgnoreQueryFilters()
            .SingleAsync(c => c.Id == v1.Id);
        reread.ServiceFeePercent.Should().Be(v1Percent, "giá trị gốc append-only không đổi");
        reread.EffectiveFrom.Should().Be(v1From);
        reread.EffectiveTo.Should().Be(v2.EffectiveFrom, "row cũ chỉ được đóng bằng EffectiveTo");
        v2.Version.Should().Be(2);
    }

    [Fact(DisplayName = "T21: upsert tenant B không đụng version chain của tenant A")]
    public async Task T21_Upsert_TenantIsolation()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        await SeedTenantAsync(scope, TenantA);
        await SeedTenantAsync(scope, TenantB);
        var svc = NewService(scope);

        await svc.UpsertConfigAsync(new TenantId(TenantA), ServiceFeeMode.PercentOfOrder,
            5m, null, DateTime.UtcNow.AddHours(-1), "A-v1", OwnerUser);
        var bV1 = await svc.UpsertConfigAsync(new TenantId(TenantB), ServiceFeeMode.FixedPerOrder,
            null, 30_000m, DateTime.UtcNow.AddHours(-1), "B-v1", OwnerUser);

        bV1.Version.Should().Be(1, "tenant B bắt đầu chain riêng");
        var aRows = await scope.Context.TenantPriorityConfigs
            .IgnoreQueryFilters()
            .Where(c => c.TenantId == new TenantId(TenantA)).ToListAsync();
        aRows.Should().HaveCount(1);
        aRows[0].EffectiveTo.Should().BeNull("chain của A không bị đóng bởi upsert của B");
    }

    [Fact(DisplayName = "T22: EffectiveFrom tương lai → chưa được resolve")]
    public async Task T22_FutureEffective_NotResolved()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        await SeedTenantAsync(scope, TenantA);
        var svc = NewService(scope);
        await svc.UpsertConfigAsync(new TenantId(TenantA), ServiceFeeMode.PercentOfOrder,
            5m, null, DateTime.UtcNow.AddDays(1), "future", OwnerUser);

        (await svc.ResolveConfigAsync(new TenantId(TenantA), DateTime.UtcNow)).Should().BeNull();
    }

    // ── T23–T26: card gaps — double-apply, no-retroactive, dedupe, AC-11 scan ──

    [Fact(DisplayName = "T23: ApplyPriorityServiceFee gọi 2 lần → throw (card T12)")]
    public void T23_DoubleApply_Throws()
    {
        var order = NewOrder();
        order.ApplyPriorityServiceFee(10_000m, configVersion: 1, sessionId: null);

        var act = () => order.ApplyPriorityServiceFee(5_000m, configVersion: 2, sessionId: null);
        act.Should().Throw<InvalidOperationException>();
        order.PriorityServiceFee.Should().Be(10_000m, "snapshot v1 giữ nguyên");
        order.PriorityServiceFeeConfigVersion.Should().Be(1);
    }

    [Fact(DisplayName = "T24: no-retroactive — order snapshot v1 không đổi khi config → v2 (card T14)")]
    public async Task T24_NoRetroactive_SnapshotStable()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        await SeedTenantAsync(scope, TenantA);
        var svc = NewService(scope);
        await svc.UpsertConfigAsync(new TenantId(TenantA), ServiceFeeMode.PercentOfOrder,
            5m, null, DateTime.UtcNow.AddHours(-2), "v1", OwnerUser);
        await svc.ConfirmAccountantChecklistAsync(new TenantId(TenantA), "Người KT", OwnerUser);

        // Order tạo ở v1 → snapshot 5% của 200k = 10k.
        var r1 = await svc.ResolveAndComputeAsync(new TenantId(TenantA), DateTime.UtcNow,
            200_000m, 0m, tenantFlagOn: true);
        var order = NewOrder(unitPrice: 200_000m);
        order.ApplyPriorityServiceFee(r1.FeeAmount, r1.ConfigVersion!.Value, sessionId: null);

        // Owner đổi config → v2 8% (version mới phải confirm lại — mức phí mới cần ký mới).
        await svc.UpsertConfigAsync(new TenantId(TenantA), ServiceFeeMode.PercentOfOrder,
            8m, null, DateTime.UtcNow, "v2", OwnerUser);
        await svc.ConfirmAccountantChecklistAsync(new TenantId(TenantA), "Người KT", OwnerUser);
        var r2 = await svc.ResolveAndComputeAsync(new TenantId(TenantA), DateTime.UtcNow,
            200_000m, 0m, tenantFlagOn: true);
        r2.ConfigVersion.Should().Be(2);
        r2.FeeAmount.Should().Be(16_000m);

        // Order cũ vẫn snapshot v1 — không retroactive.
        order.PriorityServiceFee.Should().Be(10_000m);
        order.PriorityServiceFeeConfigVersion.Should().Be(1);
    }

    [Fact(DisplayName = "T25: GenerateForPaymentAsync gọi 2 lần → dedupe theo paymentRef (card T17)")]
    public async Task T25_GenerateForPayment_Idempotent()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        scope.TenantProvider!.SetTenant(TenantA);
        var svc = BuildOrderService(scope.AccountingContext!);
        var order = NewOrder(unitPrice: 100_000m);
        order.ApplyPriorityServiceFee(11_000m, configVersion: 1, sessionId: null);

        var payment = await svc.RecordOrderPaymentAsync(order, 121_000m, "CASH", "TXN-DEDUP");
        await svc.GenerateForPaymentAsync(order, payment!, new TenantId(TenantA));
        int firstCount = _revenueCalls.Count;

        // Repo báo đã có entries → second call phải skip hoàn toàn.
        _entryRepo.Setup(r => r.ExistsByReferenceAsync(It.IsAny<TenantId>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);
        await svc.GenerateForPaymentAsync(order, payment!, new TenantId(TenantA));

        _revenueCalls.Should().HaveCount(firstCount, "không entry trùng khi reference đã tồn tại");
    }

    [Fact(DisplayName = "T26: AC-11 scan — không mức phí hardcode ngoài FEE-CEILING-GUARD constants")]
    public void T26_NoHardcodedFee_Scan()
    {
        // AC-11: mọi mức phí phải đọc từ TenantPriorityConfig — literals trong fee/priority
        // context chỉ được phép là ceiling constants có marker FEE-CEILING-GUARD.
        var repoRoot = System.IO.Path.GetFullPath(System.IO.Path.Combine(AppContext.BaseDirectory, "../../../../.."));
        var scanDirs = new[] { "1_Shared", "2_Gateway", "3_CoreHub", "5_WebApps" };
        var contextPattern = new System.Text.RegularExpressions.Regex(
            @"PriorityServiceFee|ServiceFeePercent|ServiceFeeFixedVnd|TenantPriorityConfig|priority[_ ]?fee|feeOwed|feeThis|feeNet|feeVat",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        var literalPattern = new System.Text.RegularExpressions.Regex(
            @"\b\d[\d_]*(\.\d+)?m\b"); // C# decimal literal như 5m / 10_000m / 0.05m

        var violations = new List<string>();
        foreach (var dir in scanDirs)
        {
            var root = System.IO.Path.Combine(repoRoot, dir);
            if (!System.IO.Directory.Exists(root)) continue;
            foreach (var file in System.IO.Directory.EnumerateFiles(root, "*.cs", System.IO.SearchOption.AllDirectories))
            {
                if (file.Contains($"{System.IO.Path.DirectorySeparatorChar}obj{System.IO.Path.DirectorySeparatorChar}")
                    || file.Contains($"{System.IO.Path.DirectorySeparatorChar}bin{System.IO.Path.DirectorySeparatorChar}")
                    || file.Contains($"{System.IO.Path.DirectorySeparatorChar}Migrations{System.IO.Path.DirectorySeparatorChar}"))
                    continue;
                var lines = System.IO.File.ReadAllLines(file);
                for (var i = 0; i < lines.Length; i++)
                {
                    var line = lines[i];
                    if (!contextPattern.IsMatch(line)) continue;
                    // Chỉ flag literal ≠ 0 — 0m là fallback/sentinel, không phải mức phí.
                    bool hasNonZeroLiteral = literalPattern.Matches(line).Any(m =>
                        decimal.TryParse(m.Value.TrimEnd('m').Replace("_", ""), out var v) && v != 0m);
                    if (!hasNonZeroLiteral) continue;
                    // Whitelist: marker trong 3 dòng trước (comment hoặc cùng dòng) —
                    // FEE-CEILING-GUARD (trần cấu hình) | FEE-VAT-RATE (VAT divisor 10%).
                    var window = string.Join('\n', lines.Skip(Math.Max(0, i - 3)).Take(4));
                    if (window.Contains("FEE-CEILING-GUARD") || window.Contains("FEE-VAT-RATE")) continue;
                    violations.Add($"{file}:{i + 1} {line.Trim()}");
                }
            }
        }
        violations.Should().BeEmpty(
            "mức phí phải đọc từ TenantPriorityConfig — literals cần marker FEE-CEILING-GUARD:\n" +
            string.Join('\n', violations));
    }

    // ── PR3A (card §4.4 + §6 T12/T13): kế-toán-trưởng checklist — BLOCKING GATE ──
    // Fee chỉ thu khi TenantPriorityConfig.AccountantConfirmedAt != null.
    // Chưa confirm → ResolveAndComputeAsync Applies=false (checkout không thu).

    [Fact(DisplayName = "T30 (card T12a): config chưa confirm → fee Applies=false dù mode hợp lệ")]
    public async Task T30_Unconfirmed_FeeBlocked()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        await SeedTenantAsync(scope, TenantA);
        var svc = NewService(scope);
        await svc.UpsertConfigAsync(new TenantId(TenantA), ServiceFeeMode.PercentOfOrder,
            5m, null, DateTime.UtcNow.AddHours(-1), "v1", OwnerUser);

        var r = await svc.ResolveAndComputeAsync(new TenantId(TenantA), DateTime.UtcNow,
            200_000m, 0m, tenantFlagOn: true);

        r.Applies.Should().BeFalse("kế toán trưởng chưa xác nhận — gate blocking");
        r.FeeAmount.Should().Be(0m);
        r.Config.Should().NotBeNull("UI cần Config để hiển thị cảnh báo 'chưa thu được phí'");
    }

    [Fact(DisplayName = "T31 (card T12b): confirm checklist → fee tính bình thường")]
    public async Task T31_Confirmed_FeeApplies()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        await SeedTenantAsync(scope, TenantA);
        var svc = NewService(scope);
        await svc.UpsertConfigAsync(new TenantId(TenantA), ServiceFeeMode.PercentOfOrder,
            5m, null, DateTime.UtcNow.AddHours(-1), "v1", OwnerUser);
        await svc.ConfirmAccountantChecklistAsync(new TenantId(TenantA), "Nguyễn Kế Toán", OwnerUser);

        var r = await svc.ResolveAndComputeAsync(new TenantId(TenantA), DateTime.UtcNow,
            200_000m, 0m, tenantFlagOn: true);

        r.Applies.Should().BeTrue();
        r.FeeAmount.Should().Be(10_000m);
    }

    [Fact(DisplayName = "T32 (card T12c): unconfirm → ngừng thu ngay order mới")]
    public async Task T32_Unconfirm_StopsFee()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        await SeedTenantAsync(scope, TenantA);
        var svc = NewService(scope);
        await svc.UpsertConfigAsync(new TenantId(TenantA), ServiceFeeMode.PercentOfOrder,
            5m, null, DateTime.UtcNow.AddHours(-1), "v1", OwnerUser);
        await svc.ConfirmAccountantChecklistAsync(new TenantId(TenantA), "Nguyễn Kế Toán", OwnerUser);
        await svc.UnconfirmAccountantChecklistAsync(new TenantId(TenantA), OwnerUser);

        var r = await svc.ResolveAndComputeAsync(new TenantId(TenantA), DateTime.UtcNow,
            200_000m, 0m, tenantFlagOn: true);
        r.Applies.Should().BeFalse();
    }

    [Fact(DisplayName = "T33 (card T13a): confirm/unconfirm → outbox PriorityConfigChanged để sync replica")]
    public async Task T33_Confirm_EnqueuesSync()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        await SeedTenantAsync(scope, TenantA);
        var outbox = new Mock<VanAn.CoreHub.Infrastructure.Messaging.IOutboxRepository>();
        var svc = new TenantPriorityConfigService(scope.Context, null, outbox.Object);
        await svc.UpsertConfigAsync(new TenantId(TenantA), ServiceFeeMode.PercentOfOrder,
            5m, null, DateTime.UtcNow.AddHours(-1), "v1", OwnerUser);
        outbox.Invocations.Clear();

        await svc.ConfirmAccountantChecklistAsync(new TenantId(TenantA), "Nguyễn Kế Toán", OwnerUser);
        outbox.Verify(o => o.EnqueueAsync(
            It.Is<OutboxEvent>(e => e.EventType == EventTypes.PriorityConfigChanged
                && e.EventData.Contains("accountantConfirm")),
            It.IsAny<CancellationToken>()), Times.Once);

        outbox.Invocations.Clear();
        await svc.UnconfirmAccountantChecklistAsync(new TenantId(TenantA), OwnerUser);
        outbox.Verify(o => o.EnqueueAsync(
            It.Is<OutboxEvent>(e => e.EventType == EventTypes.PriorityConfigChanged
                && e.EventData.Contains("accountantConfirm")),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact(DisplayName = "T34 (card T13b): confirm thiếu tên → reject; tenant chưa config → not-found")]
    public async Task T34_Confirm_Guards()
    {
        using var scope = VanAnDbContextTestFactory.Create();
        await SeedTenantAsync(scope, TenantA);
        var svc = NewService(scope);
        await svc.UpsertConfigAsync(new TenantId(TenantA), ServiceFeeMode.PercentOfOrder,
            5m, null, DateTime.UtcNow.AddHours(-1), "v1", OwnerUser);

        await Assert.ThrowsAsync<ArgumentException>(() =>
            svc.ConfirmAccountantChecklistAsync(new TenantId(TenantA), "  ", OwnerUser));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            svc.ConfirmAccountantChecklistAsync(new TenantId(TenantB), "Người KT", OwnerUser));
    }

    [Fact(DisplayName = "T35: domain — confirm/unconfirm trên version đã đóng → throw")]
    public void T35_Confirm_ClosedVersion_Throws()
    {
        var config = NewConfig(effectiveFrom: DateTime.UtcNow.AddHours(-2));
        config.CloseAt(DateTime.UtcNow.AddHours(-1));

        Assert.Throws<InvalidOperationException>(() =>
            config.ConfirmAccountantChecklist("Người KT", OwnerUser, DateTime.UtcNow));
        Assert.Throws<InvalidOperationException>(() => config.UnconfirmAccountantChecklist());
    }
}
