using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using VanAn.CoreHub.Infrastructure;
using VanAn.CoreHub.Services;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Aggregates.SystemSettingAggregate;
using VanAn.Shared.Domain.Aggregates.TenantAggregate;
using VanAn.Shared.Domain.Aggregates.WalletAggregate;
using VanAn.Shared.Domain.Common;
using Xunit;
using Tenant = VanAn.Shared.Domain.Aggregates.TenantAggregate.Tenant;

namespace VanAn.Core.Tests.Community;

/// <summary>
/// A1 TNCN WITHHOLDING (task_p1_tncn_withholding — TT 111/2013 sửa TT 92/2015):
/// chi trả cá nhân ≥ threshold → khấu trừ rate% tại nguồn.
/// Payee có MST (Customer.TaxCode) → HKD/pháp nhân → không khấu trừ (tự kê khai).
/// Ledger invariant: gross = net + withheld · idempotent per WithdrawalRequest.
/// </summary>
public class TncnWithholdingTests : IDisposable
{
    private readonly SqliteConnection _connection;
    private readonly VanAnDbContext _context;
    private readonly StubTenantProvider _tenantProvider;
    private readonly TncnWithholdingService _service;
    private static readonly Guid TenantGuid = Guid.Parse("00000000-0000-0000-0000-000000000001");
    private static readonly Guid OtherTenantGuid = Guid.Parse("00000000-0000-0000-0000-000000000099");
    private readonly TenantId _tenantId = new(TenantGuid);

    public TncnWithholdingTests()
    {
        _connection = new SqliteConnection($"DataSource=test_{Guid.NewGuid()};Mode=Memory;Cache=Shared");
        _connection.Open();
        var efServiceProvider = new ServiceCollection().AddEntityFrameworkSqlite().BuildServiceProvider();
        var options = new DbContextOptionsBuilder<VanAnDbContext>()
            .UseInternalServiceProvider(efServiceProvider).UseSqlite(_connection)
            .ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        _context = new VanAnDbContext(options);
        _context.Database.EnsureCreated();
        _tenantProvider = new StubTenantProvider(TenantGuid);
        _service = new TncnWithholdingService(_context, _tenantProvider, NullLogger<TncnWithholdingService>.Instance);
    }

    public void Dispose()
    {
        _context.Dispose();
        _connection.Dispose();
    }

    private static void SetProp<T>(T obj, string propName, object? value)
        => typeof(T).GetProperty(propName)?.SetValue(obj, value);

    private async Task SeedTenantAsync()
    {
        _context.Tenants.Add(Tenant.CreateCompany(_tenantId, "TNCN Test Tenant", TenantSettings.Empty()));
        await _context.SaveChangesAsync();
    }

    private async Task<Customer> SeedCustomerAsync(string? taxCode = null)
    {
        var c = new Customer(_tenantId, "Nguyễn Văn A", "0901234567");
        if (taxCode is not null) c.SetTaxCode(taxCode);
        _context.Customers.Add(c);
        await _context.SaveChangesAsync();
        return c;
    }

    private async Task EnableConfigAsync(decimal rate = 0.10m, decimal threshold = 2_000_000m)
    {
        await _service.SaveConfigAsync(TenantGuid, new TncnWithholdingConfig(true, rate, threshold));
    }

    // ─── Compute ─────────────────────────────────────────────────────────────

    [Fact(DisplayName = "A1-1: Dưới ngưỡng 2tr → không khấu trừ")]
    public async Task Compute_BelowThreshold_NoWithholding()
    {
        await SeedTenantAsync();
        var customer = await SeedCustomerAsync();
        await EnableConfigAsync();

        var r = await _service.ComputeAsync(customer.Id, 1_500_000m);

        Assert.Equal(0m, r.Withheld);
        Assert.Equal(1_500_000m, r.Net);
        Assert.Equal("BelowThreshold", r.Reason);
    }

    [Fact(DisplayName = "A1-2: Cá nhân ≥2tr → khấu trừ 10% tại nguồn")]
    public async Task Compute_Individual_AboveThreshold_10Pct()
    {
        await SeedTenantAsync();
        var customer = await SeedCustomerAsync();
        await EnableConfigAsync();

        var r = await _service.ComputeAsync(customer.Id, 3_000_000m);

        Assert.Equal(300_000m, r.Withheld);
        Assert.Equal(2_700_000m, r.Net);
        Assert.Equal("Withheld", r.Reason);
    }

