using System.Net;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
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
/// PR-B: onboarding-links contract mới — controller KHÔNG còn tạo subscription lúc gen QR
/// (subscribe xảy ra lúc khách consume magic link, qua endpoint subscribe-plan customer-facing).
/// Contract: forward bootstrap tới ShopERP đúng payload · magicUrl build từ config + tenantId
/// nhúng trong path (multi-VPS routing) · forward fail → passthrough · thiếu config → 503.
/// Activation chain (payment confirm → đúng customer) giữ nguyên ở service-level tests
/// vì PrioritySubscriptionService không đổi — subscribe vẫn qua cùng service đó.
/// </summary>
public class PriorityOnboardingLinkTests
{
    private static readonly Guid TenantX = Guid.Parse("21000000-0000-0000-0000-0000000000b1");
    private static readonly Guid Staff1 = Guid.Parse("21000000-0000-0000-0000-000000000051");
    private static readonly Guid CustomerX = Guid.Parse("21000000-0000-0000-0000-0000000000c1");
    private const string PhoneA = "0901234567";
    private const string MagicBase = "https://priority-demo.timlathay.com";

    private sealed class Fixture : IDisposable
    {
        public TestContextScope Scope { get; }
        public InternalPriorityOnboardingController Controller { get; }
        public Mock<IPrioritySessionGatewayService> SessionGateway { get; } = new();

        public Fixture(bool withMagicConfig = true)
        {
            Scope = VanAnDbContextTestFactory.Create();
            var configData = new Dictionary<string, string?>();
            if (withMagicConfig)
                configData["PriorityOnboarding:MagicBaseUrl"] = MagicBase;
            var config = new ConfigurationBuilder().AddInMemoryCollection(configData).Build();

            var gate = new Mock<IPriorityMechanismGate>();
            gate.Setup(g => g.IsActiveAsync(
                    It.IsAny<PriorityMechanism>(), It.IsAny<Guid?>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(true);

            Controller = new InternalPriorityOnboardingController(
                Scope.Context,
                Mock.Of<IPrioritySubscriptionService>(),
                Mock.Of<IPriorityGrantService>(),
                gate.Object,
                Mock.Of<IPriorityStaffCheckinService>(),
                SessionGateway.Object,
                config)
            {
                ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
            };
        }

        public void Dispose() => Scope.Dispose();

        public void SetupBootstrapOk(string token = "tok-abc")
        {
            var payload = JsonSerializer.Serialize(new
            {
                bootstrapToken = token,
                tokenId = Guid.NewGuid(),
                customerId = CustomerX,
                isNewCustomer = true,
                expiresInSeconds = 1800
            }, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });
            SessionGateway.Setup(s => s.ForwardCreateBootstrapAsync(
                    It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(payload, Encoding.UTF8, "application/json")
                });
        }
    }

    private static object? Prop(object payload, string name)
        => payload.GetType().GetProperty(name)?.GetValue(payload);

    // PR-B T1: forward đúng payload + magicUrl build từ config, tenantId nhúng path
    [Fact]
    public async Task CreateLink_ForwardsBootstrap_AndBuildsMagicUrl()
    {
        using var fix = new Fixture();
        fix.SetupBootstrapOk();

        var action = await fix.Controller.CreateOnboardingLink(
            new InternalPriorityOnboardingController.OnboardingLinkRequest(
                TenantX, Staff1, PhoneA, "vip-ticket-week", null), CancellationToken.None);

        var ok = action.Should().BeOfType<OkObjectResult>().Subject;
        var magicUrl = (string?)Prop(ok.Value!, "magicUrl");
        magicUrl.Should().Be($"{MagicBase}/priority/magic/{TenantX}/tok-abc");
        ((Guid)Prop(ok.Value!, "customerId")!).Should().Be(CustomerX);
        ((bool)Prop(ok.Value!, "isNewCustomer")!).Should().BeTrue();

        // Forward nhận đúng tenant/staff/phone/plan.
        fix.SessionGateway.Verify(s => s.ForwardCreateBootstrapAsync(
            TenantX, Staff1, PhoneA, null, "vip-ticket-week", It.IsAny<CancellationToken>()), Times.Once);
    }

