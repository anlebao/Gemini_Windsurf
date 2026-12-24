using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using VanAn.CoreHub.Infrastructure;
using VanAn.CoreHub.Services;
using VanAn.CoreHub.Services.Priority;
using VanAn.CoreHub.Tests.TestInfrastructure;
using VanAn.Gateway.Controllers;
using VanAn.Gateway.Services.Priority;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Aggregates.PaymentAggregate;
using VanAn.Shared.Domain.Aggregates.SystemSettingAggregate;
using VanAn.Shared.Domain.Common;
using Xunit;

namespace VanAn.Core.Tests.Priority;

/// <summary>
/// PR6D T1 + audit gap S5: sale-link end-to-end — staff tạo link bằng SĐT khách →
/// payment confirm → membership kích hoạt cho ĐÚNG customer (không nhầm staff/người khác).
/// Controller-level integration test: real InternalPriorityOnboardingController + real
/// PrioritySubscriptionService + hash phone resolution thật.
/// </summary>
public class PriorityOnboardingLinkTests
{
    private static readonly Guid TenantX = Guid.Parse("21000000-0000-0000-0000-0000000000b1");
    private static readonly Guid Staff1 = Guid.Parse("21000000-0000-0000-0000-000000000051");
    private static readonly DateTime T0 = new(2026, 12, 24, 10, 0, 0, DateTimeKind.Utc);
    private const string PhoneA = "0901234567";
    private const string PhoneB = "0917654321";

    private sealed class Fixture : IDisposable
    {
        public TestContextScope Scope { get; }
        public InternalPriorityOnboardingController Controller { get; }
        public PrioritySubscriptionService SubSvc { get; }

        public Fixture()
        {
            Scope = VanAnDbContextTestFactory.Create();

            var wallet = new PriorityCreditWalletService(Scope.Context, NullLogger<PriorityCreditWalletService>.Instance);
            var tenantSettings = new ShopFeatureSettingsService(Scope.Context, NullLogger<ShopFeatureSettingsService>.Instance);
            var gate = new PriorityMechanismGate(Scope.Context, tenantSettings, new MemoryCache(new MemoryCacheOptions()));
            var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["PrioritySubscription:Enabled"] = "true",
                ["PriorityMembership:PendingPaymentTtlHours"] = "72",
                ["PriorityMembership:GraceDays"] = "7",
            }).Build();
            var links = new FakeLinks(Scope.Context);
            SubSvc = new PrioritySubscriptionService(Scope.Context, links, config, null, null,
                NullLogger<PrioritySubscriptionService>.Instance, wallet, gate);
            var grantSvc = new PriorityGrantService(Scope.Context, wallet);
            var staffCheckins = new Mock<IPriorityStaffCheckinService>();

