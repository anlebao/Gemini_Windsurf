// Build: 2026-06-17 (OutputType=Exe fix)
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using VanAn.CoreHub.Infrastructure;
using VanAn.CoreHub.Services;
using VanAn.CoreHub.Repositories;
using VanAn.CoreHub.Domain.Repositories;
using VanAn.CoreHub.Infrastructure.Repositories;
using VanAn.CoreHub.Interfaces;
using VanAn.CoreHub.Hubs;
using VanAn.CoreHub.Infrastructure.Messaging;
using VanAn.CoreHub.Services.Orchestration;
using VanAn.CoreHub.Services.Resilience;
using VanAn.CoreHub.Infrastructure.ProjectMemory;
using VanAn.CoreHub.Infrastructure.SemanticSearch;
using VanAn.CoreHub.Infrastructure.SemanticSearch.Services;
using VanAn.CoreHub.Infrastructure.DataProtection;
using VanAn.CoreHub.Agents;
using VanAn.CoreHub.Services.Providers.EInvoice;
using VanAn.CoreHub.Services.Formula;
using VanAn.CoreHub.Services.Data;
using VanAn.CoreHub.Services.PreAggregation;
using VanAn.CoreHub.Services.Cache;
using VanAn.CoreHub.Services.CongNo;
using VanAn.CoreHub.Services.Journal;
using Microsoft.Extensions.Options;
using Microsoft.EntityFrameworkCore;

namespace VanAn.CoreHub
{
    /// <summary>
    /// CoreHub Service Host for background processing
    /// Handles accounting events and HKD book generation
    /// </summary>
    public class Program
    {
        public static async Task Main(string[] args)
        {
            // Wave 3: EPPlus NonCommercial license context for Excel export
            OfficeOpenXml.ExcelPackage.LicenseContext = OfficeOpenXml.LicenseContext.NonCommercial;

            IHost host = CreateHostBuilder(args).Build();

            // Wave 2: Initialize DataProtection provider for EF Core PII encryption
            DataProtectionProviderAccessor.Initialize(host.Services.GetRequiredService<IDataProtectionProvider>());

            // Apply EF Core migrations (Stream E: replaced EnsureCreatedAsync with MigrateAsync for production-safe schema management)
            using (IServiceScope scope = host.Services.CreateScope())
            {
                VanAnDbContext context = scope.ServiceProvider.GetRequiredService<VanAnDbContext>();
                await context.Database.MigrateAsync();

                // Phase 6: Project Memory migrations - Development only
                var env = scope.ServiceProvider.GetRequiredService<IHostEnvironment>();
                if (env.IsDevelopment())
                {
                    ProjectMemoryDbContext memoryContext = scope.ServiceProvider.GetRequiredService<ProjectMemoryDbContext>();
                    await memoryContext.Database.MigrateAsync();

                    // Wave 2: Encrypt any pre-existing plaintext PII in dev DB
                    var migrationService = scope.ServiceProvider.GetRequiredService<Services.DataProtection.PiiDataMigrationService>();
                    await migrationService.MigrateAsync();
                }
            }

            await host.RunAsync();
        }