    // PR-B T2: forward fail → không trả 200, không leak magicUrl
    [Fact]
    public async Task CreateLink_BootstrapFailed_NoMagicUrl()
    {
        using var fix = new Fixture();
        fix.SessionGateway.Setup(s => s.ForwardCreateBootstrapAsync(
                It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new HttpResponseMessage(HttpStatusCode.InternalServerError)
            {
                Content = new StringContent("{\"error\":\"shoperp_down\"}", Encoding.UTF8, "application/json")
            });

        var action = await fix.Controller.CreateOnboardingLink(
            new InternalPriorityOnboardingController.OnboardingLinkRequest(
                TenantX, Staff1, PhoneA, "vip-ticket-week", null), CancellationToken.None);

        var obj = action.Should().BeOfType<ObjectResult>().Subject;
        obj.StatusCode.Should().Be(500);
    }

    // PR-B T3: thiếu MagicBaseUrl config → 503 magic_base_url_not_configured
    [Fact]
    public async Task CreateLink_NoMagicConfig_503()
    {
        using var fix = new Fixture(withMagicConfig: false);
        fix.SetupBootstrapOk();

        var action = await fix.Controller.CreateOnboardingLink(
            new InternalPriorityOnboardingController.OnboardingLinkRequest(
                TenantX, Staff1, PhoneA, "vip-ticket-week", null), CancellationToken.None);

        var obj = action.Should().BeOfType<ObjectResult>().Subject;
        obj.StatusCode.Should().Be(503);
        Prop(obj.Value!, "error").Should().Be("magic_base_url_not_configured");
    }

    // PR-B T4: validation — thiếu tenant/staff/plan vẫn reject trước khi forward
    [Fact]
    public async Task CreateLink_Validation_StillEnforced()
    {
        using var fix = new Fixture();
        fix.SetupBootstrapOk();

        var bad = await fix.Controller.CreateOnboardingLink(
            new InternalPriorityOnboardingController.OnboardingLinkRequest(
                Guid.Empty, Staff1, PhoneA, "vip-ticket-week", null), CancellationToken.None);
        bad.Should().BeOfType<BadRequestObjectResult>();

        fix.SessionGateway.Verify(s => s.ForwardCreateBootstrapAsync(
            It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<string>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    // ===== Service-level activation chain (KHÔNG đổi trong PR-B) =====
    // Subscribe giờ xảy ra lúc consume qua subscribe-plan — nhưng vẫn cùng
    // PrioritySubscriptionService.SubscribePlanAsync → chain payment confirm giữ nguyên.

    private sealed class ServiceFixture : IDisposable
    {
        public TestContextScope Scope { get; }
        public PrioritySubscriptionService SubSvc { get; }

        public ServiceFixture()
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
            SubSvc = new PrioritySubscriptionService(Scope.Context, new FakeLinks(Scope.Context), config, null, null,
                NullLogger<PrioritySubscriptionService>.Instance, wallet, gate);
        }

        public void Dispose() => Scope.Dispose();

        private sealed class FakeLinks(VanAn.CoreHub.Infrastructure.IVanAnDbContext db) : IPriorityPaymentLinkService
        {
            public async Task<PriorityPaymentLink> CreateLinkAsync(
                Guid subscriptionId, decimal amountVnd, SubscriptionPeriod period, string? returnUrl = null, CancellationToken ct = default)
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

    private static async Task SeedPlanAsync(TestContextScope scope)
    {
        var plan = new PriorityPlanCatalog("vip-ticket-week", "Vé tuần", 7, 50_000m, false,
            expiryPolicy: CreditExpiryPolicy.ExpiresWithDuration, mechanism: PriorityMechanism.VipTicket);
        scope.Context.PriorityPlanCatalogs.Add(plan);
        await scope.Context.SaveChangesAsync();
        scope.Context.SystemSettings.Add(new SystemSetting(
            new TenantId(Guid.Empty), $"Priority:Global:{PriorityMechanism.VipTicket}:Enabled", "true"));
        await scope.Context.SaveChangesAsync();
        scope.Context.ChangeTracker.Clear();
    }

    private static readonly DateTime T0 = new(2026, 12, 24, 10, 0, 0, DateTimeKind.Utc);

    // S5 regression: payment confirm → membership + credit gắn đúng customer subscribe
    [Fact]
    public async Task Subscribe_PaymentConfirm_ActivatesCorrectCustomer()
    {
        using var fix = new ServiceFixture();
        await SeedPlanAsync(fix.Scope);

        var result = await fix.SubSvc.SubscribePlanAsync(CustomerX, "vip-ticket-week", null, ct: CancellationToken.None);
        result.Success.Should().BeTrue();

        var gp = await fix.Scope.Context.GatewayPayments.IgnoreQueryFilters()
            .FirstAsync(g => g.ReferenceId == result.SubscriptionId);
        await fix.SubSvc.HandlePaymentConfirmedAsync(gp.Id, T0.AddMinutes(5));

        var active = await fix.Scope.Context.PrioritySubscriptions.IgnoreQueryFilters()
            .FirstAsync(s => s.Id == result.SubscriptionId);
        active.Status.Should().Be(PrioritySubscriptionStatus.Active);
        active.CustomerId.Should().Be(CustomerX);

        var account = await fix.Scope.Context.PriorityCreditAccounts.IgnoreQueryFilters()
            .FirstOrDefaultAsync(a => a.CustomerId == CustomerX);
        account.Should().NotBeNull("payment confirm phải tạo credit account cho customer");
    }

    // Webhook replay regression — không double-grant credit
    [Fact]
    public async Task Subscribe_WebhookReplay_NoDoubleActivation()
    {
        using var fix = new ServiceFixture();
        await SeedPlanAsync(fix.Scope);

        var result = await fix.SubSvc.SubscribePlanAsync(CustomerX, "vip-ticket-week", null, ct: CancellationToken.None);
        var gp = await fix.Scope.Context.GatewayPayments.IgnoreQueryFilters()
            .FirstAsync(g => g.ReferenceId == result.SubscriptionId);
        await fix.SubSvc.HandlePaymentConfirmedAsync(gp.Id, T0.AddMinutes(5));
        await fix.SubSvc.HandlePaymentConfirmedAsync(gp.Id, T0.AddMinutes(6)); // replay

        var account = await fix.Scope.Context.PriorityCreditAccounts.IgnoreQueryFilters()
            .FirstAsync(a => a.CustomerId == CustomerX);
        var lots = await fix.Scope.Context.PriorityCreditLots.IgnoreQueryFilters()
            .Where(l => l.AccountId == account.Id).ToListAsync();
        lots.Should().HaveCount(1, "webhook replay không được double-grant credit");
    }
}