            Controller = new InternalPriorityOnboardingController(
                Scope.Context, SubSvc, grantSvc, staffCheckins.Object)
            {
                ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
            };
        }

        public void Dispose() => Scope.Dispose();

        private sealed class FakeLinks(IVanAnDbContext db) : IPriorityPaymentLinkService
        {
            public async Task<PriorityPaymentLink> CreateLinkAsync(
                Guid subscriptionId, decimal amountVnd, SubscriptionPeriod period, CancellationToken ct = default)
            {
                var url = $"https://pay.test/checkout/{subscriptionId:N}";
                var gp = GatewayPayment.CreateForSubscription(
                    TenantId.Empty, subscriptionId, "fake-tingee", $"fake-ref-{subscriptionId:N}", amountVnd, url);
                db.GatewayPayments.Add(gp);
                await db.SaveChangesAsync(ct);
                return new PriorityPaymentLink(gp.Id, url);
            }
        }
    }

    private static async Task<Guid> SeedCustomerAsync(TestContextScope scope, string phone)
    {
        var customer = new Customer(new TenantId(Guid.Empty), "Khách Test", phone, null);
        scope.Context.Customers.Add(customer);
        await scope.Context.SaveChangesAsync();
        return customer.Id;
    }

    private static async Task SeedPlanAsync(TestContextScope scope)
    {
        var plan = new PriorityPlanCatalog("vip-ticket-week", "Vé tuần", 7, 50_000m, false,
            expiryPolicy: CreditExpiryPolicy.ExpiresWithDuration, mechanism: PriorityMechanism.VipTicket);
        scope.Context.PriorityPlanCatalogs.Add(plan);
        await scope.Context.SaveChangesAsync();
        // Global mechanism ON.
        scope.Context.SystemSettings.Add(new SystemSetting(
            new TenantId(Guid.Empty), $"Priority:Global:{PriorityMechanism.VipTicket}:Enabled", "true"));
        await scope.Context.SaveChangesAsync();
        scope.Context.ChangeTracker.Clear();
    }

    private static async Task ConfirmPaymentAsync(TestContextScope scope, PrioritySubscriptionService svc, Guid subscriptionId)
    {
        var gp = await scope.Context.GatewayPayments.IgnoreQueryFilters()
            .FirstAsync(g => g.ReferenceId == subscriptionId);
        await svc.HandlePaymentConfirmedAsync(gp.Id, T0.AddMinutes(5));
    }

    // T1 (S5 core): sale-link → payment confirm → membership đúng customer
    [Fact]
    public async Task SaleLink_PaymentConfirm_ActivatesCorrectCustomer()
    {
        using var fix = new Fixture();
        var customerA = await SeedCustomerAsync(fix.Scope, PhoneA);
        await SeedPlanAsync(fix.Scope);

        var action = await fix.Controller.CreateOnboardingLink(
            new InternalPriorityOnboardingController.OnboardingLinkRequest(
                TenantX, Staff1, PhoneA, "vip-ticket-week", null), CancellationToken.None);

        var ok = action.Should().BeOfType<OkObjectResult>().Subject;
        var payload = ok.Value!;
        var subscriptionId = (Guid)payload.GetType().GetProperty("subscriptionId")!.GetValue(payload)!;

        // Subscription pending thuộc đúng customer A — KHÔNG phải staff.
        var sub = await fix.Scope.Context.PrioritySubscriptions.IgnoreQueryFilters()
            .FirstAsync(s => s.Id == subscriptionId);
        sub.CustomerId.Should().Be(customerA);
        sub.CustomerId.Should().NotBe(Staff1);

        // Payment confirm → active đúng customer.
        await ConfirmPaymentAsync(fix.Scope, fix.SubSvc, subscriptionId);

        var active = await fix.Scope.Context.PrioritySubscriptions.IgnoreQueryFilters()
            .FirstAsync(s => s.Id == subscriptionId);
        active.Status.Should().Be(PrioritySubscriptionStatus.Active);
        active.CustomerId.Should().Be(customerA);

        // Membership/credit cũng gắn customer A (lot link qua credit account).
        var account = await fix.Scope.Context.PriorityCreditAccounts.IgnoreQueryFilters()
            .FirstOrDefaultAsync(a => a.CustomerId == customerA);
        account.Should().NotBeNull("payment confirm phải tạo credit account cho customer A");
        var creditLots = await fix.Scope.Context.PriorityCreditLots.IgnoreQueryFilters()
            .Where(l => l.AccountId == account!.Id).ToListAsync();
        creditLots.Should().NotBeEmpty("payment confirm phải grant credit lot cho customer A");
    }

    // T2: format phone khác nhau (+84 / spaces) vẫn resolve đúng customer
    [Theory]
    [InlineData("+84901234567")]
    [InlineData("84901234567")]
    [InlineData("0901 234 567")]
    [InlineData("0901-234-567")]
    public async Task SaleLink_PhoneFormatVariants_ResolveSameCustomer(string phoneInput)
    {
        using var fix = new Fixture();
        var customerA = await SeedCustomerAsync(fix.Scope, PhoneA);
        await SeedPlanAsync(fix.Scope);

        var action = await fix.Controller.CreateOnboardingLink(
            new InternalPriorityOnboardingController.OnboardingLinkRequest(
                TenantX, Staff1, phoneInput, "vip-ticket-week", null), CancellationToken.None);

        var ok = action.Should().BeOfType<OkObjectResult>().Subject;
        var customerId = (Guid)ok.Value!.GetType().GetProperty("customerId")!.GetValue(ok.Value)!;
        customerId.Should().Be(customerA);
    }

    // T3: SĐT chưa có tài khoản → 404 customer_not_found
    [Fact]
    public async Task SaleLink_UnknownPhone_Returns404()
    {
        using var fix = new Fixture();
        await SeedPlanAsync(fix.Scope);

        var action = await fix.Controller.CreateOnboardingLink(
            new InternalPriorityOnboardingController.OnboardingLinkRequest(
                TenantX, Staff1, "0999999999", "vip-ticket-week", null), CancellationToken.None);

        var nf = action.Should().BeOfType<NotFoundObjectResult>().Subject;
        nf.Value!.GetType().GetProperty("error")!.GetValue(nf.Value).Should().Be("customer_not_found");
    }

    // T4: 2 customers — link của B không activate A (cross-customer isolation)
    [Fact]
    public async Task SaleLink_TwoCustomers_NoCrossActivation()
    {
        using var fix = new Fixture();
        var customerA = await SeedCustomerAsync(fix.Scope, PhoneA);
        var customerB = await SeedCustomerAsync(fix.Scope, PhoneB);
        await SeedPlanAsync(fix.Scope);

        var action = await fix.Controller.CreateOnboardingLink(
            new InternalPriorityOnboardingController.OnboardingLinkRequest(
                TenantX, Staff1, PhoneB, "vip-ticket-week", null), CancellationToken.None);

        var ok = action.Should().BeOfType<OkObjectResult>().Subject;
        var subscriptionId = (Guid)ok.Value!.GetType().GetProperty("subscriptionId")!.GetValue(ok.Value)!;
        await ConfirmPaymentAsync(fix.Scope, fix.SubSvc, subscriptionId);

        // B active — A không có subscription nào.
        var subsB = await fix.Scope.Context.PrioritySubscriptions.IgnoreQueryFilters()
            .Where(s => s.CustomerId == customerB).ToListAsync();
        subsB.Should().ContainSingle(s => s.Status == PrioritySubscriptionStatus.Active);
        var subsA = await fix.Scope.Context.PrioritySubscriptions.IgnoreQueryFilters()
            .Where(s => s.CustomerId == customerA).ToListAsync();
        subsA.Should().BeEmpty();
    }

    // T5: payment confirm 2 lần (webhook replay) — vẫn 1 credit grant duy nhất cho customer
    [Fact]
    public async Task SaleLink_WebhookReplay_NoDoubleActivation()
    {
        using var fix = new Fixture();
        var customerA = await SeedCustomerAsync(fix.Scope, PhoneA);
        await SeedPlanAsync(fix.Scope);

        var action = await fix.Controller.CreateOnboardingLink(
            new InternalPriorityOnboardingController.OnboardingLinkRequest(
                TenantX, Staff1, PhoneA, "vip-ticket-week", null), CancellationToken.None);
        var ok = action.Should().BeOfType<OkObjectResult>().Subject;
        var subscriptionId = (Guid)ok.Value!.GetType().GetProperty("subscriptionId")!.GetValue(ok.Value)!;

        await ConfirmPaymentAsync(fix.Scope, fix.SubSvc, subscriptionId);
        await ConfirmPaymentAsync(fix.Scope, fix.SubSvc, subscriptionId); // replay

        var account = await fix.Scope.Context.PriorityCreditAccounts.IgnoreQueryFilters()
            .FirstAsync(a => a.CustomerId == customerA);
        var lots = await fix.Scope.Context.PriorityCreditLots.IgnoreQueryFilters()
            .Where(l => l.AccountId == account.Id).ToListAsync();
        lots.Should().HaveCount(1, "webhook replay không được double-grant credit");
    }
    // M3-T1: status endpoint — pending trước payment, active + period end sau confirm
    [Fact]
    public async Task LinkStatus_PendingThenActive_AfterPayment()
    {
        using var fix = new Fixture();
        var customerA = await SeedCustomerAsync(fix.Scope, PhoneA);
        await SeedPlanAsync(fix.Scope);

        var action = await fix.Controller.CreateOnboardingLink(
            new InternalPriorityOnboardingController.OnboardingLinkRequest(
                TenantX, Staff1, PhoneA, "vip-ticket-week", null), CancellationToken.None);
        var ok = action.Should().BeOfType<OkObjectResult>().Subject;
        var subscriptionId = (Guid)ok.Value!.GetType().GetProperty("subscriptionId")!.GetValue(ok.Value)!;

        // Trước payment: pending, isPaid=false.
        var before = await fix.Controller.SubscriptionStatus(subscriptionId, CancellationToken.None);
        var beforeOk = before.Should().BeOfType<OkObjectResult>().Subject;
        ((bool)beforeOk.Value!.GetType().GetProperty("isPaid")!.GetValue(beforeOk.Value)!).Should().BeFalse();
        beforeOk.Value!.GetType().GetProperty("status")!.GetValue(beforeOk.Value)!.ToString()
            .Should().Be("PendingPayment");

        // Sau payment confirm: active, isPaid=true, có period end.
        await ConfirmPaymentAsync(fix.Scope, fix.SubSvc, subscriptionId);
        var after = await fix.Controller.SubscriptionStatus(subscriptionId, CancellationToken.None);
        var afterOk = after.Should().BeOfType<OkObjectResult>().Subject;
        ((bool)afterOk.Value!.GetType().GetProperty("isPaid")!.GetValue(afterOk.Value)!).Should().BeTrue();
        afterOk.Value!.GetType().GetProperty("status")!.GetValue(afterOk.Value)!.ToString()
            .Should().Be("Active");
        var periodEnd = (DateTime?)afterOk.Value!.GetType().GetProperty("currentPeriodEnd")!.GetValue(afterOk.Value);
        periodEnd.Should().NotBeNull();
    }

    // M3-T2: subscription id không tồn tại → 404
    [Fact]
    public async Task LinkStatus_UnknownId_Returns404()
    {
        using var fix = new Fixture();
        var action = await fix.Controller.SubscriptionStatus(Guid.NewGuid(), CancellationToken.None);
        action.Should().BeOfType<NotFoundObjectResult>();
    }

}