        public static IHostBuilder CreateHostBuilder(string[] args)
        {
            return Host.CreateDefaultBuilder(args)
                .ConfigureServices((context, services) =>
                {
                    // Database configuration
                    string connectionString = context.Configuration.GetSection("ConnectionStrings")["DefaultConnection"]
                        ?? (context.HostingEnvironment.IsProduction()
                            ? throw new InvalidOperationException("ConnectionStrings:DefaultConnection configuration is required in Production.")
                            : "Host=localhost;Database=VanAnCoreHub;Username=vanan_admin;Password=VanAn@2024!");

                    _ = services.AddDbContext<VanAnDbContext>(options =>
                        options.UseNpgsql(connectionString));

                    // Wave 2: Data Protection for PII field-level encryption
                    string keyDirectory = context.Configuration.GetSection("DataProtection")["KeyDirectory"]
                        ?? Path.Combine(AppContext.BaseDirectory, "keys", "corehub");
                    _ = Directory.CreateDirectory(keyDirectory);
                    _ = services.AddDataProtection()
                        .PersistKeysToFileSystem(new DirectoryInfo(keyDirectory))
                        .SetApplicationName(context.Configuration.GetSection("DataProtection")["ApplicationName"] ?? "VanAnCoreHub");

                    // Wave 2: PII data migration service
                    _ = services.AddScoped<Services.DataProtection.PiiDataMigrationService>();

                    // Repository layer
                    _ = services.AddScoped<IAccountingEntryRepository, AccountingEntryRepository>();
                    _ = services.AddScoped<IJournalTemplateRepository, JournalTemplateRepository>();
                    _ = services.AddScoped<IOrderRepository, OrderRepository>();
                    _ = services.AddScoped<IProductRepository, ProductRepository>();
                    _ = services.AddScoped<ICustomerRepository, CustomerRepository>();
                    _ = services.AddScoped<IPushSubscriptionRepository, PushSubscriptionRepository>();
                    _ = services.AddScoped<IHKDBookRepository, HKDBookRepository>();
                    _ = services.AddScoped<IAuditLogRepository, AuditLogRepository>();

                    // Core services
                    _ = services.AddScoped<IAccountingService, AccountingEntryService>();
                    _ = services.AddScoped<IHKDBookService, HKDBookService>();
                    // THU CHI & CÔNG NỢ MVP (P1, 2026-10-06): phiếu 131/331 + báo cáo + tuổi nợ FIFO
                    _ = services.AddScoped<ICongNoService, CongNoService>();
                    // NHẬP LIỆU & SỔ SÁCH P2 (#4, 2026-10-07): phiếu tay → JournalEntry (Sổ HKD/BCTC) + backfill
                    _ = services.AddScoped<IManualEntryJournalBridge, ManualEntryJournalBridge>();
                    _ = services.AddScoped<IBackfillJournalEntriesService, BackfillJournalEntriesService>();
                    // SRS v1.2 W2 (2026-10-31): account map resolver + voucher numbering + attachments
                    _ = services.AddScoped<VanAn.CoreHub.Services.Journal.IAccountMapResolver, VanAn.CoreHub.Services.Journal.AccountMapResolver>();
                    _ = services.AddScoped<IVoucherNumberService, VoucherNumberService>();
                    _ = services.AddScoped<IAttachmentService, AttachmentService>();
                    _ = services.AddScoped<IInternalTransferService, InternalTransferService>();
                    _ = services.AddScoped<IBankAccountService, BankAccountService>();
                    _ = services.AddScoped<VanAn.CoreHub.Services.Purchase.IPurchaseReceiptService, VanAn.CoreHub.Services.Purchase.PurchaseReceiptService>();
                    _ = services.AddScoped<VanAn.CoreHub.Services.Journal.IAccountMapRuleService, VanAn.CoreHub.Services.Journal.AccountMapRuleService>();
                    _ = services.AddScoped<VanAn.CoreHub.Services.Reconcile.IReconciliationItemService, VanAn.CoreHub.Services.Reconcile.ReconciliationItemService>();
                    _ = services.AddScoped<VanAn.CoreHub.Services.Reconcile.IBankStatementService, VanAn.CoreHub.Services.Reconcile.BankStatementService>();
                    // SRS v1.2 Phase A (G-C4): bridge accrual cần TenantType + per-tenant flag (retry worker chạy ở host này)
                    _ = services.AddScoped<IVasFeatureFlagService, VasFeatureFlagService>();
                    _ = services.AddScoped<VanAn.Shared.Services.IShopFeatureSettingsService, ShopFeatureSettingsService>();
                    // SRS v1.2 Phase A (R2): retry worker cho Failed/Pending posting (single host — bảng PG chia sẻ)
                    _ = services.AddHostedService<JournalPostingRetryWorker>();
                    // NHẬP LIỆU & SỔ SÁCH P3 (#2, 2026-10-07): khai báo số dư đầu kỳ
                    _ = services.AddScoped<IOpeningBalanceService, OpeningBalanceService>();
                    // TRA SOÁT SỐ LIỆU KẾ TOÁN (P1, 2026-10-29): read-only reconcile R1-R12 (MirrorOrderProvider optional — P2)
                    _ = services.AddScoped<VanAn.CoreHub.Services.Reconcile.IAccountingReconcileService, VanAn.CoreHub.Services.Reconcile.AccountingReconcileService>();
                    // NHẬP LIỆU & SỔ SÁCH P4 (#1, 2026-10-08): import Excel xlsx+csv (dry-run 0 lỗi mới lưu)
                    _ = services.AddScoped<VanAn.CoreHub.Services.Import.IImportService, VanAn.CoreHub.Services.Import.ImportService>();
                    _ = services.AddScoped<IOrderService, OrderService>();
                    _ = services.AddScoped<IAuditTrailService, AuditTrailService>();
                    // Sprint 3 EXPANDED: audit toggle + async queue + background writer
                    _ = services.AddSingleton<IFeatureFlagService, FeatureFlagService>();
                    _ = services.AddSingleton<AuditLogQueue>();
                    _ = services.AddHostedService<AuditLogBackgroundWriter>();
                    // Sprint C: Period Closing guard (required by AccountingEntryService)
                    _ = services.AddScoped<IReversalService, ReversalService>();
                    _ = services.AddScoped<IPeriodClosingService, PeriodClosingService>();
                    // TUÂN THỦ PHÁP LÝ P0 (2026-10-16): Sổ Nhật ký chung + Sổ Cái (P0.2-Đ1) + kiểm soát ≥20 triệu (P0.1)
                    _ = services.AddScoped<Services.GeneralLedger.IGeneralLedgerService, Services.GeneralLedger.GeneralLedgerService>();
                    _ = services.AddScoped<Services.Payment.IPaymentComplianceService, Services.Payment.PaymentComplianceService>();
                    // TUÂN THỦ PHÁP LÝ W4 (P1.3, 2026-10-18): cảnh báo âm quỹ 111 / âm kho 152·156
                    _ = services.AddScoped<IBalanceAlertService, BalanceAlertService>();

                    // Background task queue
                    _ = services.AddSingleton<IBackgroundTaskQueue, BackgroundTaskQueue>();
                    _ = services.AddHostedService<OrderQueueService>();

                    // Enhanced order services
                    _ = services.AddScoped<IOrderQueueService, OrderQueueService>();

                    // SignalR
                    _ = services.AddSignalR();

                    // Template factory (if not already registered)
                    _ = services.AddScoped<ITemplateFactory, TemplateFactory>();

                    // Wave 3: HKD Book calc engine DI wiring (unblocks Wave 4 routing)
                    // Dependency order: IFormulaEngine -> IPreAggregationService -> IDataProvider
                    // -> IBookResultCache -> TemplateFactory (concrete) -> IHKDBookGenerationService
                    // Note: New TemplateFactory (Services.Template namespace) registered as concrete,
                    // NOT as ITemplateFactory — preserves old TemplateFactory for OrderService (W0-T8 decision).
                    // Wave 7: Lazy<IFormulaEngine> breaks circular dependency (FormulaEngine -> DataProvider
                    // -> PreAggregation -> FormulaEngine). SmartPreAggregationService uses Lazy<IFormulaEngine>.
                    _ = services.AddScoped<Lazy<IFormulaEngine>>(sp => new Lazy<IFormulaEngine>(() => sp.GetRequiredService<IFormulaEngine>()));
                    _ = services.AddScoped<IFormulaEngine, ProductionFormulaEngine>();
                    _ = services.AddScoped<IPreAggregationService, SmartPreAggregationService>();
                    _ = services.AddScoped<IDataProvider, ScopedDataProvider>();
                    _ = services.AddScoped<IBookResultCache, BookResultCache>();
                    _ = services.AddScoped<VanAn.CoreHub.Services.Template.TemplateFactory>();
                    // BUG-B6-2: Lazy<TemplateFactory> cho SmartPreAggregationService (vòng lặp
                    // PreAgg → Factory → DataProvider → PreAgg — cùng pattern Lazy<IFormulaEngine>).
                    _ = services.AddScoped<Lazy<VanAn.CoreHub.Services.Template.TemplateFactory>>(
                        sp => new Lazy<VanAn.CoreHub.Services.Template.TemplateFactory>(() => sp.GetRequiredService<VanAn.CoreHub.Services.Template.TemplateFactory>()));
                    _ = services.AddScoped<VanAn.CoreHub.Services.Template.IHKDBookGenerationService, VanAn.CoreHub.Services.Template.HKDBookGenerationService>();
                    _ = services.AddScoped<VanAn.CoreHub.Services.IDnsnBookService, VanAn.CoreHub.Services.DnsnBookService>();

                    // Order hub
                    _ = services.AddScoped<OrderHub>();

                    // Settlement Batch-2 (TC-05): SimpleAccountingEventHandler retired —
                    // duplicate gross revenue entries on PG. Authoritative path:
                    // OrderService.GenerateAccountingEntriesAsync (payment-confirm).

                    // E-Invoice Services (Sprint 3 â€” R4 DI wiring)
                    _ = services.AddMemoryCache();
                    _ = services.AddScoped<IOutboxRepository, OutboxRepository>();
                    _ = services.AddScoped<IInvoicePolicyService, InvoicePolicyService>();
                    // Viettel provider - named HttpClient + config
                    _ = services.Configure<ViettelConfig>(context.Configuration.GetSection("ViettelConfig"));
                    _ = services.AddHttpClient<ViettelEInvoiceProvider>("viettel", client =>
                    {
                        client.BaseAddress = new Uri(
                            context.Configuration["ViettelConfig:BaseUrl"] ?? "https://sinvoice.viettel.vn/");
                        client.Timeout = TimeSpan.FromSeconds(30);
                    });

                    // MISA provider - named HttpClient + config
                    _ = services.Configure<MisaConfig>(context.Configuration.GetSection("MisaConfig"));
                    _ = services.AddHttpClient<MisaEInvoiceProvider>("misa", client =>
                    {
                        client.BaseAddress = new Uri(
                            context.Configuration["MisaConfig:BaseUrl"] ?? "https://api.meinvoice.vn/");
                        client.Timeout = TimeSpan.FromSeconds(45);
                    });

                    // Provider registry (Singleton)
                    _ = services.AddSingleton<IEInvoiceProviderRegistry>(sp =>
                    {
                        var registry = new EInvoiceProviderRegistry();
                        registry.RegisterProvider("viettel", typeof(ViettelEInvoiceProvider));
                        registry.RegisterProvider("misa",    typeof(MisaEInvoiceProvider));
                        return registry;
                    });
                    _ = services.AddScoped<IEInvoiceProviderFactory, EInvoiceProviderFactory>();

                    // Camera provider stack (T3/A1) — registry auto-discovery + factory singleton
                    _ = services.AddSingleton<VanAn.CoreHub.Services.Providers.Camera.ICameraProviderRegistry>(sp =>
                    {
                        var registry = new VanAn.CoreHub.Services.Providers.Camera.CameraProviderRegistry();
                        registry.AutoRegisterFromAssembly(typeof(VanAn.CoreHub.Services.Providers.Camera.ICameraProvider).Assembly);
                        return registry;
                    });
                    _ = services.AddSingleton<VanAn.CoreHub.Services.Providers.Camera.ICameraProviderFactory, VanAn.CoreHub.Services.Providers.Camera.CameraProviderFactory>();
                    _ = services.AddSingleton<VanAn.CoreHub.Services.Providers.Camera.ICameraEndpointValidator, VanAn.CoreHub.Services.Providers.Camera.CameraEndpointValidator>();
                    services.AddMemoryCache();
                    _ = services.AddSingleton<VanAn.CoreHub.Services.Providers.Camera.Onvif.OnvifCameraProvider>();
                    _ = services.AddSingleton<VanAn.CoreHub.Services.Providers.Camera.HttpSnapshot.HttpSnapshotCameraProvider>();

                    // RetryPolicyService - Fix TODO(F4): wire submitAction to real provider
                    // Safe: Scoped shares VanAnDbContext lifetime within same request scope
                    _ = services.AddScoped<IRetryPolicyService>(sp =>
                    {
                        var factory = sp.GetRequiredService<IEInvoiceProviderFactory>();
                        var breaker = sp.GetRequiredService<ICircuitBreakerService>();
                        var db      = sp.GetRequiredService<VanAnDbContext>();
                        var logger  = sp.GetRequiredService<ILogger<RetryPolicyService>>();

                        Func<VanAn.Shared.Domain.ElectronicInvoiceId, CancellationToken, Task> submitAction =
                            async (invoiceId, ct) =>
                            {
                                var invoice = await db.ElectronicInvoices
                                    .FirstOrDefaultAsync(i => i.InvoiceId == invoiceId, ct)
                                    ?? throw new InvalidOperationException(
                                        $"Invoice {invoiceId.Value} not found");

                                // Null-safe: CurrentProvider is ProviderId? (nullable)
                                var providerId = invoice.CurrentProvider is not null
                                    ? invoice.CurrentProvider.Value
                                    : "viettel";

                                if (breaker.IsOpen(providerId))
                                    throw new InvalidOperationException(
                                        "Circuit breaker OPEN for provider: " + providerId);

                                var provider = factory.CreateProvider(providerId);

                                // W6-T3: SupplierTaxCode from provider config, LineItems from invoice,
                                // CurrencyCode="VND", PaymentType default "CASH" (no PaymentType field on invoice entity).
                                var supplierTaxCode = providerId == "viettel"
                                    ? context.Configuration["ViettelConfig:TaxCode"] ?? string.Empty
                                    : context.Configuration["MisaConfig:CompanyCode"] ?? string.Empty;

                                // W3 (P0.3 — Điều 10 TT 91/2026): map adjustment info từ entity.
                                // adjustmentInvoiceType: 1=tiền (tổng/thuế đổi), 2=thông tin — so với hóa đơn gốc.
                                EInvoiceAdjustmentInfo? adjustmentInfo = null;
                                if (invoice.AdjustmentType is not null)
                                {
                                    int? adjInvType = null;
                                    if (invoice.AdjustmentType == VanAn.Shared.Domain.InvoiceAdjustmentType.Adjust
                                        && invoice.OriginalInvoiceId is Guid origId)
                                    {
                                        var orig = await db.ElectronicInvoices.AsNoTracking()
                                            .FirstOrDefaultAsync(
                                                i => i.InvoiceId == new VanAn.Shared.Domain.ElectronicInvoiceId(origId), ct);
                                        if (orig is not null)
                                        {
                                            adjInvType = orig.TotalAmount != invoice.TotalAmount
                                                || orig.VatAmount != invoice.VatAmount
                                                || orig.Amount != invoice.Amount ? 1 : 2;
                                        }
                                    }
                                    adjustmentInfo = new EInvoiceAdjustmentInfo(
                                        invoice.AdjustmentType.Value,
                                        invoice.OriginalProviderInvoiceNumber ?? string.Empty,
                                        invoice.OriginalInvoiceIssueDate ?? invoice.CreatedAt,
                                        invoice.AdjustmentReason ?? string.Empty,
                                        invoice.InvoiceSeries,
                                        adjInvType);
                                }

                                var request  = new EInvoiceRequest(
                                    invoice.TenantId,
                                    invoice.InvoiceId,
                                    invoice.OrderId,
                                    invoice.InvoiceType,
                                    invoice.Amount,
                                    invoice.VatAmount,
                                    invoice.TotalAmount,
                                    invoice.CustomerName,
                                    invoice.CustomerTaxCode,
                                    invoice.CustomerAddress,
                                    invoice.SubmittedAt ?? DateTime.UtcNow,
                                    new Dictionary<string, string>(),
                                    supplierTaxCode,
                                    invoice.Items.ToList() as IReadOnlyList<VanAn.Shared.Domain.InvoiceItem>,
                                    "VND",
                                    "CASH",
                                    // P0.4 (NĐ 254/2026 + TT 91/2026): loại HĐĐT + cờ máy tính tiền — config-driven.
                                    context.Configuration["EInvoiceConfig:InvoiceForm"]
                                        ?? EInvoiceDataKeys.FormKhongMa,
                                    bool.TryParse(context.Configuration["EInvoiceConfig:IsCashierGeneratedInvoice"], out bool cashier)
                                        && cashier,
                                    Adjustment: adjustmentInfo);

                                var response = await provider.SubmitInvoiceAsync(request, ct);

                                if (response.Success)
                                {
                                    breaker.RecordSuccess(providerId);
                                    // W3 (P0.3): fix pipeline gap — mark SentToProvider + snapshot series
                                    // (trước đây không ai gọi → invoice kẹt PendingSend, webhook TaxApproved
                                    // luôn fail state transition → không HĐ nào đạt TaxApproved để điều chỉnh).
                                    if (invoice.Status == VanAn.Shared.Domain.InvoiceStatus.PendingSend)
                                    {
                                        invoice.MarkAsSentToProvider(new VanAn.Shared.Domain.ProviderId(providerId));
                                        invoice.SetInvoiceSeries(providerId == "viettel"
                                            ? context.Configuration["ViettelConfig:SerialNumber"]
                                            : context.Configuration["MisaConfig:InvoiceSeries"]);
                                        await db.SaveChangesAsync(ct);
                                    }
                                }
                                else
                                {
                                    breaker.RecordFailure(providerId);
                                    throw new InvalidOperationException(response.ErrorMessage);
                                }
                            };

                        return new RetryPolicyService(submitAction, logger);
                    });
                    _ = services.AddScoped<IComplianceService, ComplianceService>();
                    _ = services.AddScoped<IWebhookService, WebhookService>();
                    _ = services.AddScoped<IHKDRevenueClassificationService, HKDRevenueClassificationService>();
                    _ = services.AddScoped<ITenantProviderConfigurationService, TenantProviderConfigurationService>();
                    _ = services.AddScoped<IProviderManager, ProviderManager>();
                    _ = services.AddScoped<IFallbackService, FallbackService>();
                    _ = services.AddScoped<IEInvoiceOrchestrator, EInvoiceOrchestrator>();
                    _ = services.AddSingleton<ICircuitBreakerService, CircuitBreakerService>();
                    _ = services.AddHostedService<EInvoiceWorker>();

                    // UC1: QR Checkout Completion services (TODO: Sprint 3 incomplete - commented out for Phase 6 migration)
                    // _ = services.AddScoped<ICustomerRepository, CustomerRepository>();
                    // _ = services.AddScoped<ILoyaltyRewardsService, LoyaltyRewardsService>();
                    // _ = services.AddScoped<IGuestMergeService, GuestMergeService>();
                    // _ = services.AddScoped<ICheckoutCompletionService, CheckoutCompletionService>();
                    _ = services.AddScoped<IVanAnDbContext>(sp => sp.GetRequiredService<VanAnDbContext>());
                    // SRS Phase A: forward IAccountingDbContext (cần cho JournalPostingRetryWorker + accounting repos ở host này)
                    // T3 (Option C): dedicated AccountingDbContext — fallback to DefaultConnection in mono state.
                    string accountingConnectionString = context.Configuration.GetSection("ConnectionStrings")["AccountingConnection"] ?? connectionString;
                    _ = services.AddDbContext<VanAn.CoreHub.Infrastructure.AccountingDbContext>(options =>
                        options.UseNpgsql(accountingConnectionString));
                    _ = services.AddScoped<VanAn.CoreHub.Infrastructure.IAccountingDbContext>(sp => sp.GetRequiredService<VanAn.CoreHub.Infrastructure.AccountingDbContext>());
                    // _ = services.AddHttpClient<IMstLookupService, MstLookupService>("VietQR", client =>
                    // {
                    //     client.BaseAddress = new Uri("https://api.vietqr.io/v2/");
                    //     client.Timeout = TimeSpan.FromSeconds(3);
                    // });
                    _ = services.AddHostedService<BatchInvoiceProcessor>();

                    // Phase 6: Project Memory (PostgreSQL with SQLite fallback)
                    var dbProvider = context.Configuration["ProjectMemory:DatabaseProvider"] ?? "PostgreSQL";
                    var projectMemoryConnectionString = context.Configuration["ProjectMemory:ConnectionString"]
                        ?? (context.HostingEnvironment.IsProduction()
                            ? throw new InvalidOperationException("ProjectMemory:ConnectionString configuration is required in Production.")
                            : "Host=localhost;Port=5432;Database=vanan_project_memory;Username=vanan;Password=VanAn@2024!");

                    if (dbProvider.Equals("SQLite", StringComparison.OrdinalIgnoreCase))
                    {
                        services.AddDbContext<ProjectMemoryDbContext>(options =>
                            options.UseSqlite(projectMemoryConnectionString));
                    }
                    else
                    {
                        // PostgreSQL registration with explicit CEI flag
                        services.AddDbContext<ProjectMemoryDbContext>(options =>
                            options.UseNpgsql(projectMemoryConnectionString));

                        // Override constructor to inject usePostgresFeatures: true (CEI Standard)
                        services.AddScoped<ProjectMemoryDbContext>(sp =>
                        {
                            var options = sp.GetRequiredService<DbContextOptions<ProjectMemoryDbContext>>();
                            return new ProjectMemoryDbContext(options, usePostgresFeatures: true);
                        });
                    }

                    services.AddScoped<IProjectMemoryService, ProjectMemoryService>();

                    // Phase 6: Project Memory Health Check
                    services.AddHealthChecks()
                        .AddCheck<ProjectMemoryHealthCheck>("project-memory");

                    // Phase 6: Agent Executors
                    services.AddScoped<FeatureDeveloperExecutor>();
                    services.AddScoped<BuildFixerExecutor>();

                    // Phase 6: Project Memory Cleanup Service
                    services.Configure<ProjectMemoryCleanupOptions>(
                        context.Configuration.GetSection("ProjectMemoryCleanup"));
                    services.AddHostedService<ProjectMemoryCleanupService>();

                    // Phase 7: Semantic Search
                    string semanticSearchConnection = context.Configuration.GetSection("ConnectionStrings")["SemanticSearch"]
                        ?? "Data Source=semantic_search.db";
                    _ = services.AddSingleton<IVectorStore>(sp =>
                        new SqliteVectorStore(semanticSearchConnection, sp.GetRequiredService<ILogger<SqliteVectorStore>>()));
                    _ = services.AddSingleton<IEmbeddingService>(sp =>
                        new LocalEmbeddingService(sp.GetRequiredService<ILogger<LocalEmbeddingService>>()));
                    _ = services.AddSingleton<ISemanticSearchService, SemanticSearchService>();
                    _ = services.AddSingleton<IndexingPipeline>();

                    // Wave 0: JWT Authentication Foundation
                    _ = services.AddScoped<IJwtTokenService, JwtTokenService>();

                    // Wave 3: Excel Export Service
                    _ = services.AddScoped<IExcelExportService, ExcelExportService>();

                    // Logging
                    _ = services.AddLogging(builder => builder.AddConsole());
                });
        }
    }
}
