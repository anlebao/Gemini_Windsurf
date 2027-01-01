using VanAn.UI.Platform.Services;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using VanAn.CoreHub.Services;
using VanAn.CoreHub.Services.Vouchers;
using VanAn.CoreHub.Services.CongNo;
using Bunit;
using VanAn.UI.Platform.Core.Interfaces;
using VanAn.UI.Platform.Adapters;
using Microsoft.AspNetCore.Components;
using Bunit.JSInterop;
using VanAn.UI.Platform.Components;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Common;
using VanAn.ShopERP.Services;

namespace VanAn.ShopERP.Tests.Components;

/// <summary>
/// Base class for component tests with common service registrations
/// </summary>
public class ComponentTestBase : TestContext
{
    public ComponentTestBase()
    {
        // Register UI Platform services
        Services.AddSingleton<IThemeProvider, ThemeProvider>();
        Services.AddSingleton<ICssAdapter, BootstrapAdapter>();
        
        // Register Authentication with tenant ID
        Services.AddSingleton<AuthenticationStateProvider, TestAuthenticationStateProvider>();
        
        // Register Logging
        Services.AddSingleton(typeof(ILogger<>), typeof(Logger<>));

        // Pre-existing gap (2026-12-03): VoicePresenceHost [Inject] IConfiguration.
        Services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        
        // Register Core Services (mock by default, tests can override)
        Services.AddSingleton<IAccountingService>(sp => new Mock<IAccountingService>().Object);
        Services.AddSingleton<VanAn.ShopERP.Modules.Priority.IPartnerCredentialVerifyService>(
            sp => new Mock<VanAn.ShopERP.Modules.Priority.IPartnerCredentialVerifyService>().Object);
        Services.AddSingleton<ITenantRegistrationApiClient>(
            sp => new Mock<ITenantRegistrationApiClient>().Object);
        Services.AddSingleton<IPartnerNetworkApiClient>(
            sp => new Mock<IPartnerNetworkApiClient>().Object);
        Services.AddSingleton<ICredentialIssuerApiClient>(
            sp => new Mock<ICredentialIssuerApiClient>().Object);
        Services.AddSingleton<IPrivacyRequestsAdminApiClient>(
            sp => new Mock<IPrivacyRequestsAdminApiClient>().Object);

        // PR6A (T2): ShopFeatures page [Inject] IPriorityMechanismGate;
        // PriorityMechanisms admin page [Inject] IPriorityMechanismsAdminApiClient.
        var mockGate = new Mock<VanAn.CoreHub.Services.Priority.IPriorityMechanismGate>();
        mockGate.Setup(g => g.GetStatesAsync(It.IsAny<Guid?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<VanAn.CoreHub.Services.Priority.PriorityMechanismStateDto>());
        mockGate.Setup(g => g.IsActiveAsync(It.IsAny<VanAn.Shared.Domain.PriorityMechanism>(), It.IsAny<Guid?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);
        Services.AddSingleton(mockGate.Object);
        Services.AddSingleton<IPriorityMechanismsAdminApiClient>(
            sp => new Mock<IPriorityMechanismsAdminApiClient>().Object);

        // PR7F (T2): VipSiloSettings page [Inject] IPriorityPlansGatewayClient.
        Services.AddSingleton<VanAn.ShopERP.Services.Priority.IPriorityPlansGatewayClient>(
            sp => new Mock<VanAn.ShopERP.Services.Priority.IPriorityPlansGatewayClient>().Object);

        // BCT G2 (T2): TmdtProfile page [Inject] ITmdtProfileApiClient.
        Services.AddSingleton<ITmdtProfileApiClient>(
            sp => new Mock<ITmdtProfileApiClient>().Object);
        
        // Register ITenantProvider mock — required by Blazor components with [Inject] ITenantProvider
        var mockTenantProvider = new Mock<ITenantProvider>();
        mockTenantProvider.Setup(t => t.TenantId).Returns(Guid.Parse("00000000-0000-0000-0000-000000000001"));
        mockTenantProvider.Setup(t => t.CurrentUser).Returns("test-user");
        mockTenantProvider.Setup(t => t.HasTenant).Returns(true);
        Services.AddSingleton(mockTenantProvider.Object);

        // Register IVasFeatureFlagService mock — required by AccountingLayout
        // (Stream F W8 added [Inject] IVasFeatureFlagService to dynamically show/hide VAS menu).
        // Default: return false (HKD tenant — no VAS menu). Tests needing Enterprise can override.
        var mockFeatureFlag = new Mock<IVasFeatureFlagService>();
        mockFeatureFlag.Setup(f => f.CanAccessVasReportsAsync(It.IsAny<TenantId>(), It.IsAny<CancellationToken>()))
                       .ReturnsAsync(false);
        Services.AddSingleton(mockFeatureFlag.Object);

        // Register ITenantManagementService mock — required by UserHeader component
        // (AccountingLayout renders UserHeader which [Inject]s ITenantManagementService).
        Services.AddSingleton<ITenantManagementService>(sp => new Mock<ITenantManagementService>().Object);

        // Regime-lock (2026-10-30): IAccountingStandardSelectionService — real service backed by
        // DI-registered mocks (factory resolve at render time → test re-registered FeatureFlag
        // GetTenantTypeAsync vẫn được tôn trọng). Default: GetTenantTypeAsync unconfigured →
        // null → allowed đủ 4 options + effective TT133 (giữ hành vi cũ cho report pages).
        Services.AddSingleton<VanAn.ShopERP.Services.Accounting.IAccountingStandardSelectionService>(
            sp => new VanAn.ShopERP.Services.Accounting.AccountingStandardSelectionService(
                sp.GetRequiredService<IVasFeatureFlagService>(),
                sp.GetRequiredService<ITenantManagementService>()));

        // FinancialReports hub (W3): IDnsnBookService — mock by default.
        Services.AddSingleton<IDnsnBookService>(_ => new Mock<IDnsnBookService>().Object);

        // CRM (T2 rule — CustomerList [Inject]): default loose mocks so existing
        // CustomerList tests keep working; tests override via Services.AddSingleton re-registration.
        Services.AddSingleton<VanAn.ShopERP.Modules.Crm.ICrmSegmentService>(
            _ => new Mock<VanAn.ShopERP.Modules.Crm.ICrmSegmentService>().Object);
        Services.AddSingleton<VanAn.ShopERP.Modules.Crm.ICrmCustomerService>(
            _ => new Mock<VanAn.ShopERP.Modules.Crm.ICrmCustomerService>().Object);

        // CRM-4 (T2 rule — PromoPushComposer [Inject] IRedemptionService for reward catalog).
        Services.AddSingleton<VanAn.Shared.Services.IRedemptionService>(
            _ => new Mock<VanAn.Shared.Services.IRedemptionService>().Object);

        // Register VanAnDbContext (PG) mock — required by UserHeader/NavMenu/Sitemap
        // (2026-10-09 fix: tenant name đọc TRỰC TIẾP từ PG — source of truth, không qua SQLite mirror).
        // Mock instance: constructor chỉ lưu options; query Tenants sẽ trả null → component catch (fallback giữ chuỗi gốc).
        var pgOptions = new Microsoft.EntityFrameworkCore.DbContextOptionsBuilder<VanAn.CoreHub.Infrastructure.VanAnDbContext>().Options;
        Services.AddSingleton(new Mock<VanAn.CoreHub.Infrastructure.VanAnDbContext>(
            pgOptions, new Mock<ITenantProvider>().Object).Object);

        // Configure JSInterop for components with JavaScript interop
        JSInterop.Mode = JSRuntimeMode.Loose;

        // Register UI Platform components
        Services.AddSingleton<VanALayout>();
        Services.AddSingleton<VanANavigation>();

        // Register nav menu SSOT service (deps: ITenantProvider + IVasFeatureFlagService mocks above)
        Services.AddSingleton<IShopErpMenuService, ShopErpMenuService>();

        // 2026-10-01: business-info lookup client (phiếu thu/chi MST) — mock by default
        Services.AddSingleton<IBusinessInfoApiClient>(_ => new Mock<IBusinessInfoApiClient>().Object);

        // Notification Hub (2026-10-15): NotificationApiClient mock — UserHeader bell badge.
        // Concrete sealed class — dùng instance THẬT với handler trả 500 → GetUnreadCountAsync
        // throw → catch fail-safe trong UserHeader (badge = 0, không làm hỏng render).
        var notifHttpClient = new HttpClient(new StubHttpHandler()) { BaseAddress = new Uri("http://localhost") };
        var notifFactory = new Mock<IHttpClientFactory>();
        notifFactory.Setup(f => f.CreateClient("GatewayClient")).Returns(notifHttpClient);
        Services.AddSingleton(new NotificationApiClient(
            notifFactory.Object,
            new ConfigurationBuilder().Build(),
            Mock.Of<IJwtTokenService>(),
            new TestAuthenticationStateProvider(),
            NullLogger<NotificationApiClient>.Instance));

        // UserHeader [Inject] IJwtTokenService (QR-code owner login, A3-C) — stub mock.
        Services.AddSingleton(Mock.Of<IJwtTokenService>());

        // 2026-12-03: pre-existing bUnit gaps từ main (không do Guard Offline-First):
        // - ShopInboxApiClient: UserHeader [Inject] (AccountingLayout render)
        // - IOcrMenuKnowledgeService: TenantManagement/Wizard/signup [Inject]
        // - LivestreamHttpService: KhachLink Store.razor [Inject]
        Services.AddSingleton(new ShopInboxApiClient(
            notifFactory.Object,
            new ConfigurationBuilder().Build(),
            Mock.Of<IJwtTokenService>(),
            new TestAuthenticationStateProvider(),
            NullLogger<ShopInboxApiClient>.Instance));

        Services.AddSingleton<IOcrMenuKnowledgeService>(_ => new Mock<IOcrMenuKnowledgeService>().Object);

        // Pre-existing gaps (2026-12-03): OcrOnboardingWizard injects MembershipAdminApiClient;
        // AccountingLayout renders VoicePresenceHost which injects VoiceCallCoordinator.
        Services.AddSingleton(new MembershipAdminApiClient(
            notifFactory.Object,
            new ConfigurationBuilder().Build(),
            Mock.Of<IJwtTokenService>(),
            new TestAuthenticationStateProvider(),
            NullLogger<MembershipAdminApiClient>.Instance));
        Services.AddSingleton<VanAn.UI.Platform.Components.Realtime.VoiceCallCoordinator>();

        var liveHttpClient = new HttpClient(new StubHttpHandler()) { BaseAddress = new Uri("http://localhost") };
        var liveFactory = new Mock<IHttpClientFactory>();
        liveFactory.Setup(f => f.CreateClient("gateway")).Returns(liveHttpClient);
        Services.AddSingleton(new VanAn.KhachLink.Services.Http.LivestreamHttpService(
            liveFactory.Object,
            NullLogger<VanAn.KhachLink.Services.Http.LivestreamHttpService>.Instance));

        // T2 fix (2026-12-25 — PR-D e3f9e538 thiếu mock, CI develop đỏ):
        // - PriorityExperienceHttpService: PriorityGeofenceBanner @inject (storefront render tree) —
        //   cùng shape LivestreamHttpService (concrete, factory "gateway", fail-open khi transport lỗi)
        // - IVipStaffAssignmentService: UserManagement.razor @inject (PR-D) — interface mock thuần
        Services.AddSingleton(new VanAn.KhachLink.Services.Http.PriorityExperienceHttpService(
            liveFactory.Object,
            NullLogger<VanAn.KhachLink.Services.Http.PriorityExperienceHttpService>.Instance));
        Services.AddSingleton(new VanAn.KhachLink.Services.Http.PriorityCheckInHttpService(
            liveFactory.Object,
            NullLogger<VanAn.KhachLink.Services.Http.PriorityCheckInHttpService>.Instance));
        Services.AddSingleton<VanAn.ShopERP.Modules.Priority.IVipStaffAssignmentService>(
            _ => new Mock<VanAn.ShopERP.Modules.Priority.IVipStaffAssignmentService>().Object);

        // THU CHI & CÔNG NỢ MVP (P2, 2026-10-07): ICongNoService + IReversalService — mock by default
        Services.AddSingleton<ICongNoService>(_ => new Mock<ICongNoService>().Object);
        Services.AddSingleton<IReversalService>(_ => new Mock<IReversalService>().Object);

        // NHẬP LIỆU & SỔ SÁCH P3 (2026-10-07): IOpeningBalanceService — mock by default
        Services.AddSingleton<IOpeningBalanceService>(_ => new Mock<IOpeningBalanceService>().Object);

        // W4 (P1.3, 2026-10-18): IBalanceAlertService — mock by default (Payment/ExpenseEntry inject).
        // Default returns null (no alert); tests needing alerts override before render.
        Services.AddSingleton<IBalanceAlertService>(_ => new Mock<IBalanceAlertService>().Object);

        // PR4B (task_pr4b): IPriorityGuidanceService — mock by default. PriorityInbox
        // renders PriorityGuidancePanel which injects it; default = denied/no-cards.
        // Tests needing real guidance data override before render (T2).
        var mockGuidance = new Mock<VanAn.ShopERP.Modules.Priority.IPriorityGuidanceService>();
        mockGuidance.Setup(g => g.GetForStaffAsync(
                It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<Guid>(),
                It.IsAny<bool>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new VanAn.ShopERP.Modules.Priority.PriorityGuidanceResult(
                false, "missing_personalization", null));
        Services.AddSingleton(mockGuidance.Object);

        // SRS v1.2 W3/D (2026-10-31): IBankAccountService + IAuditTrailService — mock by default
        // (ExpenseEntry injects for cash-account resolve + FR-PAY-006 override audit).
        var mockBankAccounts = new Mock<IBankAccountService>();
        mockBankAccounts.Setup(b => b.ResolveCashAccountCodeAsync(
                It.IsAny<TenantId>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync("111");
        mockBankAccounts.Setup(b => b.ListAsync(
                It.IsAny<TenantId>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<VanAn.CoreHub.Infrastructure.Entities.BankAccountEntity>());
        Services.AddSingleton(mockBankAccounts.Object);
        Services.AddSingleton<IAuditTrailService>(_ => new Mock<IAuditTrailService>().Object);

        // SRS v1.2 W5/F (2026-10-31): IReconciliationItemService + IBankStatementService —
        // mock by default (Reconcile.razor items section + BankBook.razor sao kê inject).
        var mockReconItems = new Mock<VanAn.CoreHub.Services.Reconcile.IReconciliationItemService>();
        mockReconItems.Setup(s => s.ListAsync(
                It.IsAny<TenantId>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<VanAn.CoreHub.Infrastructure.Entities.ReconciliationItemEntity>());
        Services.AddSingleton(mockReconItems.Object);
        Services.AddSingleton<VanAn.CoreHub.Services.Reconcile.IBankStatementService>(
            _ => new Mock<VanAn.CoreHub.Services.Reconcile.IBankStatementService>().Object);

        // SRS v1.2 W6 tiếp (2026-10-31): IPurchaseReceiptService + IStockMovementService —
        // mock by default (trang phiếu nhập mua / NXT / Ingredients inject).
        Services.AddSingleton<VanAn.CoreHub.Services.Purchase.IPurchaseReceiptService>(
            _ => new Mock<VanAn.CoreHub.Services.Purchase.IPurchaseReceiptService>().Object);
        Services.AddSingleton<VanAn.CoreHub.Services.Stock.IStockMovementService>(
            _ => new Mock<VanAn.CoreHub.Services.Stock.IStockMovementService>().Object);

        // Issue #198 (2026-11-01): services mới inject trong Revenue/ExpenseEntry
        // (JE preview + chart options + balance alert) — mock default.
        Services.AddSingleton<VanAn.Shared.Services.IShopFeatureSettingsService>(
            _ => new Mock<VanAn.Shared.Services.IShopFeatureSettingsService>().Object);

        // VS2 (venue-slots): POS Create / OrderQr / Kitchen Display / Tables / VenueSlots
        // inject IVenueSlotService — mock default (empty board, picker trống → free-text).
        Services.AddSingleton<IVenueSlotService>(_ => new Mock<IVenueSlotService>().Object);
        Services.AddSingleton<VanAn.CoreHub.Services.Journal.IAccountMapResolver>(
            _ => new Mock<VanAn.CoreHub.Services.Journal.IAccountMapResolver>().Object);
        Services.AddSingleton<VanAn.CoreHub.Services.IAccountChartService>(
            _ => new Mock<VanAn.CoreHub.Services.IAccountChartService>().Object);
        // Task card 2026-11-01 (P2): IManualJournalVoucherService — mock by default (JournalVoucher page inject).
        Services.AddSingleton<VanAn.CoreHub.Services.Journal.IManualJournalVoucherService>(
            _ => new Mock<VanAn.CoreHub.Services.Journal.IManualJournalVoucherService>().Object);
        Services.AddSingleton<VanAn.CoreHub.Services.IBalanceAlertService>(
            _ => new Mock<VanAn.CoreHub.Services.IBalanceAlertService>().Object);

        // Issue #197 (2026-10-29): metering client + attribute resolver — mock by default.
        // MeteringDenyGate/FeatureUsageRecorder (AccountingLayout/Loyalty/Booking pages) inject
        // chúng; default CheckBalanceAsync trả null → fail-open (content render bình thường).
        Services.AddSingleton<IMeteringClient>(_ => new Mock<IMeteringClient>().Object);
        Services.AddSingleton<IMeteringTenantAttributeResolver>(_ => new Mock<IMeteringTenantAttributeResolver>().Object);
        Services.AddSingleton<FeatureUsageRecorder>();

        // Task PH2 (2026-11-03): VoucherTypeRegistry — Revenue/ExpenseEntry inject (dropdown
        // registry-driven). Mirror Program.cs: hosted types labels/thứ tự giữ hành vi form cũ.
        Services.AddSingleton<VoucherTypeRegistry>(_ =>
        {
            var r = new VoucherTypeRegistry();
            r.Register(new VoucherTypeDefinition("revenue", "Thu doanh thu", "/accounting/revenue", null, [], "", "/accounting/revenue"), null, VoucherIntent.Revenue);
            r.Register(new VoucherTypeDefinition("receivable", "Ghi nhận phải thu", "/accounting/revenue", null, [], "", "/accounting/revenue"), null, VoucherIntent.Receivable);
            r.Register(new VoucherTypeDefinition("receivable-payment", "Thu tiền khách trả nợ", "/accounting/revenue", null, [], "", "/accounting/revenue"), null, VoucherIntent.ReceivablePayment, VoucherIntent.Advance);
            r.Register(new VoucherTypeDefinition("capital", "Góp vốn chủ sở hữu", "/accounting/revenue", null, [], "", "/accounting/revenue"), null, VoucherIntent.Capital);
            r.Register(new VoucherTypeDefinition("expense", "Chi phí", "/accounting/expenses", null, [], "", "/accounting/expenses"), null, VoucherIntent.Expense);
            r.Register(new VoucherTypeDefinition("payable", "Ghi nhận phải trả", "/accounting/expenses", null, [], "", "/accounting/expenses"), null, VoucherIntent.Payable);
            r.Register(new VoucherTypeDefinition("payable-payment", "Trả tiền người bán", "/accounting/expenses", null, [], "", "/accounting/expenses"), null, VoucherIntent.PayablePayment);
            r.Register(new VoucherTypeDefinition("loan-in", "Phiếu Vay Nhận Tiền", "/vouchers/loan-in", "01-TT",
                [new VoucherField("amount", VoucherFieldType.Amount, "Số Tiền", true, "amount"),
                 new VoucherField("date", VoucherFieldType.Date, "Ngày", true, "date"),
                 new VoucherField("account", VoucherFieldType.Account, "Tài Khoản Vay (311/341)", true),
                 new VoucherField("party", VoucherFieldType.Party, "Ngân hàng / tổ chức cho vay", false, "doiTuong")],
                "loan"), new LoanPostingStrategy(), VoucherIntent.Loan);
            r.Register(new VoucherTypeDefinition("loan-repayment", "Phiếu Trả Nợ Vay", "/vouchers/loan-repayment", "02-TT",
                [new VoucherField("amount", VoucherFieldType.Amount, "Số Tiền", true, "amount"),
                 new VoucherField("date", VoucherFieldType.Date, "Ngày", true, "date"),
                 new VoucherField("account", VoucherFieldType.Account, "Tài Khoản Vay (311/341)", true)],
                "loan"), new LoanPostingStrategy(), VoucherIntent.LoanRepayment);
            return r;
        });

        // Task PG/PG2 (2026-11-01): SmartEntrySessionState — Revenue/ExpenseEntry inject (G4
        // multi-voucher session cross-page). Fix pre-existing bUnit fail (21 tests — SmartSession
        // chưa được đăng ký từ session PG).
        Services.AddSingleton<VanAn.ShopERP.Components.Accounting.SmartEntrySessionState>();
        // Task PG (2026-11-01): IVoucherTextParseService — thật (rule-based thuần, không dep)
        // cho SmartEntryBar (text parse) — fix pre-existing bUnit fail TextParser.
        Services.AddSingleton(new VoucherTextParseService());
        Services.AddSingleton<IVoucherTextParseService>(sp => sp.GetRequiredService<VoucherTextParseService>());
        // Task G5 (2026-11-03): Smart Entry Vấn Đáp — dialog service rule-based (không LLM, không bankAccounts).
        Services.AddSingleton<ISmartEntryDialogService>(sp => new SmartEntryDialogService(
            sp.GetRequiredService<IVoucherTextParseService>(), sp.GetRequiredService<VoucherTextParseService>(), null, null));

        // PR2B (T2 rule — mock cùng commit với [Inject] mới): PriorityInbox.razor injects.
        // Default: inbox rỗng + FeatureEnabled=true → trang render empty-state; tests override.
        var mockInbox = new Mock<VanAn.ShopERP.Modules.Priority.IPriorityStaffInboxService>();
        mockInbox.Setup(s => s.GetInboxAsync(
                It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<bool>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new VanAn.ShopERP.Modules.Priority.PriorityInboxResult(
                true, Array.Empty<VanAn.ShopERP.Modules.Priority.PriorityInboxItem>()));
        Services.AddSingleton(mockInbox.Object);
        // PR-D deny-state: bare mock trả IsEligibleAsync=false → non-owner test user bị deny.
        // Default eligible=true (pre-PR-D semantics); deny-state tests override registration.
        var mockEligibility = new Mock<VanAn.ShopERP.Modules.Priority.IPriorityStaffEligibilityService>();
        mockEligibility.Setup(s => s.IsEligibleAsync(
                It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);
        mockEligibility.Setup(s => s.GetEligibleStaffAsync(
                It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<VanAn.ShopERP.Modules.Priority.EligibleStaffMember>());
        Services.AddSingleton<VanAn.ShopERP.Modules.Priority.IPriorityStaffEligibilityService>(
            _ => mockEligibility.Object);
        Services.AddSingleton<VanAn.CoreHub.Services.Priority.IPriorityRealtimeTokenService>(
            _ => new Mock<VanAn.CoreHub.Services.Priority.IPriorityRealtimeTokenService>().Object);
        Services.AddSingleton<VanAn.ShopERP.Modules.Priority.IStaffPushSubscriptionService>(
            _ => new Mock<VanAn.ShopERP.Modules.Priority.IStaffPushSubscriptionService>().Object);

        // PR4A (task_pr4a): IPriorityConciergeShopClient — mock by default.
        // PriorityInbox renders PriorityConciergeCallbackPanel which injects it (T2).
        // Default = failed intent (no call created); button-click tests override.
        var mockConcierge = new Mock<VanAn.ShopERP.Services.IPriorityConciergeShopClient>();
        mockConcierge.Setup(c => c.CreateStaffIntentAsync(
                It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<string>(),
                It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new VanAn.ShopERP.Services.PriorityStaffIntentResult(
                false, "mock_default", null, null, null, null, null, null, null, null));
        Services.AddSingleton(mockConcierge.Object);

        // BCT Compliance G3 (T2 rule): StoreLegalHttpService — fail-safe stub (500 → null disclosure).
        var legalHttpClient = new HttpClient(new StubHttpHandler()) { BaseAddress = new Uri("http://localhost") };
        var legalFactory = new Mock<IHttpClientFactory>();
        legalFactory.Setup(f => f.CreateClient(It.IsAny<string>())).Returns(legalHttpClient);
        Services.AddSingleton(new VanAn.KhachLink.Services.Http.StoreLegalHttpService(
            legalFactory.Object,
            NullLogger<VanAn.KhachLink.Services.Http.StoreLegalHttpService>.Instance));

        // Bunit automatically discovers components from referenced assemblies
        // UI.Platform is already referenced in the project, so components should be discoverable
    }

    /// <summary>Trả 500 cho mọi request — NotificationApiClient fail-safe (catch trong UserHeader).</summary>
    private sealed class StubHttpHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.InternalServerError));
    }
}