    [Fact(DisplayName = "A1-3: Payee có MST (HKD/pháp nhân) → không khấu trừ")]
    public async Task Compute_BusinessPayee_NoWithholding()
    {
        await SeedTenantAsync();
        var customer = await SeedCustomerAsync(taxCode: "8123456789");
        await EnableConfigAsync();

        var r = await _service.ComputeAsync(customer.Id, 10_000_000m);

        Assert.Equal(0m, r.Withheld);
        Assert.Equal(10_000_000m, r.Net);
        Assert.Equal("BusinessEntity", r.Reason);
    }

    [Fact(DisplayName = "A1-4: Toggle OFF → pass-through nguyên số tiền")]
    public async Task Compute_Disabled_PassThrough()
    {
        await SeedTenantAsync();
        var customer = await SeedCustomerAsync();
        // Config không bật (default OFF)

        var r = await _service.ComputeAsync(customer.Id, 50_000_000m);

        Assert.Equal(0m, r.Withheld);
        Assert.Equal(50_000_000m, r.Net);
        Assert.Equal("Disabled", r.Reason);
    }

    [Fact(DisplayName = "A1-5: Rate/threshold custom theo config (luật đổi → config đổi)")]
    public async Task Compute_CustomConfig_Applied()
    {
        await SeedTenantAsync();
        var customer = await SeedCustomerAsync();
        await EnableConfigAsync(rate: 0.05m, threshold: 1_000_000m);

        var r = await _service.ComputeAsync(customer.Id, 2_000_000m);

        Assert.Equal(100_000m, r.Withheld);
        Assert.Equal(1_900_000m, r.Net);
    }

    // ─── Record (khi pay) ────────────────────────────────────────────────────

    private async Task<WithdrawalRequest> SeedPaidRequestAsync(Customer customer, decimal amount)
    {
        var req = new WithdrawalRequest(_tenantId, customer.Id, amount);
        req.Approve(Guid.NewGuid());
        _context.WithdrawalRequests.Add(req);
        await _context.SaveChangesAsync();
        return req;
    }

    [Fact(DisplayName = "A1-6: Record tạo entry — ledger invariant gross=net+withheld")]
    public async Task Record_Creates_Entry_Invariant()
    {
        await SeedTenantAsync();
        var customer = await SeedCustomerAsync();
        await EnableConfigAsync();
        var req = await SeedPaidRequestAsync(customer, 5_000_000m);

        var entry = await _service.RecordForPayoutAsync(req);

        Assert.NotNull(entry);
        Assert.Equal(req.Id, entry!.WithdrawalRequestId);
        Assert.Equal(5_000_000m, entry.GrossAmount);
        Assert.Equal(500_000m, entry.WithheldAmount);
        Assert.Equal(4_500_000m, entry.NetAmount);
        Assert.Equal(entry.GrossAmount, entry.NetAmount + entry.WithheldAmount);
        Assert.Equal(0.10m, entry.Rate);
    }

    [Fact(DisplayName = "A1-7: Idempotent — record 2 lần chỉ tạo 1 entry")]
    public async Task Record_Idempotent_Per_Request()
    {
        await SeedTenantAsync();
        var customer = await SeedCustomerAsync();
        await EnableConfigAsync();
        var req = await SeedPaidRequestAsync(customer, 5_000_000m);

        var e1 = await _service.RecordForPayoutAsync(req);
        var e2 = await _service.RecordForPayoutAsync(req);

        Assert.Equal(e1!.Id, e2!.Id);
        Assert.Equal(1, await _context.TncnWithholdings.CountAsync());
    }

    [Fact(DisplayName = "A1-8: Toggle OFF → record trả null (không entry, không lẫn vào sổ)")]
    public async Task Record_Disabled_ReturnsNull()
    {
        await SeedTenantAsync();
        var customer = await SeedCustomerAsync();
        var req = await SeedPaidRequestAsync(customer, 5_000_000m);

        var entry = await _service.RecordForPayoutAsync(req);

        Assert.Null(entry);
        Assert.Equal(0, await _context.TncnWithholdings.CountAsync());
    }

    // ─── Report ──────────────────────────────────────────────────────────────

    [Fact(DisplayName = "A1-9: Report theo kỳ — tổng gross/withheld/net + filter payee")]
    public async Task Report_Aggregates_Per_Period()
    {
        await SeedTenantAsync();
        var c1 = await SeedCustomerAsync();
        var c2 = await SeedCustomerAsync();
        await EnableConfigAsync();
        await _service.RecordForPayoutAsync(await SeedPaidRequestAsync(c1, 4_000_000m));
        await _service.RecordForPayoutAsync(await SeedPaidRequestAsync(c2, 6_000_000m));

        var from = DateTime.UtcNow.AddDays(-1);
        var to = DateTime.UtcNow.AddDays(1);
        var report = await _service.GetReportAsync(TenantGuid, from, to, payeeId: null);

        Assert.Equal(2, report.Items.Count);
        Assert.Equal(10_000_000m, report.TotalGross);
        Assert.Equal(1_000_000m, report.TotalWithheld);
        Assert.Equal(9_000_000m, report.TotalNet);

        var filtered = await _service.GetReportAsync(TenantGuid, from, to, payeeId: c1.Id);
        Assert.Single(filtered.Items);
        Assert.Equal(4_000_000m, filtered.TotalGross);
    }

    [Fact(DisplayName = "A1-10: Tenant isolation — report tenant A không thấy entry tenant B")]
    public async Task Report_Tenant_Isolated()
    {
        await SeedTenantAsync();
        var customer = await SeedCustomerAsync();
        await EnableConfigAsync();

        // Entry của tenant khác (seed trực tiếp)
        var foreignReq = new WithdrawalRequest(new TenantId(OtherTenantGuid), customer.Id, 9_000_000m);
        _context.WithdrawalRequests.Add(foreignReq);
        var foreign = new TncnWithholding(new TenantId(OtherTenantGuid), foreignReq.Id,
            customer.Id, 9_000_000m, 900_000m, 8_100_000m, 0.10m);
        _context.TncnWithholdings.Add(foreign);
        await _context.SaveChangesAsync();

        await _service.RecordForPayoutAsync(await SeedPaidRequestAsync(customer, 4_000_000m));

        var report = await _service.GetReportAsync(TenantGuid,
            DateTime.UtcNow.AddDays(-1), DateTime.UtcNow.AddDays(1), payeeId: null);
        Assert.Single(report.Items);
        Assert.Equal(4_000_000m, report.TotalGross);
    }

    // ─── Pay flow integration (MarkWithdrawalPaid → wallet −gross + entry) ───

    [Fact(DisplayName = "A1-11: MarkPaid → ví −gross + entry withheld + request Paid; pay lại → lỗi")]
    public async Task MarkPaid_Creates_WalletTx_And_WithholdingEntry()
    {
        await SeedTenantAsync();
        var customer = await SeedCustomerAsync();
        await EnableConfigAsync();

        var wallet = new WalletService(_context, _tenantProvider, NullLogger<WalletService>.Instance,
            tncnWithholding: _service);

        // Seed số dư ví: Commission +10tr
        await wallet.CreateTransactionAsync(customer.Id, WalletTransactionType.Commission, 10_000_000m, "seed");
        var req = await wallet.RequestWithdrawalAsync(customer.Id, 5_000_000m);
        await wallet.ApproveWithdrawalAsync(req.Id, Guid.NewGuid());
        await wallet.MarkWithdrawalPaidAsync(req.Id, Guid.NewGuid(), "BANK-001");

        // Ví trừ gross
        var wtx = await _context.WalletTransactions
            .Where(w => w.OwnerId == customer.Id && w.Type == WalletTransactionType.Withdrawal)
            .SingleAsync();
        Assert.Equal(-5_000_000m, wtx.Amount);

        // Entry khấu trừ tồn tại
        var entry = await _context.TncnWithholdings.SingleOrDefaultAsync();
        Assert.NotNull(entry);
        Assert.Equal(500_000m, entry!.WithheldAmount);
        Assert.Equal(4_500_000m, entry.NetAmount);

        // Pay lại → status guard chặn → không khấu trừ 2 lần
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => wallet.MarkWithdrawalPaidAsync(req.Id, Guid.NewGuid(), "BANK-002"));
        Assert.Equal(1, await _context.TncnWithholdings.CountAsync());
    }

    [Fact(DisplayName = "A1-12: DTO lịch sử withdrawal mang theo withheld/net")]
    public async Task WithdrawalDto_Carries_Withheld_Net()
    {
        await SeedTenantAsync();
        var customer = await SeedCustomerAsync();
        await EnableConfigAsync();
        var wallet = new WalletService(_context, _tenantProvider, NullLogger<WalletService>.Instance,
            tncnWithholding: _service);

        await wallet.CreateTransactionAsync(customer.Id, WalletTransactionType.Commission, 10_000_000m, "seed");
        var req = await wallet.RequestWithdrawalAsync(customer.Id, 5_000_000m);
        await wallet.ApproveWithdrawalAsync(req.Id, Guid.NewGuid());
        await wallet.MarkWithdrawalPaidAsync(req.Id, Guid.NewGuid(), "BANK-001");

        var dtos = await wallet.GetWithdrawalsAsync(customer.Id);
        var dto = Assert.Single(dtos);
        Assert.Equal(500_000m, dto.WithheldAmount);
        Assert.Equal(4_500_000m, dto.NetAmount);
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
