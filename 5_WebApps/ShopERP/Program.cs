using VanAn.Shared.Domain;
using VanAn.Shared.Services;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.FileProviders;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using System.Threading.RateLimiting;
using Microsoft.IdentityModel.Tokens;
using VanAn.CoreHub.Infrastructure;
using VanAn.CoreHub.Infrastructure.Entities;
using VanAn.CoreHub.Infrastructure.DataProtection;
using VanAn.CoreHub.Infrastructure.Messaging;
using VanAn.CoreHub.Hubs;
using VanAn.CoreHub.Services;
using VanAn.CoreHub.Services.Vouchers;
using VanAn.CoreHub.Services.Providers.EInvoice;
using VanAn.ShopERP.Infrastructure;
using VanAn.ShopERP.Services;
using VanAn.UI.Platform.Services;
using VanAn.UI.Platform.Extensions;
using Serilog;
using DemoUser = VanAn.Shared.Domain.Aggregates.UserAggregate.DemoUser;
using UserRole = VanAn.Shared.Domain.Aggregates.UserAggregate.UserRole;
[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("VanAn.Tests")]
[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("VanAn.Core.Tests")]
[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("VanAn.Integration.Tests")]
[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("VanAn.ShopERP.Tests")]

namespace VanAn.ShopERP
{
    public partial class Program
    {
        // Phase 2 Scaling: JSInvokable method cho circuit-keepalive.js — chỉ để giữ circuit busy, không logic.
        // JS gọi DotNet.invokeMethodAsync('VanAn.ShopERP', 'CircuitKeepalivePing') mỗi 10s.
        [Microsoft.JSInterop.JSInvokable]
        public static Task<bool> CircuitKeepalivePing() => Task.FromResult(true);

        public static async Task Main(string[] args)
        {
            // Npgsql 7+: Enable legacy timestamp behavior so DateTime with Kind=Unspecified works
            // with PostgreSQL 'timestamp with time zone' columns. Domain layer uses new DateTime(year, month, 1)
            // which has Kind=Unspecified — Npgsql 7+ requires UTC by default. This switch restores Npgsql 6 behavior.
            AppContext.SetSwitch("Npgsql.EnableLegacyTimestampBehavior", true);

            WebApplicationBuilder builder = WebApplication.CreateBuilder(args);

            // Architect: Dynamic file logging configuration
            _ = builder.Host.UseSerilog((context, config) =>
            {
                _ = config.WriteTo.Console(formatProvider: System.Globalization.CultureInfo.InvariantCulture);

                // Architect: Only enable Disk I/O logging if explicitly turned on in appsettings
                if (context.Configuration.GetValue<bool>("LoggingConfig:EnableFileLogging"))
                {
                    string? appName = System.Reflection.Assembly.GetExecutingAssembly().GetName().Name;
                    _ = config.WriteTo.File(
                        path: Path.Combine(AppContext.BaseDirectory, "Logs", $"{appName}-.txt"),
                        rollingInterval: RollingInterval.Day,
                        retainedFileCountLimit: 2,
                        formatProvider: System.Globalization.CultureInfo.InvariantCulture
                    );
                }
            });

            // Add services to the container.
            // SaaS W1: Validate Production config — fail fast if __REPLACE_* sentinels remain
            if (builder.Environment.IsProduction())
            {
                ValidateProductionConfig(builder.Configuration);
            }

            _ = builder.Services.AddRazorPages();
            _ = builder.Services.AddRazorComponents()
                .AddInteractiveServerComponents();
            // #126: Increase JS interop timeout for Tesseract.js OCR (first load downloads ~2MB WASM).
            // #126-fix: Keep-alive ping (15s) in guard-camera.js prevents idle disconnect.
            // No server-side circuit timeout change needed — ping keeps circuit active.
            builder.Services.Configure<Microsoft.AspNetCore.Components.Server.CircuitOptions>(options =>
            {
                options.JSInteropDefaultCallTimeout = TimeSpan.FromSeconds(60);
            });

            // FIX: JSON cycle detection — Order.Items[].Order navigation creates a cycle.
            // IgnoreCycles serializes back-references as null instead of throwing JsonException.
            builder.Services.Configure<Microsoft.AspNetCore.Mvc.JsonOptions>(options =>
            {
                options.JsonSerializerOptions.ReferenceHandler = System.Text.Json.Serialization.ReferenceHandler.IgnoreCycles;
            });

            // Add SignalR timeout configuration to prevent circuit disconnect
            // #130-fix: Increase MaximumReceiveMessageSize from 32KB default to 10MB.
            // Guard Scan page transfers base64 photo data URLs via JS interop — 1280x720 JPEG
            // at 0.85 quality = ~200-650KB base64, exceeds 32KB default → circuit disconnect.
            // (Also fixed by uploadCapturedPhoto JS-first pattern, but this is a safety net.)
            _ = builder.Services.AddServerSideBlazor()
                .AddHubOptions(options =>
                {
                    // Phase 1 Scaling: KeepAliveInterval 30s → 15s (ping dày hơn, khó bị proxy idle kill).
                    // ClientTimeoutInterval 60s → 120s (chờ lâu hơn trước tuyên bố circuit chết).
                    // Fixes "Kết nối bị gián đoạn" modal hiện mỗi vài chục giây khi proxy idle timeout < 30s.
                    options.KeepAliveInterval = TimeSpan.FromSeconds(15);
                    options.ClientTimeoutInterval = TimeSpan.FromSeconds(120);
                    options.HandshakeTimeout = TimeSpan.FromSeconds(15);
                    options.MaximumReceiveMessageSize = 10 * 1024 * 1024; // 10MB
                });

            // PHASE 5: SQLite with WAL Mode for Edge Node - Enhanced for concurrency
            // ADR-001 Edge: Allow SQLITE_DB_PATH env var override for Docker volume mounting
            // CRITICAL: ShopERP ALWAYS uses SQLite for ShopERPDbContext (orders, products, users).
            // This ensures local dev matches VPS production — no PostgreSQL fallback for order data.
            // PostgreSQL (VanAnDbContext) is ONLY for accounting (IAccountingDbContext).
            string connectionString =
                Environment.GetEnvironmentVariable("SQLITE_DB_PATH")
                ?? Environment.GetEnvironmentVariable("ConnectionStrings__DefaultConnection")
                ?? builder.Configuration.GetConnectionString("DefaultConnection")
                ?? $"Data Source={Path.Combine(AppContext.BaseDirectory, "vanan_shoperp.db")}";
            // Safety check: if connection string contains "Host=" or "Port=" it's PostgreSQL, not SQLite
            if (connectionString.Contains("Host=", StringComparison.OrdinalIgnoreCase) ||
                connectionString.Contains("Port=", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException(
                    $"ShopERPDbContext MUST use SQLite, but connection string appears to be PostgreSQL: '{connectionString}'. " +
                    "Check ConnectionStrings:DefaultConnection in appsettings. SQLite format: 'Data Source=vanan_shoperp.db'");
            }
            Console.WriteLine($"[ShopERP] ShopERPDbContext (SQLite) connection: {connectionString}");
            _ = builder.Services.AddDbContext<ShopERPDbContext>(options =>
                options.UseSqlite(connectionString));

            // Wave 2: Data Protection for PII field-level encryption
            string keyDirectory = builder.Configuration.GetSection("DataProtection")["KeyDirectory"]
                ?? Path.Combine(AppContext.BaseDirectory, "keys", "shoperp");
            _ = Directory.CreateDirectory(keyDirectory);
            _ = builder.Services.AddDataProtection()
                .PersistKeysToFileSystem(new DirectoryInfo(keyDirectory))
                .SetApplicationName(builder.Configuration.GetSection("DataProtection")["ApplicationName"] ?? "VanAnShopERP");

            // Wave 2: PII data migration service
            _ = builder.Services.AddScoped<CoreHub.Services.DataProtection.PiiDataMigrationService>();

            // Wave 7: Health checks with database validation
            _ = builder.Services.AddHealthChecks()
                .AddDbContextCheck<ShopERPDbContext>("shoperp_database");

            // Register IVanAnDbContext with ShopERPDbContext for Offline-First architecture
            // This decouples services from VanAnDbContext (PostgreSQL) and allows SQLite usage
            _ = builder.Services.AddScoped<IVanAnDbContext>(provider => provider.GetRequiredService<ShopERPDbContext>());

            // ADR-001: Accounting always online on PostgreSQL.
            // T3 (Option C — approved 2026-12-02): dedicated AccountingDbContext implements IAccountingDbContext.
            string accountingConnectionString =
                Environment.GetEnvironmentVariable("ACCOUNTING_CONNECTION_STRING")
                ?? builder.Configuration.GetConnectionString("AccountingConnection")
                ?? "Host=localhost;Port=5432;Database=vanan_accounting;Username=vanan_admin;Password=VanAn@2024!";
            _ = builder.Services.AddDbContext<VanAn.CoreHub.Infrastructure.AccountingDbContext>(options =>
                options.UseNpgsql(accountingConnectionString));
            _ = builder.Services.AddScoped<IAccountingDbContext>(provider =>
                provider.GetRequiredService<VanAn.CoreHub.Infrastructure.AccountingDbContext>());

            // T3: concrete VanAnDbContext retained ONLY for business-PG consumers that bypass the
            // interface seam (AdminController customers/loyalty lookup, e-invoice RetryPolicyService).
            // BUSINESS_CONNECTION unset → falls back to the accounting connection, which is byte-for-byte
            // today's behavior while everything is one mono database. Post-split (phase 5-6 runbook):
            // set BusinessConnection to the business database, AccountingConnection to the accounting DB.
            string businessConnectionString =
                Environment.GetEnvironmentVariable("BUSINESS_CONNECTION_STRING")
                ?? builder.Configuration.GetConnectionString("BusinessConnection")
                ?? accountingConnectionString;

            string accountingTarget = ConnectionStringTarget.DescribePostgresTarget(accountingConnectionString);
            string businessTarget = ConnectionStringTarget.DescribePostgresTarget(businessConnectionString);
            bool accountingTargetsSameDatabase = ConnectionStringTarget.IsSamePostgresDatabase(accountingConnectionString, businessConnectionString);

            _ = builder.Services.AddDbContext<VanAn.CoreHub.Infrastructure.VanAnDbContext>(options =>
                options.UseNpgsql(businessConnectionString));

            // Register NATS publisher as Singleton (holds NATS connection)
            // Required by OrderWorkflowService even without --sync-worker mode
            builder.Services.AddSingleton<INatsEventPublisher, NatsEventPublisher>();

            // W-1-T3: Always register IOutboxRepository (uses IVanAnDbContext → ShopERPDbContext SQLite)
            // Previously gated behind --sync-worker flag, which meant OrderWorkflowService could not enqueue events
            builder.Services.AddScoped<IOutboxRepository, OutboxRepository>();
            builder.Services.AddHostedService<AccountingPostingIntentWorker>();

            // Edge-Cell S1/T5: state-based divergence detection — scans committed Paid orders
            // against central accounting entries and requeues posting intents. Crash-safe net for
            // the small window where an order commits Paid but its intent row does not.
            builder.Services.AddScoped<IAccountingDivergenceDetector, AccountingDivergenceDetector>();
            builder.Services.AddHostedService<AccountingDivergenceDetectorWorker>();

            // Edge-Cell S1/T3: voucher numbering reconnect processor — deferred manual entries
            // are born numbered inside one central transaction (gap-free compliance invariant).
            builder.Services.AddScoped<IVoucherNumberingQueueProcessor, VoucherNumberingQueueProcessor>();
            builder.Services.AddHostedService<VoucherNumberingQueueWorker>();

            // Edge-Cell S1/T4: invoice obligations queue offline with IssuedAt preserved;
            // reconnect submission happens in original obligation order, SubmittedAt only on posting.
            builder.Services.AddScoped<IInvoiceObligationQueueProcessor, InvoiceObligationQueueProcessor>();
            builder.Services.AddHostedService<InvoiceObligationQueueWorker>();

            // Edge-Cell S1/T6: per-cell daily reconciliation — order count/sum vs accounting
            // entries keyed by order reference, mismatch reported as data (no healing here;
            // healing stays with the T5 detector path). Cell scope is an explicit parameter
            // until the Gate 5/D-6 cell-identity decision lands.
            builder.Services.AddScoped<IPerCellAccountingReconcileService, PerCellAccountingReconcileService>();

            // W-1-T3: NatsSyncWorker runs by default (configurable via Sync:Enabled, default true)
            // Previously gated behind --sync-worker CLI arg, which meant sync never ran in production
            // Note: JSON config uses "Sync": { "Enabled": true } → key is "Sync:Enabled"
            //       Env var equivalent: Sync__Enabled=true
            bool syncEnabled = builder.Configuration.GetValue<bool>("Sync:Enabled", true);
            if (syncEnabled)
            {
                builder.Services.AddHostedService<NatsSyncWorker>();
                Log.Information("NatsSyncWorker registered (Sync__Enabled=true) — Outbox → NATS sync active");
            }
            else
            {
                Log.Information("NatsSyncWorker disabled (Sync__Enabled=false)");
            }

            // REMOVED: SimpleOutboxProcessor — NatsSyncWorker is the single Outbox processor (W-1-T3 / S2)
            // Duplicate processor would cause double-publish to NATS.
            // builder.Services.AddHostedService<SimpleOutboxProcessor>();

            // REMOVED: Enhanced OrderWorkflowService with queue integration
            // builder.Services.AddScoped<VanAn.ShopERP.Services.IOrderWorkflowService, VanAn.ShopERP.Services.OrderWorkflowService>();

            // Register CoreHub Services (FIX: Use CoreHub interfaces and implementations)
            _ = builder.Services.AddScoped<CoreHub.Services.IShopConfigService, CoreHub.Services.ShopConfigService>();
            _ = builder.Services.AddScoped<Shared.Services.ISocialCampaignService, CoreHub.Services.SocialCampaignService>();
            // Loyalty Points Integrity (Batch 2, T1.4): POS writes route through the Gateway PG ledger
            // (single source of truth). Reads stay on the local SQLite mirror. Replaces the direct
            // CoreHub LoyaltyRewardsService (which wrote SQLite directly → points diverged from PG).
            _ = builder.Services.AddScoped<CoreHub.Services.ILoyaltyRewardsService, Services.LoyaltyRewardsServiceHttpProxy>();
            // Loyalty Points Integrity (Batch 2, T1.2): PG ledger proxy — OrderWorkflowService (POS
            // order completion) + RefundOrchestrationService route every loyalty write here.
            _ = builder.Services.AddScoped<CoreHub.Services.ILoyaltyPointLedgerService, Services.LoyaltyPointLedgerServiceHttpProxy>();
            // Loyalty Points Integrity (Batch 1): unified PG→SQLite mirror sync publisher.
            // Used by LoyaltyRewardsService (Silo earn/spend) — publishes vanan.cloud.loyalty.changed.{deviceId}
            // so the local LoyaltySyncSubscriber (and other ShopERP VPS of the same tenant) mirror the balance.
            _ = builder.Services.AddScoped<CoreHub.Services.LoyaltyBalanceSyncPublisher>();
            // TD-CUSTSYNC-001 / Issue #106: Customer identity merge service
            _ = builder.Services.AddScoped<CoreHub.Services.ICustomerMergeService, CoreHub.Services.CustomerMergeService>();
            _ = builder.Services.AddScoped<CoreHub.Services.IOnboardingService, CoreHub.Services.OnboardingService>();
            // Industry seed strategies — registered for IOnboardingService.ApplyTemplateAsync to resolve by IndustryCode.
            // Must match Gateway Program.cs registrations (lines 230-236).
            _ = builder.Services.AddScoped<CoreHub.Services.Onboarding.IIndustrySeedStrategy, CoreHub.Services.Onboarding.Strategies.FnbSeedStrategy>();
            _ = builder.Services.AddScoped<CoreHub.Services.Onboarding.IIndustrySeedStrategy, CoreHub.Services.Onboarding.Strategies.SpaSeedStrategy>();
            _ = builder.Services.AddScoped<CoreHub.Services.Onboarding.IIndustrySeedStrategy, CoreHub.Services.Onboarding.Strategies.HotelSeedStrategy>();
            _ = builder.Services.AddScoped<CoreHub.Services.Onboarding.IIndustrySeedStrategy, CoreHub.Services.Onboarding.Strategies.BarberSeedStrategy>();
            _ = builder.Services.AddScoped<CoreHub.Services.Onboarding.IIndustrySeedStrategy, CoreHub.Services.Onboarding.Strategies.ClothesSeedStrategy>();
            _ = builder.Services.AddScoped<CoreHub.Services.Onboarding.IIndustrySeedStrategy, CoreHub.Services.Onboarding.Strategies.HealthySeedStrategy>();
            _ = builder.Services.AddScoped<CoreHub.Services.Onboarding.IIndustrySeedStrategy, CoreHub.Services.Onboarding.Strategies.PetShopSeedStrategy>();
            _ = builder.Services.AddScoped<CoreHub.Services.Onboarding.IIndustrySeedStrategy, CoreHub.Services.Onboarding.Strategies.RetailSeedStrategy>();
            _ = builder.Services.AddScoped<CoreHub.Services.IVoiceCommandService, CoreHub.Services.VoiceCommandService>();
            _ = builder.Services.AddScoped<Shared.Services.ICustomerService, CoreHub.Services.CustomerService>();
            _ = builder.Services.AddScoped<CoreHub.Services.IOrderService, CoreHub.Services.OrderService>();
            _ = builder.Services.AddScoped<Shared.Services.IOrderWorkflowService, CoreHub.Services.OrderWorkflowService>();
            // Issue #195 (2026-10-19): order flow resolve qua Gateway API (PG source of truth)
            // — OrderWorkflowService inject optional IOrderFlowService cho dynamic transitions.
            _ = builder.Services.AddScoped<Shared.Services.IOrderFlowService, VanAn.ShopERP.Services.OrderFlowApiClient>();
            _ = builder.Services.AddScoped<Services.OrderFlowAdminApiClient>(); // #195 P3a: SystemAdmin CRUD client
            _ = builder.Services.AddScoped<Services.VoiceAdminApiClient>(); // VOICE SERVICE C3: /admin/voice (SystemAdmin)
            _ = builder.Services.AddScoped<Services.LivestreamAdminApiClient>(); // LIVESTREAM governance: /admin/livestreams (SystemAdmin, admin-grant-only)
            _ = builder.Services.AddScoped<Services.ReconcileAdminApiClient>(); // TRA SOÁT P4: SystemAdmin reconcile client
            _ = builder.Services.AddScoped<CoreHub.Services.IAccountingService, CoreHub.Services.AccountingEntryService>();
            // THU CHI & CÔNG NỢ MVP (P2, 2026-10-07): phiếu 131/331 + báo cáo + tuổi nợ FIFO (in-process, PG)
            _ = builder.Services.AddScoped<CoreHub.Services.CongNo.ICongNoService, CoreHub.Services.CongNo.CongNoService>();
            // NHẬP LIỆU & SỔ SÁCH P2 (#4, 2026-10-07): phiếu tay → JournalEntry (Sổ HKD/BCTC) + backfill
            _ = builder.Services.AddScoped<CoreHub.Services.Journal.IManualEntryJournalBridge, CoreHub.Services.Journal.ManualEntryJournalBridge>();
            _ = builder.Services.AddScoped<CoreHub.Services.Journal.IBackfillJournalEntriesService, CoreHub.Services.Journal.BackfillJournalEntriesService>();
            // SRS v1.2 W2 (2026-10-31): account map resolver + voucher numbering + attachments
            _ = builder.Services.AddScoped<CoreHub.Services.Journal.IAccountMapResolver, CoreHub.Services.Journal.AccountMapResolver>();
            _ = builder.Services.AddScoped<CoreHub.Services.IVoucherNumberService, CoreHub.Services.VoucherNumberService>();
            _ = builder.Services.AddScoped<CoreHub.Services.IAttachmentService, CoreHub.Services.AttachmentService>();
            _ = builder.Services.AddScoped<CoreHub.Services.IInternalTransferService, CoreHub.Services.InternalTransferService>();
            // Task G2 (2026-11-01): LLM hybrid — decorator IVoucherTextParseService. Rule-based chạy trước;
            // chỉ gọi Gemini API khi Unknown/Low/thiếu field (flag SmartEntryLlmEnabled + SmartEntryLlm__ApiKey).
            _ = builder.Services.AddScoped<CoreHub.Services.VoucherTextParseService>();
            // G4: session multi-voucher qua các trang (SmartEntryBar → Revenue/Expense)
            _ = builder.Services.AddScoped<VanAn.ShopERP.Components.Accounting.SmartEntrySessionState>();
            // Task PH/G1: Voucher Framework registry — thêm phiếu = Register 1 dòng
            // Task PH2: registry = single source of truth (intent→phiếu + dropdown 2 form).
            // Hosted types (HostPage != null): trang host quản lý posting — strategy null.
            _ = builder.Services.AddScoped<CoreHub.Services.Vouchers.VoucherTypeRegistry>(sp =>
            {
                var r = new CoreHub.Services.Vouchers.VoucherTypeRegistry();
                // ---- Hosted: Nhập Doanh Thu (thứ tự = thứ tự dropdown cũ — giữ hành vi form) ----
                r.Register(
                    new CoreHub.Services.Vouchers.VoucherTypeDefinition("revenue", "Thu doanh thu", "/accounting/revenue", null,
                        [new CoreHub.Services.Vouchers.VoucherField("amount", CoreHub.Services.Vouchers.VoucherFieldType.Amount, "Số Tiền", true, "amount"),
                         new CoreHub.Services.Vouchers.VoucherField("date", CoreHub.Services.Vouchers.VoucherFieldType.Date, "Ngày", true, "date")],
                        "", "/accounting/revenue"),
                    null, CoreHub.Services.VoucherIntent.Revenue);
                r.Register(
                    new CoreHub.Services.Vouchers.VoucherTypeDefinition("receivable", "Ghi nhận phải thu", "/accounting/revenue", null,
                        [new CoreHub.Services.Vouchers.VoucherField("amount", CoreHub.Services.Vouchers.VoucherFieldType.Amount, "Số Tiền", true, "amount"),
                         new CoreHub.Services.Vouchers.VoucherField("party", CoreHub.Services.Vouchers.VoucherFieldType.Party, "Đối tượng (khách hàng)", true, "doiTuong"),
                         new CoreHub.Services.Vouchers.VoucherField("date", CoreHub.Services.Vouchers.VoucherFieldType.Date, "Ngày", true, "date")],
                        "", "/accounting/revenue"),
                    null, CoreHub.Services.VoucherIntent.Receivable);
                r.Register(
                    new CoreHub.Services.Vouchers.VoucherTypeDefinition("receivable-payment", "Thu tiền khách trả nợ", "/accounting/revenue", null,
                        [new CoreHub.Services.Vouchers.VoucherField("amount", CoreHub.Services.Vouchers.VoucherFieldType.Amount, "Số Tiền", true, "amount"),
                         new CoreHub.Services.Vouchers.VoucherField("party", CoreHub.Services.Vouchers.VoucherFieldType.Party, "Đối tượng (khách hàng)", true, "doiTuong"),
                         new CoreHub.Services.Vouchers.VoucherField("date", CoreHub.Services.Vouchers.VoucherFieldType.Date, "Ngày", true, "date")],
                        "", "/accounting/revenue"),
                    null, CoreHub.Services.VoucherIntent.ReceivablePayment, CoreHub.Services.VoucherIntent.Advance); // Q3: Advance giữ mapping thu nợ + FIFO
                r.Register(
                    new CoreHub.Services.Vouchers.VoucherTypeDefinition("capital", "Góp vốn chủ sở hữu", "/accounting/revenue", null,
                        [new CoreHub.Services.Vouchers.VoucherField("amount", CoreHub.Services.Vouchers.VoucherFieldType.Amount, "Số Tiền", true, "amount"),
                         new CoreHub.Services.Vouchers.VoucherField("date", CoreHub.Services.Vouchers.VoucherFieldType.Date, "Ngày", true, "date")],
                        "", "/accounting/revenue"),
                    null, CoreHub.Services.VoucherIntent.Capital);
                // ---- Hosted: Nhập Chi Phí ----
                r.Register(
                    new CoreHub.Services.Vouchers.VoucherTypeDefinition("expense", "Chi phí", "/accounting/expenses", null,
                        [new CoreHub.Services.Vouchers.VoucherField("amount", CoreHub.Services.Vouchers.VoucherFieldType.Amount, "Số Tiền", true, "amount"),
                         new CoreHub.Services.Vouchers.VoucherField("date", CoreHub.Services.Vouchers.VoucherFieldType.Date, "Ngày", true, "date")],
                        "", "/accounting/expenses"),
                    null, CoreHub.Services.VoucherIntent.Expense);
                r.Register(
                    new CoreHub.Services.Vouchers.VoucherTypeDefinition("payable", "Ghi nhận phải trả", "/accounting/expenses", null,
                        [new CoreHub.Services.Vouchers.VoucherField("amount", CoreHub.Services.Vouchers.VoucherFieldType.Amount, "Số Tiền", true, "amount"),
                         new CoreHub.Services.Vouchers.VoucherField("party", CoreHub.Services.Vouchers.VoucherFieldType.Party, "Đối tượng (nhà cung cấp)", true, "doiTuong"),
                         new CoreHub.Services.Vouchers.VoucherField("date", CoreHub.Services.Vouchers.VoucherFieldType.Date, "Ngày", true, "date")],
                        "", "/accounting/expenses"),
                    null, CoreHub.Services.VoucherIntent.Payable);
                r.Register(
                    new CoreHub.Services.Vouchers.VoucherTypeDefinition("payable-payment", "Trả tiền người bán", "/accounting/expenses", null,
                        [new CoreHub.Services.Vouchers.VoucherField("amount", CoreHub.Services.Vouchers.VoucherFieldType.Amount, "Số Tiền", true, "amount"),
                         new CoreHub.Services.Vouchers.VoucherField("party", CoreHub.Services.Vouchers.VoucherFieldType.Party, "Đối tượng (nhà cung cấp)", true, "doiTuong"),
                         new CoreHub.Services.Vouchers.VoucherField("date", CoreHub.Services.Vouchers.VoucherFieldType.Date, "Ngày", true, "date")],
                        "", "/accounting/expenses"),
                    null, CoreHub.Services.VoucherIntent.PayablePayment);
                // ---- Hosted: Chuyển tiền nội bộ + route-only: Nhập mua ----
                r.Register(
                    new CoreHub.Services.Vouchers.VoucherTypeDefinition("transfer-out", "Chuyển tiền: NH → quỹ", "/accounting/transfers", null,
                        [new CoreHub.Services.Vouchers.VoucherField("amount", CoreHub.Services.Vouchers.VoucherFieldType.Amount, "Số Tiền", true, "amount"),
                         new CoreHub.Services.Vouchers.VoucherField("date", CoreHub.Services.Vouchers.VoucherFieldType.Date, "Ngày", true, "date")],
                        "", "/accounting/transfers"),
                    null, CoreHub.Services.VoucherIntent.TransferOut);
                r.Register(
                    new CoreHub.Services.Vouchers.VoucherTypeDefinition("transfer-in", "Chuyển tiền: quỹ → NH", "/accounting/transfers", null,
                        [new CoreHub.Services.Vouchers.VoucherField("amount", CoreHub.Services.Vouchers.VoucherFieldType.Amount, "Số Tiền", true, "amount"),
                         new CoreHub.Services.Vouchers.VoucherField("date", CoreHub.Services.Vouchers.VoucherFieldType.Date, "Ngày", true, "date")],
                        "", "/accounting/transfers"),
                    null, CoreHub.Services.VoucherIntent.TransferIn);
                r.Register(
                    new CoreHub.Services.Vouchers.VoucherTypeDefinition("purchase", "Phiếu Nhập Mua", "/accounting/purchase-receipts/new", null,
                        [new CoreHub.Services.Vouchers.VoucherField("amount", CoreHub.Services.Vouchers.VoucherFieldType.Amount, "Số Tiền", true, "amount"),
                         new CoreHub.Services.Vouchers.VoucherField("date", CoreHub.Services.Vouchers.VoucherFieldType.Date, "Ngày", true, "date")],
                        "", "/accounting/purchase-receipts/new"),
                    null, CoreHub.Services.VoucherIntent.Purchase);
                // ---- PH2: phiếu vay (generic page + strategy) ----
                r.Register(
                    new CoreHub.Services.Vouchers.VoucherTypeDefinition("loan-in", "Phiếu Vay Nhận Tiền", "/vouchers/loan-in", "01-TT",
                        [new CoreHub.Services.Vouchers.VoucherField("amount", CoreHub.Services.Vouchers.VoucherFieldType.Amount, "Số Tiền", true, "amount"),
                         new CoreHub.Services.Vouchers.VoucherField("date", CoreHub.Services.Vouchers.VoucherFieldType.Date, "Ngày", true, "date"),
                         new CoreHub.Services.Vouchers.VoucherField("account", CoreHub.Services.Vouchers.VoucherFieldType.Account, "Tài Khoản Vay (311/341)", true),
                         new CoreHub.Services.Vouchers.VoucherField("party", CoreHub.Services.Vouchers.VoucherFieldType.Party, "Ngân hàng / tổ chức cho vay", false, "doiTuong")],
                        "loan"),
                    new CoreHub.Services.Vouchers.LoanPostingStrategy(), CoreHub.Services.VoucherIntent.Loan);
                r.Register(
                    new CoreHub.Services.Vouchers.VoucherTypeDefinition("loan-repayment", "Phiếu Trả Nợ Vay", "/vouchers/loan-repayment", "02-TT",
                        [new CoreHub.Services.Vouchers.VoucherField("amount", CoreHub.Services.Vouchers.VoucherFieldType.Amount, "Số Tiền", true, "amount"),
                         new CoreHub.Services.Vouchers.VoucherField("date", CoreHub.Services.Vouchers.VoucherFieldType.Date, "Ngày", true, "date"),
                         new CoreHub.Services.Vouchers.VoucherField("account", CoreHub.Services.Vouchers.VoucherFieldType.Account, "Tài Khoản Vay (311/341)", true),
                         new CoreHub.Services.Vouchers.VoucherField("party", CoreHub.Services.Vouchers.VoucherFieldType.Party, "Ngân hàng nhận trả", false, "doiTuong")],
                        "loan"),
                    new CoreHub.Services.Vouchers.LoanPostingStrategy(), CoreHub.Services.VoucherIntent.LoanRepayment);
                // ---- PH3: CTGS (hosted — trang JournalVoucher) + Khấu hao + Ký quỹ (generic + strategy) ----
                r.Register(
                    new CoreHub.Services.Vouchers.VoucherTypeDefinition("journal-adjustment", "Phiếu Hạch Toán (CTGS)", "/accounting/journal-voucher", null,
                        [new CoreHub.Services.Vouchers.VoucherField("amount", CoreHub.Services.Vouchers.VoucherFieldType.Amount, "Số Tiền", false, "amount"),
                         new CoreHub.Services.Vouchers.VoucherField("date", CoreHub.Services.Vouchers.VoucherFieldType.Date, "Ngày", true, "date")],
                        "", "/accounting/journal-voucher"),
                    null, CoreHub.Services.VoucherIntent.JournalAdjustment);
                r.Register(
                    new CoreHub.Services.Vouchers.VoucherTypeDefinition("depreciation", "Phiếu Khấu Hao TSCĐ", "/vouchers/depreciation", null,
                        [new CoreHub.Services.Vouchers.VoucherField("amount", CoreHub.Services.Vouchers.VoucherFieldType.Amount, "Giá trị khấu hao", true, "amount"),
                         new CoreHub.Services.Vouchers.VoucherField("date", CoreHub.Services.Vouchers.VoucherFieldType.Date, "Ngày", true, "date"),
                         new CoreHub.Services.Vouchers.VoucherField("account", CoreHub.Services.Vouchers.VoucherFieldType.Account, "TK Chi Phí (627/641/642)", true),
                         new CoreHub.Services.Vouchers.VoucherField("party", CoreHub.Services.Vouchers.VoucherFieldType.Party, "Tên TSCĐ (nếu có)", false, "doiTuong")],
                        "depreciation"),
                    new CoreHub.Services.Vouchers.DepreciationPostingStrategy(), CoreHub.Services.VoucherIntent.Depreciation);
                r.Register(
                    new CoreHub.Services.Vouchers.VoucherTypeDefinition("deposit", "Phiếu Ký Quỹ / Ký Cược", "/vouchers/deposit", null,
                        [new CoreHub.Services.Vouchers.VoucherField("amount", CoreHub.Services.Vouchers.VoucherFieldType.Amount, "Số Tiền", true, "amount"),
                         new CoreHub.Services.Vouchers.VoucherField("date", CoreHub.Services.Vouchers.VoucherFieldType.Date, "Ngày", true, "date"),
                         new CoreHub.Services.Vouchers.VoucherField("mode", CoreHub.Services.Vouchers.VoucherFieldType.Select, "Loại", true, null, ["receive", "return"]),
                         new CoreHub.Services.Vouchers.VoucherField("party", CoreHub.Services.Vouchers.VoucherFieldType.Party, "Đối tượng", false, "doiTuong")],
                        "deposit"),
                    new CoreHub.Services.Vouchers.DepositPostingStrategy(), CoreHub.Services.VoucherIntent.Deposit);
                // ---- Generic (G1/G2 cũ): advance / stock-issue / asset-disposal ----
                r.Register(
                    new CoreHub.Services.Vouchers.VoucherTypeDefinition("advance", "Phiếu Tạm Ứng",
                        "/vouchers/advance", "02-TT",
                        [new CoreHub.Services.Vouchers.VoucherField("amount", CoreHub.Services.Vouchers.VoucherFieldType.Amount, "Số Tiền", true, "amount"),
                         new CoreHub.Services.Vouchers.VoucherField("date", CoreHub.Services.Vouchers.VoucherFieldType.Date, "Ngày", true, "date"),
                         new CoreHub.Services.Vouchers.VoucherField("party", CoreHub.Services.Vouchers.VoucherFieldType.Party, "Người Nhận / Đối tượng", true, "doiTuong")],
                        "advance"),
                    new CoreHub.Services.Vouchers.AdvancePostingStrategy(),
                    CoreHub.Services.VoucherIntent.AdvanceOut, CoreHub.Services.VoucherIntent.AdvanceSettle);
                r.Register(
                    new CoreHub.Services.Vouchers.VoucherTypeDefinition("stock-issue", "Phiếu Xuất Kho",
                        "/vouchers/stock-issue", "02-VT",
                        [new CoreHub.Services.Vouchers.VoucherField("amount", CoreHub.Services.Vouchers.VoucherFieldType.Amount, "Giá trị xuất kho", true, "amount"),
                         new CoreHub.Services.Vouchers.VoucherField("date", CoreHub.Services.Vouchers.VoucherFieldType.Date, "Ngày", true, "date"),
                         new CoreHub.Services.Vouchers.VoucherField("mode", CoreHub.Services.Vouchers.VoucherFieldType.Select, "Mục đích", true, null, ["production", "sale"])],
                        "stock-issue"),
                    new CoreHub.Services.Vouchers.StockIssuePostingStrategy(),
                    CoreHub.Services.VoucherIntent.StockOut);
                r.Register(
                    new CoreHub.Services.Vouchers.VoucherTypeDefinition("asset-disposal", "Thanh Lý TSCĐ",
                        "/vouchers/asset-disposal", "01-TSCĐ",
                        [new CoreHub.Services.Vouchers.VoucherField("assetName", CoreHub.Services.Vouchers.VoucherFieldType.Text, "Tên TSCĐ", true),
                         new CoreHub.Services.Vouchers.VoucherField("originalCost", CoreHub.Services.Vouchers.VoucherFieldType.Amount, "Nguyên giá 211", true),
                         new CoreHub.Services.Vouchers.VoucherField("accumulatedDepreciation", CoreHub.Services.Vouchers.VoucherFieldType.Amount, "Hao mòn 214", true),
                         new CoreHub.Services.Vouchers.VoucherField("liquidationPrice", CoreHub.Services.Vouchers.VoucherFieldType.Amount, "Giá thanh lý", true),
                         new CoreHub.Services.Vouchers.VoucherField("date", CoreHub.Services.Vouchers.VoucherFieldType.Date, "Ngày", true, "date"),
                         new CoreHub.Services.Vouchers.VoucherField("party", CoreHub.Services.Vouchers.VoucherFieldType.Party, "Người mua (nếu có)", false, "doiTuong")],
                        "asset-disposal"),
                    new CoreHub.Services.Vouchers.AssetDisposalPostingStrategy(),
                    CoreHub.Services.VoucherIntent.AssetDisposal);
                return r;
            });
            _ = builder.Services.AddScoped<CoreHub.Services.IVoucherTextParseService>(sp =>
                new CoreHub.Services.LlmEnhanceVoucherTextParseService(
                    sp.GetRequiredService<CoreHub.Services.VoucherTextParseService>(),
                    sp.GetRequiredService<IHttpClientFactory>(),
                    sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<CoreHub.Services.SmartEntryLlmOptions>>(),
                    sp.GetRequiredService<VanAn.Shared.Services.IShopFeatureSettingsService>(),
                    sp.GetRequiredService<ILogger<CoreHub.Services.LlmEnhanceVoucherTextParseService>>()));
            _ = builder.Services.Configure<CoreHub.Services.SmartEntryLlmOptions>(
                builder.Configuration.GetSection(CoreHub.Services.SmartEntryLlmOptions.Section));
            // Task G5 (2026-11-03): Smart Entry Vấn Đáp — hỏi-theo-slot rule-based, KHÔNG LLM.
            // Decorator IVoucherTextParseService vẫn dùng cho parse ban đầu (giữ LLM hybrid G2).
            _ = builder.Services.AddScoped<CoreHub.Services.ISmartEntryDialogService>(sp =>
                new CoreHub.Services.SmartEntryDialogService(
                    sp.GetRequiredService<CoreHub.Services.IVoucherTextParseService>(),
                    sp.GetRequiredService<CoreHub.Services.VoucherTextParseService>(),
                    sp.GetService<CoreHub.Services.IBankAccountService>(),
                    sp.GetService<ILogger<CoreHub.Services.SmartEntryDialogService>>(),
                    // G5 P2: chips đối tượng từ công nợ + category theo lịch sử tenant
                    sp.GetService<CoreHub.Services.CongNo.ICongNoService>(),
                    sp.GetService<CoreHub.Repositories.IAccountingEntryRepository>(),
                    // G5 P3: LLM interpret câu trả lời (flag SmartEntryLlmEnabled + key)
                    sp.GetService<IHttpClientFactory>(),
                    sp.GetService<Microsoft.Extensions.Options.IOptions<CoreHub.Services.SmartEntryLlmOptions>>(),
                    sp.GetService<VanAn.Shared.Services.IShopFeatureSettingsService>()));
            _ = builder.Services.AddScoped<CoreHub.Services.Purchase.IPurchaseReceiptService, CoreHub.Services.Purchase.PurchaseReceiptService>();
            // SRS v1.2 W6 tiếp (GĐ2, 2026-10-31): StockMovement — chỉ ShopERP host (SQLite).
            // PurchaseReceiptService nhận optional dep → tự inject khi có đăng ký.
            _ = builder.Services.AddScoped<CoreHub.Services.Stock.IStockMovementService, Services.StockMovementService>();
            // SRS v1.2 W3/D (M9): TK tiền per tenant (111 + 112x) + resolve paymentMethod→account
            _ = builder.Services.AddScoped<CoreHub.Services.IBankAccountService, CoreHub.Services.BankAccountService>();
            _ = builder.Services.AddScoped<CoreHub.Services.Journal.IAccountMapRuleService, CoreHub.Services.Journal.AccountMapRuleService>();
            // Task card 2026-11-01 (P2): Phiếu hạch toán CTGS — bút toán tay multi-line → JournalEntry trực tiếp
            _ = builder.Services.AddScoped<CoreHub.Services.Journal.IManualJournalVoucherService, CoreHub.Services.Journal.ManualJournalVoucherService>();
            _ = builder.Services.AddScoped<CoreHub.Services.Reconcile.IReconciliationItemService, CoreHub.Services.Reconcile.ReconciliationItemService>();
            _ = builder.Services.AddScoped<CoreHub.Services.Reconcile.IBankStatementService, CoreHub.Services.Reconcile.BankStatementService>();
            // SRS v1.2 W5/F (FR-CLS-003): checklist tra soát trước khi đóng kỳ trên UI tenant —
            // PeriodClosingService optional dep; thiếu DI → checklist bỏ qua âm thầm.
            _ = builder.Services.AddScoped<CoreHub.Services.Reconcile.IAccountingReconcileService, CoreHub.Services.Reconcile.AccountingReconcileService>();
            // NHẬP LIỆU & SỔ SÁCH P3 (#2, 2026-10-07): khai báo số dư đầu kỳ
            _ = builder.Services.AddScoped<CoreHub.Services.CongNo.IOpeningBalanceService, CoreHub.Services.CongNo.OpeningBalanceService>();
            // NHẬP LIỆU & SỔ SÁCH P4 (#1, 2026-10-08): import Excel xlsx+csv (dry-run 0 lỗi mới lưu)
            _ = builder.Services.AddScoped<CoreHub.Services.Import.IImportService, CoreHub.Services.Import.ImportService>();
            // KhachLink Full Flow W0: Shop feature toggle settings
            _ = builder.Services.AddScoped<Shared.Services.IShopFeatureSettingsService, CoreHub.Services.ShopFeatureSettingsService>();
            // #185-1: shared loyalty dashboard stats — used by LoyaltyController + LoyaltyDashboard.razor (in-process)
            _ = builder.Services.AddScoped<CoreHub.Services.ILoyaltyDashboardStatsService, CoreHub.Services.LoyaltyDashboardStatsService>();
            // VA-IIE Sprint B (P2, 2026-10-03): Inventory Intelligence services — in-process (pattern #185-1),
            // per-tenant SQLite (ShopERP). 6 services + 10 alert rules (IAlertRule).
            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.InventoryIntelligence.IRecipeService, VanAn.CoreHub.Services.InventoryIntelligence.RecipeService>();
            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.InventoryIntelligence.ITheoreticalConsumptionService, VanAn.CoreHub.Services.InventoryIntelligence.TheoreticalConsumptionService>();
            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.InventoryIntelligence.IVarianceAnalysisService, VanAn.CoreHub.Services.InventoryIntelligence.VarianceAnalysisService>();
            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.InventoryIntelligence.IFoodCostService, VanAn.CoreHub.Services.InventoryIntelligence.FoodCostService>();
            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.InventoryIntelligence.IAlertEngine, VanAn.CoreHub.Services.InventoryIntelligence.AlertEngine>();
            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.InventoryIntelligence.IAlertRule, VanAn.CoreHub.Services.InventoryIntelligence.AlertRules.IngVarianceHighRule>();
            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.InventoryIntelligence.IAlertRule, VanAn.CoreHub.Services.InventoryIntelligence.AlertRules.StockLowRule>();
            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.InventoryIntelligence.IAlertRule, VanAn.CoreHub.Services.InventoryIntelligence.AlertRules.ConsumptionOverLimitRule>();
            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.InventoryIntelligence.IAlertRule, VanAn.CoreHub.Services.InventoryIntelligence.AlertRules.SalesHighStockStableRule>();
            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.InventoryIntelligence.IAlertRule, VanAn.CoreHub.Services.InventoryIntelligence.AlertRules.StockDropNoSalesRule>();
            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.InventoryIntelligence.IAlertRule, VanAn.CoreHub.Services.InventoryIntelligence.AlertRules.MidShiftRestockUnusualRule>();
            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.InventoryIntelligence.IAlertRule, VanAn.CoreHub.Services.InventoryIntelligence.AlertRules.ConsumableOverStandardRule>();
            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.InventoryIntelligence.IAlertRule, VanAn.CoreHub.Services.InventoryIntelligence.AlertRules.CashMismatchRule>();
            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.InventoryIntelligence.IAlertRule, VanAn.CoreHub.Services.InventoryIntelligence.AlertRules.RecipeMissingRule>();
            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.InventoryIntelligence.IAlertRule, VanAn.CoreHub.Services.InventoryIntelligence.AlertRules.ShiftNotAcknowledgedRule>();
            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.InventoryIntelligence.IShiftReportService, VanAn.CoreHub.Services.InventoryIntelligence.ShiftReportService>();
            // VA-IIE Phase 3 (2026-10-05): Forecast (Restock + Stockout) — SRS §7.5.
            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.InventoryIntelligence.IForecastService, VanAn.CoreHub.Services.InventoryIntelligence.ForecastService>();
            // VA-IIE Phase 4 (2026-10-05): Profitability per Item/Shift — SRS §5.2.
            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.InventoryIntelligence.IProfitabilityService, VanAn.CoreHub.Services.InventoryIntelligence.ProfitabilityService>();
            // VA-IIE Phase 4 (2026-10-05): Alert notifier — config-only (Telegram + Zalo stub, fail-safe dispatcher).
            _ = builder.Services.AddSingleton<VanAn.CoreHub.Services.InventoryIntelligence.TelegramAlertNotifier>();
            _ = builder.Services.AddSingleton<VanAn.CoreHub.Services.InventoryIntelligence.ZaloAlertNotifier>();
            _ = builder.Services.AddSingleton<VanAn.CoreHub.Services.InventoryIntelligence.IAlertNotifier, VanAn.CoreHub.Services.InventoryIntelligence.AlertNotifierDispatcher>();
            _ = builder.Services.AddScoped<Services.Accounting.AccountingUIService>();
            _ = builder.Services.AddHttpContextAccessor();

            // ADD these new services for Unified API Integration:
            _ = builder.Services.AddScoped<IOrderManagementService, OrderManagementService>();
            _ = builder.Services.AddScoped<OrderManagementService>();

            // Add UI Platform services
            _ = builder.Services.AddScoped<ITenantService, TenantService>();
            _ = builder.Services.AddScoped<IThemeProvider, ThemeProvider>();
            _ = builder.Services.AddScoped<UI.Platform.Core.Interfaces.ICssAdapter, UI.Platform.Adapters.BootstrapAdapter>();

            // Realtime Platform P4 (F4): realtime chat/map clients + endpoint provider
            // (needed by the shop inbox page in P5).
            _ = builder.Services.AddRealtimePlatform();

            // Add SignalR client
            _ = builder.Services.AddSignalR();

            // ✅ FIXED: Error notification service
            _ = builder.Services.AddScoped<IErrorNotificationService, ErrorNotificationService>();

            // Register Repositories (FIX: Missing repository registration)
            _ = builder.Services.AddScoped<CoreHub.Domain.Repositories.ICustomerRepository, CoreHub.Infrastructure.Repositories.CustomerRepository>();

            // Register Repository implementations for refactored services (using IVanAnDbContext)
            _ = builder.Services.AddScoped<CoreHub.Repositories.IOrderRepository, CoreHub.Repositories.OrderRepository>();
            _ = builder.Services.AddScoped<CoreHub.Repositories.IAccountingEntryRepository, CoreHub.Repositories.AccountingEntryRepository>();
            _ = builder.Services.AddScoped<CoreHub.Repositories.IProductRepository, CoreHub.Repositories.ProductRepository>();
            _ = builder.Services.AddScoped<CoreHub.Repositories.IHKDBookRepository, CoreHub.Repositories.HKDBookRepository>();
            _ = builder.Services.AddScoped<CoreHub.Repositories.ILoyaltyRewardsRepository, CoreHub.Infrastructure.Repositories.LoyaltyRewardsRepository>();
            _ = builder.Services.AddScoped<CoreHub.Repositories.ISocialCampaignRepository, CoreHub.Infrastructure.Repositories.SocialCampaignRepository>();
            _ = builder.Services.AddScoped<CoreHub.Repositories.ISystemMetricsRepository, CoreHub.Infrastructure.Repositories.SystemMetricsRepository>();

            // Register Dashboard Service
            _ = builder.Services.AddScoped<CoreHub.Services.IDashboardService, CoreHub.Services.DashboardService>();

            // Audit Trail dependencies (required by AccountingEntryService)
            _ = builder.Services.AddScoped<VanAn.Shared.Domain.Common.ITenantProvider, Services.HttpContextTenantProvider>();
            _ = builder.Services.AddScoped<CoreHub.Domain.Repositories.IAuditLogRepository, CoreHub.Infrastructure.Repositories.AuditLogRepository>();
            _ = builder.Services.AddScoped<CoreHub.Services.IAuditTrailService, CoreHub.Services.AuditTrailService>();
            // Sprint 3 EXPANDED: async audit queue + background writer
            _ = builder.Services.AddSingleton<CoreHub.Services.AuditLogQueue>();
            _ = builder.Services.AddHostedService<CoreHub.Services.AuditLogBackgroundWriter>();

            // Sprint 2: Period Closing (PR#1)
            _ = builder.Services.AddScoped<CoreHub.Services.IReversalService, CoreHub.Services.ReversalService>();
            _ = builder.Services.AddScoped<CoreHub.Services.IPeriodClosingService, CoreHub.Services.PeriodClosingService>();

            // Add Memory Cache for ShopConfigService + W17-T1 OTP
            _ = builder.Services.AddMemoryCache();
            // Instance Feature Gate (2026-11-27): X-KhachLink-Domain → NavFlags kill-switch over tenant flags.
            _ = builder.Services.AddScoped<CoreHub.Services.IInstanceFeatureGate, CoreHub.Services.InstanceFeatureGate>();

            // Wave 8: HKD Book generation engine — required by /accounting/hkd-books UI page.
            // Dependency order: IFormulaEngine -> IPreAggregationService -> IDataProvider
            // -> IBookResultCache -> TemplateFactory (concrete) -> IHKDBookGenerationService
            // Wave 7: Lazy<IFormulaEngine> breaks circular dependency (FormulaEngine -> DataProvider
            // -> PreAggregation -> FormulaEngine). SmartPreAggregationService uses Lazy<IFormulaEngine>.
            _ = builder.Services.AddScoped<Lazy<CoreHub.Services.Formula.IFormulaEngine>>(sp => new Lazy<CoreHub.Services.Formula.IFormulaEngine>(() => sp.GetRequiredService<CoreHub.Services.Formula.IFormulaEngine>()));
            _ = builder.Services.AddScoped<CoreHub.Services.Formula.IFormulaEngine, CoreHub.Services.Formula.ProductionFormulaEngine>();
            _ = builder.Services.AddScoped<CoreHub.Services.PreAggregation.IPreAggregationService, CoreHub.Services.PreAggregation.SmartPreAggregationService>();
            _ = builder.Services.AddScoped<CoreHub.Services.Data.IDataProvider, CoreHub.Services.Data.ScopedDataProvider>();
            _ = builder.Services.AddScoped<CoreHub.Services.Cache.IBookResultCache, CoreHub.Services.Cache.BookResultCache>();
            _ = builder.Services.AddScoped<CoreHub.Services.Template.TemplateFactory>();
            // BUG-B6-2: Lazy<TemplateFactory> cho SmartPreAggregationService — cùng pattern
            // Lazy<IFormulaEngine> ở trên (phá vòng lặp PreAgg → Factory → DataProvider → PreAgg).
            _ = builder.Services.AddScoped<Lazy<CoreHub.Services.Template.TemplateFactory>>(sp => new Lazy<CoreHub.Services.Template.TemplateFactory>(() => sp.GetRequiredService<CoreHub.Services.Template.TemplateFactory>()));
            _ = builder.Services.AddScoped<CoreHub.Services.Template.IHKDBookGenerationService, CoreHub.Services.Template.HKDBookGenerationService>();
            _ = builder.Services.AddScoped<CoreHub.Services.IDnsnBookService, CoreHub.Services.DnsnBookService>();

            // Wave 8: HKD Book export service (DOCX via OpenXML + XLSX via EPPlus)
            _ = builder.Services.AddScoped<Services.IHKDBookExportService, Services.HKDBookExportService>();
            _ = builder.Services.AddScoped<Services.IFinancialReportExportService, Services.FinancialReportExportService>();
            _ = builder.Services.AddScoped<Services.PatronageExportService>();

            // E-Invoice Services (Sprint 3 — DI wiring for ShopERP host)
            // Mirrors 3_CoreHub/Program.cs registration. Required by InvoiceManagement.razor + HKDElectronicInvoiceController.
            _ = builder.Services.AddScoped<CoreHub.Services.Orchestration.IInvoicePolicyService, CoreHub.Services.Orchestration.InvoicePolicyService>();
            _ = builder.Services.Configure<ViettelConfig>(builder.Configuration.GetSection("ViettelConfig"));
            _ = builder.Services.AddHttpClient<ViettelEInvoiceProvider>("viettel", client =>
            {
                client.BaseAddress = new Uri(builder.Configuration["ViettelConfig:BaseUrl"] ?? "https://sinvoice.viettel.vn/");
                client.Timeout = TimeSpan.FromSeconds(30);
            });
            _ = builder.Services.Configure<MisaConfig>(builder.Configuration.GetSection("MisaConfig"));
            _ = builder.Services.AddHttpClient<MisaEInvoiceProvider>("misa", client =>
            {
                client.BaseAddress = new Uri(builder.Configuration["MisaConfig:BaseUrl"] ?? "https://api.meinvoice.vn/");
                client.Timeout = TimeSpan.FromSeconds(45);
            });
            _ = builder.Services.AddSingleton<IEInvoiceProviderRegistry>(sp =>
            {
                var registry = new EInvoiceProviderRegistry();
                registry.RegisterProvider("viettel", typeof(ViettelEInvoiceProvider));
                registry.RegisterProvider("misa",    typeof(MisaEInvoiceProvider));
                return registry;
            });
            _ = builder.Services.AddScoped<IEInvoiceProviderFactory, EInvoiceProviderFactory>();
            _ = builder.Services.AddSingleton<CoreHub.Services.Resilience.ICircuitBreakerService, CoreHub.Services.Resilience.CircuitBreakerService>();
            _ = builder.Services.AddScoped<CoreHub.Services.Orchestration.IRetryPolicyService>(sp =>
            {
                var factory = sp.GetRequiredService<IEInvoiceProviderFactory>();
                var breaker = sp.GetRequiredService<CoreHub.Services.Resilience.ICircuitBreakerService>();
                var db      = sp.GetRequiredService<CoreHub.Infrastructure.VanAnDbContext>();
                var logger  = sp.GetRequiredService<ILogger<CoreHub.Services.Orchestration.RetryPolicyService>>();

                Func<VanAn.Shared.Domain.ElectronicInvoiceId, CancellationToken, Task> submitAction =
                    async (invoiceId, ct) =>
                    {
                        var invoice = await db.ElectronicInvoices
                            .FirstOrDefaultAsync(i => i.InvoiceId == invoiceId, ct)
                            ?? throw new InvalidOperationException($"Invoice {invoiceId.Value} not found");

                        var providerId = invoice.CurrentProvider is not null
                            ? invoice.CurrentProvider.Value
                            : "viettel";

                        if (breaker.IsOpen(providerId))
                            throw new InvalidOperationException("Circuit breaker OPEN for provider: " + providerId);

                        var provider = factory.CreateProvider(providerId);

                        var supplierTaxCode = providerId == "viettel"
                            ? builder.Configuration["ViettelConfig:TaxCode"] ?? string.Empty
                            : builder.Configuration["MisaConfig:CompanyCode"] ?? string.Empty;

                        // W3 (P0.3 — Điều 10 TT 91/2026): map adjustment info từ entity.
                        EInvoiceAdjustmentInfo? adjustmentInfo = null;
                        if (invoice.AdjustmentType is not null)
                        {
                            int? adjInvType = null;
                            if (invoice.AdjustmentType == InvoiceAdjustmentType.Adjust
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
                            invoice.TenantId, invoice.InvoiceId, invoice.OrderId, invoice.InvoiceType,
                            invoice.Amount, invoice.VatAmount, invoice.TotalAmount,
                            invoice.CustomerName, invoice.CustomerTaxCode, invoice.CustomerAddress,
                            invoice.SubmittedAt ?? DateTime.UtcNow,
                            new Dictionary<string, string>(), supplierTaxCode,
                            invoice.Items.ToList() as IReadOnlyList<VanAn.Shared.Domain.InvoiceItem>,
                            "VND", "CASH",
                            // P0.4 (NĐ 254/2026 + TT 91/2026): loại HĐĐT + cờ máy tính tiền — config-driven.
                            builder.Configuration["EInvoiceConfig:InvoiceForm"]
                                ?? EInvoiceDataKeys.FormKhongMa,
                            bool.TryParse(builder.Configuration["EInvoiceConfig:IsCashierGeneratedInvoice"], out bool cashier)
                                && cashier,
                            Adjustment: adjustmentInfo);

                        var response = await provider.SubmitInvoiceAsync(request, ct);
                        if (response.Success)
                        {
                            breaker.RecordSuccess(providerId);
                            // W3 (P0.3): fix pipeline gap — mark SentToProvider + snapshot series
                            if (invoice.Status == VanAn.Shared.Domain.InvoiceStatus.PendingSend)
                            {
                                invoice.MarkAsSentToProvider(new VanAn.Shared.Domain.ProviderId(providerId));
                                invoice.SetInvoiceSeries(providerId == "viettel"
                                    ? builder.Configuration["ViettelConfig:SerialNumber"]
                                    : builder.Configuration["MisaConfig:InvoiceSeries"]);
                                await db.SaveChangesAsync(ct);
                            }
                        }
                        else
                        {
                            breaker.RecordFailure(providerId);
                            throw new InvalidOperationException(response.ErrorMessage);
                        }
                    };

                return new CoreHub.Services.Orchestration.RetryPolicyService(submitAction, logger);
            });
            _ = builder.Services.AddScoped<CoreHub.Services.Orchestration.IComplianceService, CoreHub.Services.Orchestration.ComplianceService>();
            _ = builder.Services.AddScoped<CoreHub.Services.Orchestration.IWebhookService, CoreHub.Services.Orchestration.WebhookService>();
            _ = builder.Services.AddScoped<CoreHub.Services.Orchestration.IHKDRevenueClassificationService, CoreHub.Services.Orchestration.HKDRevenueClassificationService>();
            _ = builder.Services.AddScoped<CoreHub.Infrastructure.Repositories.ITenantProviderConfigurationService, CoreHub.Infrastructure.Repositories.TenantProviderConfigurationService>();
            _ = builder.Services.AddScoped<CoreHub.Services.IProviderManager, CoreHub.Services.ProviderManager>();
            _ = builder.Services.AddScoped<CoreHub.Services.Orchestration.IFallbackService, CoreHub.Services.Orchestration.FallbackService>();
            _ = builder.Services.AddScoped<CoreHub.Services.Orchestration.IEInvoiceOrchestrator, CoreHub.Services.Orchestration.EInvoiceOrchestrator>();

            // W17-T1: Customer Identity services
            _ = builder.Services.AddScoped<VanAn.ShopERP.Services.IOtpService, VanAn.ShopERP.Services.OtpService>();
            // CAFE TAKE-AWAY W2: mã lấy đồ mirror (seller board)
            _ = builder.Services.AddScoped<VanAn.ShopERP.Services.PickupCodeStoreService>();
            // VS2 (venue-slots): registry bàn/phòng/ghế + status board — SQLite-only (D1)
            _ = builder.Services.AddScoped<VanAn.ShopERP.Services.IVenueSlotService, VanAn.ShopERP.Services.VenueSlotService>();
            // CAFE TAKE-AWAY W4: preference memory (SRS §12)
            _ = builder.Services.AddScoped<VanAn.ShopERP.Services.CustomerPreferenceService>();
            // BREAKFAST COMBO MVP — BC1: ledger gói suất trả trước (SQLite, atomic redeem)
            _ = builder.Services.AddScoped<VanAn.ShopERP.Services.IComboService, VanAn.ShopERP.Services.ComboService>();
            // Customer Context CC-W1 (2026-12-02): ngữ cảnh khách tại quầy — module trong ShopERP (SRS D14)
            _ = builder.Services.AddScoped<
                VanAn.ShopERP.Modules.CustomerContext.ICustomerContextService,
                VanAn.ShopERP.Modules.CustomerContext.CustomerContextService>();
            // CC-W2 (2026-12-02): visit log local — ghi lúc guard issue / POS / QR (D16)
            _ = builder.Services.AddScoped<
                VanAn.ShopERP.Modules.CustomerContext.IVisitRecorder,
                VanAn.ShopERP.Modules.CustomerContext.VisitRecorder>();
            // CC-W3 (2026-12-02): nhãn gu (rule → người duyệt) + sự cố nội bộ + gợi ý
            _ = builder.Services.AddScoped<
                VanAn.ShopERP.Modules.CustomerContext.IPreferenceLabelService,
                VanAn.ShopERP.Modules.CustomerContext.PreferenceLabelService>();
            _ = builder.Services.AddScoped<
                VanAn.ShopERP.Modules.CustomerContext.IIncidentService,
                VanAn.ShopERP.Modules.CustomerContext.IncidentService>();
            _ = builder.Services.AddScoped<VanAn.ShopERP.Modules.CustomerContext.RecommendationService>();
            // CC-claim (2026-12-03): gắn CustomerId vào visit khi khách claim QR giữ xe
            _ = builder.Services.AddScoped<
                VanAn.ShopERP.Modules.CustomerContext.IVisitClaimHandler,
                VanAn.ShopERP.Modules.CustomerContext.VisitClaimHandler>();
            _ = builder.Services.AddScoped<
                VanAn.ShopERP.Modules.CustomerContext.IVisitNotifier,
                VanAn.ShopERP.Modules.CustomerContext.VisitNotifier>();

            // CRM (2027-01-01): Customer 360 + segments + campaign rewards (/admin/customers upgrade)
            _ = builder.Services.AddScoped<
                VanAn.ShopERP.Modules.Crm.ICrmCustomerService,
                VanAn.ShopERP.Modules.Crm.CrmCustomerService>();
            _ = builder.Services.AddScoped<
                VanAn.ShopERP.Modules.Crm.ICrmSegmentService,
                VanAn.ShopERP.Modules.Crm.CrmSegmentService>();
            _ = builder.Services.AddScoped<
                VanAn.ShopERP.Modules.Crm.ICampaignRewardService,
                VanAn.ShopERP.Modules.Crm.CampaignRewardService>();
            _ = builder.Services.AddScoped<VanAn.ShopERP.Services.ICustomerTokenService, VanAn.ShopERP.Services.CustomerTokenService>();

            // PR2A (VanAn Priority): visit session — canonical trong SQLite (A1/D-ARCH1).
            // Timeout per-tenant qua SystemSetting (A4, cache ≤60s); timeout worker
            // honor BackgroundServices:EnablePrioritySessionTimeoutWorker (default ON).
            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.Priority.IPrioritySessionTimeoutProvider, VanAn.CoreHub.Services.Priority.PrioritySessionTimeoutProvider>();
            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.Priority.IPriorityMechanismGate, VanAn.CoreHub.Services.Priority.PriorityMechanismGate>(); // PR6A
            _ = builder.Services.AddScoped<VanAn.ShopERP.Modules.Priority.IPriorityVisitSessionService, VanAn.ShopERP.Modules.Priority.PriorityVisitSessionService>();
            // PR2D (VanAn Priority service fee): canonical config trên SQLite — owner writes
            // qua /settings/priority → UpsertConfigAsync + outbox up-sync sang Gateway PG.
            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.Priority.ITenantPriorityConfigService, VanAn.CoreHub.Services.Priority.TenantPriorityConfigService>();
            // PR3A (tenant SaaS metering): usage ingest wrapper — fail-open G9 tuyệt đối,
            // flag Metering:PriorityEnabled (default ON). Caller = Metering:CallerId env hiện có.
            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.Priority.IPriorityUsageMeteringService, VanAn.CoreHub.Services.Priority.PriorityUsageMeteringService>();
            // PR2E (VanAn Priority VIP profile): thin rank snapshot trên loyalty Silo.
            // - Rank thresholds: LoyaltyTenantConfig là PG-only (ShopERP Ignore) → loader đọc qua
            //   LoyaltyConfigApiClient → Gateway platform API.
            // - Points award: ILoyaltyPointLedgerService (HTTP proxy → PG ledger, idempotency key).
            // - Rank-up notify: NotificationCenterService + PushNotificationService hiện có (SRS §6).
            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.Priority.IVIPRankNotificationSink, VanAn.CoreHub.Services.Priority.VIPRankNotificationSink>();
            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.Priority.ITenantVIPProfileService>(sp =>
                new VanAn.CoreHub.Services.Priority.TenantVIPProfileService(
                    sp.GetRequiredService<VanAn.CoreHub.Infrastructure.IVanAnDbContext>(),
                    sp.GetService<ILogger<VanAn.CoreHub.Services.Priority.TenantVIPProfileService>>(),
                    outbox: sp.GetService<VanAn.CoreHub.Infrastructure.Messaging.IOutboxRepository>(),
                    notificationSink: sp.GetService<VanAn.CoreHub.Services.Priority.IVIPRankNotificationSink>(),
                    flagProvider: (t, ct) => sp.GetRequiredService<VanAn.Shared.Services.IShopFeatureSettingsService>()
                        .IsEnabledAsync(t.Value, "Priority_Enabled", ct),
                    ledger: sp.GetService<VanAn.CoreHub.Services.ILoyaltyPointLedgerService>(),
                    rankConfigLoader: async (t, ct) =>
                    {
                        var dto = await sp.GetRequiredService<Services.LoyaltyConfigApiClient>()
                            .GetTenantConfigAsync(t.Value, ct);
                        return new VanAn.CoreHub.Services.Priority.RankThresholdConfig(
                            dto.RankSilverThreshold, dto.RankGoldThreshold,
                            dto.RankPlatinumThreshold, dto.RankConfigVersion);
                    }));
            _ = builder.Services.AddHostedService<VanAn.ShopERP.Modules.Priority.PrioritySessionTimeoutWorker>();

            // PR2B (task card §4): Staff Priority Inbox — realtime token, eligibility,
            // fan-out (SignalR group ping + WebPush), push subscriptions, mini-profile
            // composer (PR1B enforcement) + shared inbox service cho controller/page.
            _ = builder.Services.AddSingleton<VanAn.CoreHub.Services.Priority.IPriorityRealtimeTokenService, VanAn.CoreHub.Services.Priority.PriorityRealtimeTokenService>();
            _ = builder.Services.AddScoped<VanAn.ShopERP.Modules.Priority.IPriorityStaffEligibilityService, VanAn.ShopERP.Modules.Priority.PriorityStaffEligibilityService>();
            _ = builder.Services.AddScoped<VanAn.ShopERP.Modules.Priority.IVipStaffAssignmentService, VanAn.ShopERP.Modules.Priority.VipStaffAssignmentService>();
            _ = builder.Services.AddScoped<VanAn.ShopERP.Modules.Priority.IPriorityBootstrapService, VanAn.ShopERP.Modules.Priority.PriorityBootstrapService>(); // PR-B: magic QR bootstrap
            _ = builder.Services.AddScoped<VanAn.ShopERP.Modules.Priority.IPriorityRealtimeNotifier, VanAn.ShopERP.Modules.Priority.PriorityRealtimeNotifier>();
            _ = builder.Services.AddSingleton<VanAn.ShopERP.Modules.Priority.IStaffPushSender, VanAn.ShopERP.Modules.Priority.StaffPushSender>();
            _ = builder.Services.AddScoped<VanAn.ShopERP.Modules.Priority.IPriorityStaffNotificationService, VanAn.ShopERP.Modules.Priority.PriorityStaffNotificationService>();
            _ = builder.Services.AddScoped<VanAn.ShopERP.Modules.Priority.IStaffPushSubscriptionService, VanAn.ShopERP.Modules.Priority.StaffPushSubscriptionService>();
            _ = builder.Services.AddScoped<VanAn.ShopERP.Modules.Priority.IPrioritySharedProfileClient, VanAn.ShopERP.Modules.Priority.PrioritySharedProfileClient>();
            _ = builder.Services.AddScoped<VanAn.ShopERP.Modules.Priority.IPriorityMiniProfileService, VanAn.ShopERP.Modules.Priority.PriorityMiniProfileService>();
            _ = builder.Services.AddScoped<VanAn.ShopERP.Modules.Priority.IPriorityStaffInboxService, VanAn.ShopERP.Modules.Priority.PriorityStaffInboxService>();

            // PR4B (contextual guidance): consent check → Gateway internal (fail-closed,
            // không cache — G-4), rule engine pure, AI assist opt-in qua Gateway forward.
            _ = builder.Services.AddScoped<VanAn.ShopERP.Services.Priority.IPriorityConsentChecker, VanAn.ShopERP.Services.Priority.PriorityConsentGatewayClient>();
            _ = builder.Services.AddScoped<VanAn.ShopERP.Services.Priority.IPriorityOnboardingGatewayClient, VanAn.ShopERP.Services.Priority.PriorityOnboardingGatewayClient>();
            // PR7B (SRS v2.3): silo plan CRUD forward → gateway internal (PG authoritative).
            _ = builder.Services.AddScoped<VanAn.ShopERP.Services.Priority.IPriorityPlansGatewayClient, VanAn.ShopERP.Services.Priority.PriorityPlansGatewayClient>();
            _ = builder.Services.AddScoped<VanAn.ShopERP.Modules.Priority.IPriorityAiGuidanceClient, VanAn.ShopERP.Modules.Priority.PriorityAiGuidanceClient>();
            _ = builder.Services.AddScoped<VanAn.ShopERP.Modules.Priority.IPriorityGuidanceService, VanAn.ShopERP.Modules.Priority.PriorityGuidanceService>();

            // PR4A (concierge call): routing contract — level 0 assigned/eligible staff,
            // level ≥1 Owner escalation. ShopERP-side staff intent client → Gateway.
            _ = builder.Services.AddScoped<VanAn.ShopERP.Modules.Priority.IPriorityStaffRoutingService, VanAn.ShopERP.Modules.Priority.PriorityStaffRoutingService>();
            _ = builder.Services.AddScoped<Services.IPriorityConciergeShopClient, Services.PriorityConciergeShopClient>();

            // PR2C: presentation pass (IDataProtection "PriorityPresentationPass.v1", TTL 120s)
            // + staff presentation-checkin + in-process rate guard.
            _ = builder.Services.AddSingleton(TimeProvider.System);
            _ = builder.Services.AddSingleton<VanAn.ShopERP.Modules.Priority.IPriorityPassRateLimiter, VanAn.ShopERP.Modules.Priority.PriorityPassRateLimiter>();
            _ = builder.Services.AddScoped<VanAn.ShopERP.Modules.Priority.IPriorityPresentationPassService, VanAn.ShopERP.Modules.Priority.PriorityPresentationPassService>();
            _ = builder.Services.AddScoped<VanAn.ShopERP.Modules.Priority.IPriorityPresentationCheckinService, VanAn.ShopERP.Modules.Priority.PriorityPresentationCheckinService>();
            _ = builder.Services.AddScoped<VanAn.ShopERP.Modules.Priority.IPartnerCredentialVerifyService, VanAn.ShopERP.Modules.Priority.PartnerCredentialVerifyService>();

            // MFA-1 (2026-11-10, user duyệt): Admin MFA — TOTP + trusted device + email fallback
            _ = builder.Services.AddScoped<CoreHub.Services.IMfaService, CoreHub.Services.MfaService>();

            // Tiered Auth Phase 1: Google OAuth
            _ = builder.Services.AddHttpClient<CoreHub.Services.IGoogleAuthService, CoreHub.Services.GoogleAuthService>(client =>
            {
                client.Timeout = TimeSpan.FromSeconds(15);
            });

            // FIX-BATCH-1: Missing DI registrations (verified unreachable via grep before this fix)
            // C1: QR code generation service (W2 — task card claimed COMPLETE but services never registered)
            // R2-0d: Consolidated — IShopQrCodeService merged into IQrCodeService (CoreHub). Single registration.
            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.IQrCodeService, VanAn.CoreHub.Services.QrCodeService>();
            // C2: CustomerRecommendationService (W3 — injected into ProductsController primary ctor, would throw at runtime)
            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.CustomerRecommendationService>();
            // C3: PushNotificationService (W4 — depends on IPushSubscriptionRepository which was also unregistered here)
            _ = builder.Services.AddScoped<VanAn.CoreHub.Domain.Repositories.IPushSubscriptionRepository, VanAn.CoreHub.Infrastructure.Repositories.PushSubscriptionRepository>();
            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.PushNotificationService>();
            // FIX-BATCH-3: IHostedService that subscribes to NATS "order.status.changed" and dispatches to PushNotificationService
            _ = builder.Services.AddHostedService<VanAn.CoreHub.Services.PushNotificationBackgroundService>();
            // Notification Hub (2026-10-15): thông báo owner + inbox khách (ghi PG — VanAnDbContext)
            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.INotificationCenterService, VanAn.CoreHub.Services.NotificationCenterService>();
            // NF-2: IOrderNotificationService for ShopERP scope — broadcasts on local /orderHub
            // so staff pages (Orders/Kitchen/Dashboard) update realtime. Was unregistered →
            // every SignalR call in OrderWorkflowService/KitchenService/OrderService was a no-op.
            _ = builder.Services.AddScoped<VanAn.CoreHub.Interfaces.IOrderNotificationService, VanAn.ShopERP.Services.ShopErpOrderNotificationService>();
            // Phase 5: Customer segmentation service for bulk push campaigns
            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.ICustomerSegmentationService, VanAn.CoreHub.Services.CustomerSegmentationService>();
            // Loyalty-B: Redemption system (catalog + redeem + fulfillment)
            _ = builder.Services.AddScoped<VanAn.CoreHub.Domain.Repositories.IRedemptionRepository, VanAn.CoreHub.Infrastructure.Repositories.RedemptionRepository>();
            _ = builder.Services.AddScoped<VanAn.Shared.Services.IRedemptionService, VanAn.CoreHub.Services.RedemptionService>();
            // Loyalty-C WS-B: Mission system (gamification — PWA install, OTP verify, birthday, social share)
            _ = builder.Services.AddScoped<VanAn.CoreHub.Domain.Repositories.IMissionRepository, VanAn.CoreHub.Infrastructure.Repositories.MissionRepository>();
            _ = builder.Services.AddScoped<VanAn.Shared.Services.IMissionService, VanAn.CoreHub.Services.MissionService>();

            // Loyalty Consistency Fix Phase 0 (Option B — multi-VPS ready):
            // HTTP proxies for Alliance services. ShopERP never connects to PG directly.
            // All Alliance operations route through Gateway internal API via HttpClient "GatewayInternal".
            // Auth: X-Internal-Api-Key header (shared secret — InternalLoyalty:ApiKey config).
            // Cache: LoyaltyModeResolver 60s TTL (mode changes rare), AllianceWalletService 10s TTL (writes invalidate).
            // Idempotency: caller provides stable key; HTTP proxy forwards in body; Gateway stores in AllianceTransaction.IdempotencyKey.
            _ = builder.Services.AddHttpClient("GatewayInternal", client =>
            {
                client.BaseAddress = new Uri(builder.Configuration["Gateway:BaseUrl"] ?? "http://gateway:8080");
                client.Timeout = TimeSpan.FromSeconds(10);
                string? apiKey = builder.Configuration["InternalLoyalty:ApiKey"];
                if (!string.IsNullOrEmpty(apiKey))
                {
                    client.DefaultRequestHeaders.Add("X-Internal-Api-Key", apiKey);
                }
            });
            _ = builder.Services.AddScoped<VanAn.Shared.Services.ILoyaltyModeResolver, VanAn.ShopERP.Services.LoyaltyModeResolverHttpProxy>();
            _ = builder.Services.AddScoped<VanAn.Shared.Services.IAllianceWalletService, VanAn.ShopERP.Services.AllianceWalletServiceHttpProxy>();
            // ATRS-3 (D3): token version client — login đọc version từ Gateway (PG) cho claim tv
            _ = builder.Services.AddScoped<VanAn.ShopERP.Services.ITokenVersionApiClient, VanAn.ShopERP.Services.TokenVersionApiClient>();
            // ATRS-9/ATRS-10 (Wave 3): staff dispute admin client → vanan-atrs qua Gateway YARP
            _ = builder.Services.AddScoped<VanAn.ShopERP.Services.AtrsAdminApiClient>();
            // Loyalty Consistency Fix Phase 2: shared balance-read helper (mode-aware)
            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.LoyaltyReadRouter>();

            // Loyalty-C WS-B: Birthday annual bonus job — runs daily, awards birthday bonus points + sends notification
            _ = builder.Services.AddHostedService<VanAn.ShopERP.Services.BirthdayBonusJob>();
            // Loyalty-C WS-C: Voucher expiry reminder job — runs daily, sends push notification for vouchers expiring within N days
            _ = builder.Services.AddHostedService<VanAn.ShopERP.Services.VoucherExpiryReminderJob>();

            // CC-W4-V6-F6 (FR-PV-5): purge visits older than 24 months — daily.
            _ = builder.Services.AddHostedService<VanAn.ShopERP.Services.VisitRetentionPurgeJob>();
            // WS-2: Promo campaign job — polls for pending campaigns and sends bulk push notifications
            _ = builder.Services.AddScoped<VanAn.CoreHub.Domain.Repositories.IPromoCampaignRepository, VanAn.CoreHub.Infrastructure.Repositories.PromoCampaignRepository>();
            _ = builder.Services.AddScoped<VanAn.Shared.Services.IPromoCampaignService, VanAn.CoreHub.Services.PromoCampaignService>();
            _ = builder.Services.AddHostedService<VanAn.ShopERP.Services.PromoCampaignJob>();

            // Sync: Subscribe to NATS "order.created" events from Gateway → sync to SQLite
            // Without this, ShopERP Owner cannot see orders created via Gateway (KhachLink checkout).
            _ = builder.Services.AddHostedService<VanAn.ShopERP.Services.OrderSyncSubscriber>();

            // Phase 3.5: Subscribe to NATS "order.payment.confirmed" events from Gateway → create accounting entries in SQLite
            // Single source of truth for accounting entries: ShopERP SQLite (not Gateway PG).
            _ = builder.Services.AddHostedService<VanAn.ShopERP.Services.PaymentConfirmedSubscriber>();

            // Loyalty Alliance Phase 2C: Subscribe to NATS "vanan.cloud.loyalty.changed.*" events
            // from AllianceWalletService (Gateway PG) → sync local SQLite LoyaltyRewards.PointBalance.
            // Keeps ShopERP UI in sync with cross-tenant Alliance wallet balance in real time.
            _ = builder.Services.AddHostedService<VanAn.ShopERP.Services.LoyaltySyncSubscriber>();

            // CC-claim (2026-12-03): Subscribe vanan.cloud.vehicle.claimed.* từ Gateway
            // GuardService.ClaimAsync → gắn CustomerId vào StoreVisitEvent (IVisitClaimHandler).
            _ = builder.Services.AddHostedService<VanAn.ShopERP.Services.VehicleClaimSyncSubscriber>();

            // PR2F (SRS AC-04): Subscribe vanan.cloud.consent.revoked (purpose=Presence)
            // + vanan.cloud.priority.mode.off → Cancel open PriorityVisitSession của customer
            // + emit PrioritySessionEnded. Toggle: EnablePrioritySessionEndSubscriber (ON).
            _ = builder.Services.AddHostedService<VanAn.ShopERP.Services.PrioritySessionEndSubscriber>();

            // PR3A: monthly ingest priority.membership (module-month) + priority.platform
            // (check-in volume tháng trước) cho tenant SaaS billing.
            // Toggle: EnablePriorityMonthlyMeteringJob (ON) + Metering:PriorityEnabled flag.
            _ = builder.Services.AddHostedService<VanAn.ShopERP.Services.PriorityMonthlyMeteringJob>();

            // Crawl-to-Onboard Pipeline (2026-08-25, Option A): Subscribe to NATS tenant events
            // from Gateway (vanan.cloud.tenant.verified + vanan.cloud.tenant.profile.updated)
            // → upsert Tenant row in SQLite with same Guid tenantId.
            // Data integrity: ensures tenant identity consistency PG↔SQLite (avoids accounting split
            // — order today gắn tenantId X PG, tomorrow gắn tenantId Y SQLite → số liệu sai).
            // Pending tenant events NOT synced (no business activity).
            _ = builder.Services.AddHostedService<VanAn.ShopERP.Services.TenantSyncSubscriber>();

            // Self-Serve Onboarding RV fix (2026-11-09): Subscribe vanan.cloud.user.upserted
            // → upsert DemoUser + UserTenant vào SQLite — owner verify-signup login được
            // (login đọc SQLite Users; user tạo ở PG cần sync giống tenant).
            _ = builder.Services.AddHostedService<VanAn.ShopERP.Services.UserSyncSubscriber>();

            // PA-7 (edge cell write-path): Subscribe vanan.cloud.cell.synced.{shopInstanceId}
            // → stamp OutboxMessage.SyncedAt on central-ingest ACK. Resend-until-ACK
            // (Sync__AwaitAck) makes delivery end-to-end durable; this subscriber closes the loop.
            _ = builder.Services.AddHostedService<VanAn.ShopERP.Services.CellSyncAckSubscriber>();

            // PA-9 (FR-8): WAN health probe → OfflineBanner + login notice.
            // Always-online (no probe) when Gateway:BaseUrl is absent.
            _ = builder.Services.AddSingleton<VanAn.ShopERP.Services.CellConnectivityService>();
            _ = builder.Services.AddSingleton<VanAn.ShopERP.Services.ICellConnectivity>(
                sp => sp.GetRequiredService<VanAn.ShopERP.Services.CellConnectivityService>());
            _ = builder.Services.AddHostedService(
                sp => sp.GetRequiredService<VanAn.ShopERP.Services.CellConnectivityService>());
            _ = builder.Services.AddHttpClient("CellConnectivityProbe");

            // PA-10 (FR-9): local receipt numbering RC-<cellcode>-<seq> — no-op khi Cell:Code trống.
            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.ILocalReceiptNumberService,
                VanAn.ShopERP.Services.LocalReceiptNumberService>();

            // Wave 7: Conditional distributed cache — Redis if configured, otherwise memory fallback
            string? redisConnection = builder.Configuration.GetConnectionString("Redis");
            if (!string.IsNullOrWhiteSpace(redisConnection))
            {
                _ = builder.Services.AddStackExchangeRedisCache(options => options.Configuration = redisConnection);
            }
            else
            {
                _ = builder.Services.AddDistributedMemoryCache();
            }

            // Wave 0: JWT Authentication Foundation
            _ = builder.Services.AddScoped<CoreHub.Services.IJwtTokenService, CoreHub.Services.JwtTokenService>();

            // Wave 1: Notification Integration (Brevo Email + ESMS SMS)
            _ = builder.Services.AddHttpClient<CoreHub.Services.IEmailService, CoreHub.Services.BrevoEmailService>(client =>
            {
                client.Timeout = TimeSpan.FromSeconds(15);
            });
            _ = builder.Services.AddHttpClient<CoreHub.Services.ISmsService, CoreHub.Services.EsmsNotificationService>(client =>
            {
                client.Timeout = TimeSpan.FromSeconds(15);
            });
            // Customer OTP email-first (2026-11-21): reuse CoreHub channel abstraction
            // (BrevoEmailOtpChannel primary 0đ → FallbackOtpChannel; SMS slot khi eSMS keys có).
            _ = builder.Services.AddScoped<CoreHub.Services.Otp.BrevoEmailOtpChannel>();
            _ = builder.Services.AddScoped<CoreHub.Services.Otp.IIdentityOtpChannel, CoreHub.Services.Otp.FallbackOtpChannel>();
            _ = builder.Services.AddScoped<Services.ICustomerOtpDelivery, Services.CustomerOtpDeliveryService>();
            _ = builder.Services.AddHttpClient("GatewayClient", client =>
            {
                client.Timeout = TimeSpan.FromSeconds(30);
            });
            // FIX: Cookie-forwarding HttpClient for Blazor pages that call own API endpoints
            // (TenantManagement impersonation). Default HttpClient doesn't forward auth cookies → 302 redirect.
            _ = builder.Services.AddHttpClient("CookieForwarding", (sp, client) =>
            {
                var ctx = sp.GetRequiredService<IHttpContextAccessor>().HttpContext;
                if (ctx != null)
                {
                    var cookies = ctx.Request.Headers.Cookie.ToString();
                    if (!string.IsNullOrEmpty(cookies))
                    {
                        client.DefaultRequestHeaders.Add("Cookie", cookies);
                    }
                }
                client.Timeout = TimeSpan.FromSeconds(30);
            });
            _ = builder.Services.AddScoped<CoreHub.Services.INotificationService, CoreHub.Services.CompositeNotificationService>();
            // Product Management (Phase 3): IProductService + IImageStorageService (Cloudinary)
            _ = builder.Services.AddScoped<CoreHub.Services.IProductService, CoreHub.Services.ProductService>();
            _ = builder.Services.AddScoped<CoreHub.Services.IImageStorageService, CoreHub.Services.CloudinaryImageStorageService>();
            // Wave 5: Tenant management
            _ = builder.Services.AddScoped<CoreHub.Services.ITenantManagementService, CoreHub.Services.TenantManagementService>();
            // Phase 2 Scaling: IShopInstanceService — required by TenantManagementService for capacity check.
            // ShopERP uses ShopInstanceApiClient (HTTP→Gateway) for UI operations, but TenantManagementService
            // (CoreHub) depends on IShopInstanceService directly. Register with HttpClient (same pattern as Gateway).
            _ = builder.Services.AddHttpClient<CoreHub.Services.IShopInstanceService, CoreHub.Services.ShopInstanceService>();
            // Wave 6: User & permission group management
            _ = builder.Services.AddScoped<CoreHub.Services.IUserManagementService, CoreHub.Services.UserManagementService>();
            // PA-9: self-service operations — offline-capable (SQLite on cell, PG on gateway)
            _ = builder.Services.AddScoped<CoreHub.Services.IUserSelfService, CoreHub.Services.UserSelfService>();
            _ = builder.Services.AddScoped<CoreHub.Services.IRoleAssignmentService, CoreHub.Services.RoleAssignmentService>();
            _ = builder.Services.AddScoped<CoreHub.Services.IPermissionGroupService, CoreHub.Services.PermissionGroupService>();
            // W3: VAS Account Chart service + HKD→DN account mapper (D9)
            _ = builder.Services.AddScoped<CoreHub.Services.IAccountChartService, CoreHub.Services.AccountChartService>();
            _ = builder.Services.AddScoped<CoreHub.Services.IHkdToEnterpriseAccountMapper, CoreHub.Services.HkdToEnterpriseAccountMapper>();
            // W4: VAS Enterprise Financial Report services (BS + IS + CF + TB)
            _ = builder.Services.AddScoped<CoreHub.Services.IBalanceSheetService, CoreHub.Services.BalanceSheetService>();
            _ = builder.Services.AddScoped<CoreHub.Services.IIncomeStatementService, CoreHub.Services.IncomeStatementService>();
            _ = builder.Services.AddScoped<CoreHub.Services.ICashFlowStatementService, CoreHub.Services.CashFlowStatementService>();
            _ = builder.Services.AddScoped<CoreHub.Services.ITrialBalanceService, CoreHub.Services.TrialBalanceService>();
            // W4b: B 09-DN Financial Statement Notes (TT 99/2025/TT-BTC)
            _ = builder.Services.AddScoped<CoreHub.Services.IFinancialStatementNotesService, CoreHub.Services.FinancialStatementNotesService>();
            // TUÂN THỦ PHÁP LÝ P0 (2026-10-16): Sổ Nhật ký chung + Sổ Cái (P0.2-Đ1) + kiểm soát ≥20 triệu (P0.1)
            _ = builder.Services.AddScoped<CoreHub.Services.GeneralLedger.IGeneralLedgerService, CoreHub.Services.GeneralLedger.GeneralLedgerService>();
            // W4 (P1.3): cảnh báo âm quỹ TK111 / âm kho TK152·156 — non-blocking warnings.
            _ = builder.Services.AddScoped<CoreHub.Services.IBalanceAlertService, CoreHub.Services.BalanceAlertService>();
            _ = builder.Services.AddScoped<CoreHub.Services.Payment.IPaymentComplianceService, CoreHub.Services.Payment.PaymentComplianceService>();
            // W8: VAS feature flag + tenant conversion services
            _ = builder.Services.AddScoped<CoreHub.Services.IVasFeatureFlagService, CoreHub.Services.VasFeatureFlagService>();
            _ = builder.Services.AddScoped<CoreHub.Services.ITenantConversionService, CoreHub.Services.TenantConversionService>();
            // Regime-lock (2026-10-30): resolve chuẩn kế toán hiệu lực (Type + override → AccountingStandardRules)
            _ = builder.Services.AddScoped<Services.Accounting.IAccountingStandardSelectionService, Services.Accounting.AccountingStandardSelectionService>();
            // Issue #197 (D1=A): tenant group claims cho metering check/ingest (SQLite mirror).
            _ = builder.Services.AddScoped<VanAn.Shared.Domain.Common.IMeteringTenantAttributeResolver, Services.MeteringTenantAttributeResolver>();
            // Wave 5: Gateway tenant onboarding API client (SystemAdmin JWT + HttpClient)
            _ = builder.Services.AddScoped<Services.TenantOnboardingApiClient>();
            // OCR Onboarding S2/S4 (2026-10-25): Gateway OCR-onboarding client (SystemAdmin JWT)
            _ = builder.Services.AddScoped<Services.OcrOnboardingApiClient>();
            // Phase 6: Gateway admin API clients for ShopInstances + FeaturedProducts management
            _ = builder.Services.AddScoped<Services.ShopInstanceApiClient>();
            // Edge-Cell S2-9 (2026-12-06): Gateway admin API client for the cell fleet registry
            _ = builder.Services.AddScoped<Services.CellApiClient>();
            // KhachLink Multi-Profile R1 Sprint 4: admin API client for KhachLinkInstance CRUD
            _ = builder.Services.AddScoped<Services.KhachLinkInstanceApiClient>();
            // Domain Reseller R1: admin API client for TenantDomain CRUD + registrar DNS operations
            _ = builder.Services.AddScoped<Services.DomainRegistrarApiClient>();
            _ = builder.Services.AddScoped<Services.FeaturedProductApiClient>();
            // BR-4 (2026-12): Gateway business-registration admin console client
            _ = builder.Services.AddScoped<Services.IBizRegApiClient, Services.BizRegApiClient>();
            // 2026-10-01: business-info lookup (phiếu thu/chi MST → doanh nghiệp) via Gateway proxy
            _ = builder.Services.AddScoped<Services.IBusinessInfoApiClient, Services.BusinessInfoApiClient>();
            _ = builder.Services.AddScoped<Services.ProductReferralConfigApiClient>();
            _ = builder.Services.AddScoped<Services.CommunityAdminApiClient>();
            _ = builder.Services.AddScoped<Services.TenantCommunityAdminApiClient>(); // R2: Owner-scoped role activation
            // Realtime Platform P5 (2026-09-18): shop inbox — Owner JWT → /api/realtime/shop/conversations
            _ = builder.Services.AddScoped<Services.ShopInboxApiClient>();
            // Notification Hub (2026-10-15): thông báo owner — Owner JWT → /api/v1/notifications/owner/*
            _ = builder.Services.AddScoped<Services.NotificationApiClient>();
            // Phí nền tảng P4: usage metering client — thin per-host wrapper (task_p4 D2, no shared DLL).
            // Missing Metering:* config → client self-disables (staging works without metering).
            _ = builder.Services.AddHttpClient<VanAn.Shared.Domain.Common.IMeteringClient, Services.MeteringApiClient>(c =>
            {
                var baseUrl = builder.Configuration["Metering:BaseUrl"];
                if (!string.IsNullOrWhiteSpace(baseUrl)) c.BaseAddress = new Uri(baseUrl);
                c.Timeout = TimeSpan.FromSeconds(3);
                var callerId = builder.Configuration["Metering:CallerId"];
                var callerKey = builder.Configuration["Metering:CallerKey"];
                if (!string.IsNullOrEmpty(callerId)) c.DefaultRequestHeaders.TryAddWithoutValidation("X-Caller-Id", callerId);
                if (!string.IsNullOrEmpty(callerKey)) c.DefaultRequestHeaders.TryAddWithoutValidation("X-Metering-Key", callerKey);
            });
            // P6: admin client riêng — caller "sysadmin" (CallerKey.IsAdmin) cho /v1/rate-cards CRUD.
            _ = builder.Services.AddHttpClient<Services.MeteringRateCardApiClient>(c =>
            {
                var baseUrl = builder.Configuration["Metering:BaseUrl"];
                if (!string.IsNullOrWhiteSpace(baseUrl)) c.BaseAddress = new Uri(baseUrl);
                c.Timeout = TimeSpan.FromSeconds(10);
                var adminId = builder.Configuration["Metering:AdminCallerId"];
                var adminKey = builder.Configuration["Metering:AdminKey"];
                if (!string.IsNullOrEmpty(adminId)) c.DefaultRequestHeaders.TryAddWithoutValidation("X-Caller-Id", adminId);
                if (!string.IsNullOrEmpty(adminKey)) c.DefaultRequestHeaders.TryAddWithoutValidation("X-Metering-Key", adminKey);
            });
            // P7: expose the same typed client under its concrete type so pages can use
            // wallet/ledger/topup methods beyond the IMeteringClient contract.
            _ = builder.Services.AddTransient(sp =>
                (Services.MeteringApiClient)sp.GetRequiredService<VanAn.Shared.Domain.Common.IMeteringClient>());
            // task_ai_p2: vanan-ai knowledge sync client — self-disable khi thiếu TenantAi:* config.
            _ = builder.Services.AddHttpClient<Services.ITenantAiClient, Services.TenantAiApiClient>(c =>
            {
                var baseUrl = builder.Configuration["TenantAi:BaseUrl"];
                if (!string.IsNullOrWhiteSpace(baseUrl)) c.BaseAddress = new Uri(baseUrl);
                c.Timeout = TimeSpan.FromSeconds(30);
                var callerId = builder.Configuration["TenantAi:CallerId"];
                var callerKey = builder.Configuration["TenantAi:CallerKey"];
                if (!string.IsNullOrEmpty(callerId)) c.DefaultRequestHeaders.TryAddWithoutValidation("X-Caller-Id", callerId);
                if (!string.IsNullOrEmpty(callerKey)) c.DefaultRequestHeaders.TryAddWithoutValidation("X-Ai-Key", callerKey);
            });
            _ = builder.Services.AddScoped<Services.ITenantAiKnowledgeSync, Services.TenantAiKnowledgeSyncService>();
            _ = builder.Services.AddScoped<Services.IMenuOcrService, Services.MenuOcrService>();
            _ = builder.Services.AddScoped<Services.IKnowledgeFileTextExtractor, Services.KnowledgeFileTextExtractor>();
            _ = builder.Services.AddScoped<Services.IOcrMenuKnowledgeService, Services.OcrMenuKnowledgeService>();
            _ = builder.Services.AddScoped<Services.IWebContentExtractor, Services.WebContentExtractorService>();
            _ = builder.Services.AddHostedService<Services.TenantAiKnowledgeReconcileService>();
            _ = builder.Services.AddScoped<Services.FeatureUsageRecorder>();
            // Nav menu SSOT (2026-09-19): single menu definition per role used by all layouts
            _ = builder.Services.AddScoped<Services.IShopErpMenuService, Services.ShopErpMenuService>();
            _ = builder.Services.AddScoped<Services.CampaignApiClient>();
            _ = builder.Services.AddScoped<Services.TenantApiClient>();
            // Crawl-to-Onboard Phase 7 (2026-08-26): Claims queue + Pending + Duplicates + Crawl trigger.
            _ = builder.Services.AddScoped<Services.TenantClaimApiClient>();
            // Self-Serve Onboarding P2 (2026-11-09): onboarding flags GET/PUT (SystemAdmin JWT).
            _ = builder.Services.AddScoped<Services.OnboardingFlagsApiClient>();
            // Membership Infrastructure (2026-09-29): HTX review queue + member registry (Owner JWT — HtxMembershipOfficer).
            _ = builder.Services.AddScoped<Services.MembershipApiClient>();
            // Member-as-User (2026-12-30): member portal — HtxMember JWT → /api/member/me/* + /api/membership/members/me.
            _ = builder.Services.AddScoped<Services.MemberPortalApiClient>();
            // 2026-10-02 (user directive): 2 luồng admin — tenant→HTX + member add/nâng cấp CTV (SystemAdmin JWT).
            _ = builder.Services.AddScoped<Services.MembershipAdminApiClient>();
            // CEE CE-1.1 (2026-12-20): sổ vốn góp + roster quản trị HTX (SystemAdmin JWT).
            _ = builder.Services.AddScoped<Services.HtxAdminApiClient>();
            _ = builder.Services.AddScoped<Services.IdentityDocsAdminApiClient>();
            // REQ-1.2: Background service toggle — admin UI + service runtime check
            _ = builder.Services.AddScoped<CoreHub.Services.IBackgroundServiceToggleService, Services.BackgroundServiceToggleApiClient>();
            // VALCN v2.0 Phase 1: Feature flag toggle — admin UI + service runtime check (default OFF)
            _ = builder.Services.AddScoped<CoreHub.Services.IFeatureFlagService, Services.FeatureFlagApiClient>();
            // OCR Hub S2: OCR engine config — admin UI + client OCR Hub (default Tesseract)
            _ = builder.Services.AddScoped<CoreHub.Services.IOcrConfigService, Services.OcrConfigApiClient>();
            // VALCN v2.0 Phase 3: Loyalty budget enforcement — HTTP proxy to Gateway (ShopERP SQLite ignores LoyaltyTenantConfig)
            _ = builder.Services.AddScoped<CoreHub.Services.ILoyaltyBudgetService, Services.LoyaltyBudgetServiceHttpProxy>();
            // VALCN v2.0 Phase 7: Network dashboard — HTTP client to Gateway (cross-tenant PG queries)
            _ = builder.Services.AddScoped<Services.NetworkDashboardHttpService>();
            // VA-FI-MVP2 Phase 3 (2026-08-21): Financial Intelligence — HTTP proxy to Gateway
            // (ShopERP does NOT inject IVanAnDbContext for MVP-2 — accounting source of truth is Gateway PG).
            _ = builder.Services.AddScoped<Services.FinancialIntelligenceHttpService>();
            // Booking P5.8 (2026-10-06, SRS v1.1 MVP): tenant booking ops — HTTP proxy to Gateway
            // (booking data sống ở Gateway PG — D1; ShopERP KHÔNG query booking tables trực tiếp).
            _ = builder.Services.AddScoped<Services.IBookingTenantApiClient, Services.BookingTenantApiClient>();
            // LIVESTREAM (SRS G1): seller control-plane — stream key/pin/end qua Gateway API
            _ = builder.Services.AddScoped<Services.ILivestreamApiClient, Services.LivestreamApiClient>();
            // UNIVERSAL AI ASSISTANT W1 (2026-11-22): hosted AI Link management.
            _ = builder.Services.AddScoped<Services.IAssistantLinkApiClient, Services.AssistantLinkApiClient>();
            // Loyalty Alliance Phase 5A — admin config + migration API client (Gateway PG)
            _ = builder.Services.AddScoped<Services.LoyaltyConfigApiClient>();
            // #100: KhachLink home settings admin API client (Gateway PG — global, not per-tenant)
            _ = builder.Services.AddScoped<Services.KhachLinkHomeSettingsApiClient>();
            // #121.3: Global Redemption Catalog admin API client (Gateway PG)
            _ = builder.Services.AddScoped<Services.GlobalRedemptionCatalogApiClient>();
            // Sprint 7 — Commerce Mode + Community Fund + Product Cost Price admin API clients
            _ = builder.Services.AddScoped<Services.CommerceModeApiClient>();
            _ = builder.Services.AddScoped<Services.TenantRegistrationApiClient>();
            _ = builder.Services.AddScoped<Services.ITenantRegistrationApiClient>(sp => sp.GetRequiredService<Services.TenantRegistrationApiClient>());
            _ = builder.Services.AddScoped<Services.IPartnerNetworkApiClient, Services.PartnerNetworkApiClient>();
            _ = builder.Services.AddScoped<Services.ICredentialIssuerApiClient, Services.CredentialIssuerApiClient>();
            _ = builder.Services.AddScoped<Services.IPrivacyRequestsAdminApiClient, Services.PrivacyRequestsAdminApiClient>();
            _ = builder.Services.AddScoped<Services.IPriorityMechanismsAdminApiClient, Services.PriorityMechanismsAdminApiClient>(); // PR6A
            _ = builder.Services.AddScoped<Services.CommunityFundApiClient>();
            _ = builder.Services.AddScoped<Services.WithdrawalApiClient>(); // Settlement Batch-3 (TC-09)
            _ = builder.Services.AddScoped<Services.TncnWithholdingApiClient>(); // A1 TNCN (2026-12-08)
            _ = builder.Services.AddScoped<Services.ComplianceApiClient>(); // A2 invoice obligations (2026-12-08)
            _ = builder.Services.AddScoped<Services.ITmdtProfileApiClient, Services.TmdtProfileApiClient>(); // BCT Compliance G2
            _ = builder.Services.AddScoped<Services.TncnWithholdingExportService>(); // A1 TNCN Excel export
            _ = builder.Services.AddScoped<Services.ProductCostPriceApiClient>();
            // CC-S6-T5 — Collaborator Verification admin API client
            _ = builder.Services.AddScoped<Services.CollaboratorVerificationApiClient>();
            // Sprint B — Settlement history admin API client
            _ = builder.Services.AddScoped<Services.SettlementApiClient>();
            // #126: Guard QR Verify — Guard API client (mints Guard-role JWT, not SystemAdmin)
            _ = builder.Services.AddScoped<Services.GuardApiClient>();
            _ = builder.Services.AddScoped<Services.IParkingCameraApiClient, Services.ParkingCameraApiClient>(); // A5
            _ = builder.Services.AddScoped<Services.DeliveryEvidenceApiClient>(); // D1 slice 3: packing evidence
            _ = builder.Services.AddScoped<Services.R2StorageApiClient>();
            // Wave 14: API Key management
            _ = builder.Services.AddScoped<VanAn.Shared.Repositories.IApiKeyRepository, CoreHub.Infrastructure.Repositories.ApiKeyRepository>();
            _ = builder.Services.AddScoped<CoreHub.Services.IApiKeyManagementService, CoreHub.Services.ApiKeyManagementService>();
            // VOICE PRESENCE (2026-11-21): state bus giữa VoicePresencePanel (UserHeader)
            // và VoiceCallPanel (chat) — scoped per circuit.
            _ = builder.Services.AddScoped<UI.Platform.Components.Realtime.VoiceCallCoordinator>();

            // ✅ FIXED: Enterprise authentication configuration
            // DefaultChallengeScheme = Cookie so [Authorize] redirects to LoginPath (/Login)
            // instead of triggering OIDC discovery (Gateway is not an identity server).
            // VA-FI-MVP2 Bug 3 fix: Added JWT Bearer as secondary scheme for service-to-service
            // auth (Gateway ShopErpProductCatalogService mints Owner JWT to fetch products).
            // ForwardDefaultSelector: when Authorization: Bearer header is present, use JWT Bearer
            // instead of Cookie — same pattern as Gateway.
            var shopJwtSecret = builder.Configuration["Jwt:Secret"]
                ?? throw new InvalidOperationException("Jwt:Secret configuration is required in ShopERP.");
            var shopJwtIssuer = builder.Configuration["Jwt:Issuer"] ?? "VanAnShopERP";
            var shopJwtAudience = builder.Configuration["Jwt:Audience"] ?? "VanAnApi";

            _ = builder.Services.AddAuthentication(options =>
            {
                options.DefaultScheme = CookieAuthenticationDefaults.AuthenticationScheme;
                options.DefaultChallengeScheme = CookieAuthenticationDefaults.AuthenticationScheme;
            })
            .AddCookie(options =>
            {
                options.Cookie.Name = ".VanAn.Auth";
                options.Cookie.HttpOnly = true;
                // Lax (not Strict) — allows cookie to be sent on top-level navigation
                // and cross-subdomain requests (khachvip.online ↔ www.khachvip.online).
                // Strict blocks cookie when navigating from external sites.
                options.Cookie.SameSite = SameSiteMode.Lax;
                // Production: share cookie across khachvip.online and www.khachvip.online.
                // Without Cookie.Domain, the cookie is bound to the exact host that set it,
                // so login on khachvip.online is not recognized on www.khachvip.online (and vice versa).
                // Dev: no domain (localhost single host).
                var cookieDomain = builder.Configuration["Auth:CookieDomain"];
                if (!string.IsNullOrWhiteSpace(cookieDomain))
                {
                    options.Cookie.Domain = cookieDomain;
                }
                // Development: allow cookies over HTTP for local smoke test (no HTTPS cert needed).
                // Production: Always (HTTPS only) — defense in depth.
                options.Cookie.SecurePolicy = builder.Environment.IsDevelopment()
                    ? CookieSecurePolicy.SameAsRequest
                    : CookieSecurePolicy.Always;
                options.ExpireTimeSpan = TimeSpan.FromHours(8);
                options.SlidingExpiration = true;
                options.LoginPath = "/Login";
                // NAV-UX fix (2026-12-13): trỏ về trang 403 Blazor thật — default /Account/AccessDenied
                // không tồn tại trong app → denied redirect rơi vào 404.
                options.AccessDeniedPath = "/access-denied";
                // Bug 3 fix: Forward to JWT Bearer when Authorization header is present.
                options.ForwardDefaultSelector = context =>
                {
                    if (context.Request.Headers.TryGetValue("Authorization", out var auth)
                        && auth.ToString().StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
                    {
                        return JwtBearerDefaults.AuthenticationScheme;
                    }
                    return null; // Use Cookie (default scheme)
                };
            })
            .AddJwtBearer(JwtBearerDefaults.AuthenticationScheme, options =>
            {
                options.MapInboundClaims = false;
                options.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateIssuerSigningKey = true,
                    IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(shopJwtSecret)),
                    IssuerSigningKeyResolver = (_, _, _, validationParameters) => new[] { validationParameters.IssuerSigningKey },
                    ValidateIssuer = true,
                    ValidIssuer = shopJwtIssuer,
                    ValidateAudience = true,
                    ValidAudience = shopJwtAudience,
                    ValidateLifetime = true,
                    ClockSkew = TimeSpan.Zero,
                    RoleClaimType = ClaimTypes.Role,
                    NameClaimType = "sub"
                };
            })
            .AddOpenIdConnect("OpenIdConnect", options =>
            {
                options.Authority = builder.Configuration["Authentication:Authority"] ?? "https://localhost:5001";
                options.ClientId = builder.Configuration["Authentication:ClientId"] ?? "VanAn.ShopERP";
                options.ClientSecret = builder.Configuration["Authentication:ClientSecret"]
                    ?? (builder.Environment.IsProduction()
                        ? throw new InvalidOperationException("Authentication:ClientSecret configuration is required in Production.")
                        : "your-secret-here");
                options.ResponseType = "code";
                options.Scope.Add("openid");
                options.Scope.Add("profile");
                options.Scope.Add("email");
                options.Scope.Add("roles");
                options.Scope.Add("tenant_id");
                options.SaveTokens = true;
                options.GetClaimsFromUserInfoEndpoint = true;
                options.TokenValidationParameters = new Microsoft.IdentityModel.Tokens.TokenValidationParameters
                {
                    NameClaimType = "name",
                    RoleClaimType = "role"
                };
            });

            _ = builder.Services.AddAuthorizationBuilder()
                .AddPolicy("RequireAuthenticatedUser", policy =>
                    policy.RequireAuthenticatedUser())
                .AddPolicy("RequireTenantAccess", policy =>
                    policy.RequireAuthenticatedUser()
                           .RequireClaim("tenant_id"))
                .AddPolicy("OwnerOnly", policy => policy.RequireRole(UserRole.Owner.ToString(), "SystemAdmin"))
                .AddPolicy("StoreManagement", policy => policy.RequireRole(UserRole.Owner.ToString(), UserRole.StoreKeeper.ToString(), "SystemAdmin"))
                .AddPolicy("GuardOnly", policy => policy.RequireRole(UserRole.Guard.ToString()))
                .AddPolicy("StaffOrAbove", policy => policy.RequireRole(UserRole.Staff.ToString(), UserRole.StoreKeeper.ToString(), UserRole.Owner.ToString(), "SystemAdmin"))
                // KitchenAccess: StaffOrAbove + Masterchef (kitchen-only role).
                // NAV-UX fix (2026-12-13): SystemAdmin KHÔNG vào thẳng /kitchen — phải impersonate tenant trước
                // (impersonate xóa role SystemAdmin + gắn Owner — Issue #103, Impersonate.cshtml.cs).
                .AddPolicy("KitchenAccess", policy => policy.RequireRole(UserRole.Staff.ToString(), UserRole.StoreKeeper.ToString(), UserRole.Owner.ToString(), UserRole.Masterchef.ToString()))
                // 2026-10-09 (user directive — 2 role kế toán): phân quyền theo nhóm chức năng.
                // Kiểm kê: Owner + StoreKeeper + Kế toán trưởng (KHÔNG gồm Kế toán công nợ).
                .AddPolicy("InventoryAccess", policy => policy.RequireRole(UserRole.Owner.ToString(), UserRole.StoreKeeper.ToString(), UserRole.ChiefAccountant.ToString(), "SystemAdmin"))
                // Kế toán (chung): Owner + Kế toán trưởng + Kế toán công nợ.
                .AddPolicy("AccountingAccess", policy => policy.RequireRole(UserRole.Owner.ToString(), UserRole.ChiefAccountant.ToString(), UserRole.DebtAccountant.ToString(), "SystemAdmin"))
                // Kế toán đầy đủ (history/import/đóng kỳ/Sổ HKD/BCTC): KHÔNG gồm Kế toán công nợ.
                .AddPolicy("AccountingFullAccess", policy => policy.RequireRole(UserRole.Owner.ToString(), UserRole.ChiefAccountant.ToString(), "SystemAdmin"))
                // Tài chính: Owner + Kế toán trưởng (+ SystemAdmin).
                .AddPolicy("FinancialAccess", policy => policy.RequireRole(UserRole.Owner.ToString(), UserRole.ChiefAccountant.ToString(), "SystemAdmin"))
                // Wave 5: SystemAdmin — cross-tenant Tenant CRUD (platform-level admin)
                .AddPolicy("SystemAdmin", policy => policy.RequireRole("SystemAdmin"))
                // Member-as-User (2026-12-30): member HTX login ShopERP — chỉ trang /htx/* (xem hộ statement).
                .AddPolicy("HtxMemberOnly", policy => policy.RequireRole(UserRole.HtxMember.ToString()));

            // Platform SystemAdmin: Register login service
            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.IPlatformUserLoginService, VanAn.CoreHub.Services.PlatformUserLoginService>();

            // Wave 7: Rate limiting for login endpoint (5 POST attempts per minute per IP).
            // GET page loads are exempt — only credential attempts count, so tenant switching
            // (logout -> load /Login -> POST) cannot exhaust the quota and 503 the page.
            _ = builder.Services.AddRateLimiter(options =>
            {
                options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
                options.AddPolicy("LoginRateLimit", context =>
                {
                    if (!HttpMethods.IsPost(context.Request.Method))
                        return RateLimitPartition.GetNoLimiter("no-limit");
                    string clientIp = context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
                    return RateLimitPartition.GetFixedWindowLimiter(clientIp, _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = 5,
                        Window = TimeSpan.FromMinutes(1),
                        QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
                        QueueLimit = 0
                    });
                });
                // BREAKFAST COMBO BC2: public combo endpoints (purchase/status/templates) —
                // 60 req/phút per IP. Anonymous surface qua /shoperp/ YARP.
                options.AddPolicy("combo-public", context =>
                {
                    string clientIp = context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
                    return RateLimitPartition.GetFixedWindowLimiter(clientIp, _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = 60,
                        Window = TimeSpan.FromMinutes(1),
                        QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
                        QueueLimit = 0
                    });
                });
            });

            // ✅ FIXED: Add cascading authentication state.
            // AddCascadingAuthenticationState() registers a ROOT cascading value via DI so
            // Task<AuthenticationState> is available to ALL components — including per-page
            // @rendermode InteractiveServer boundaries, which do NOT inherit <CascadingAuthenticationState>
            // wrappers from Routes.razor/MainLayout.razor (those only cover static SSR root).
            // The previous AddScoped<CascadingAuthenticationState>() was wrong: that type is a
            // ComponentBase, not a service, so DI registration did nothing and interactive pages
            // threw "Authorization requires a cascading parameter of type Task<AuthenticationState>".
            _ = builder.Services.AddCascadingAuthenticationState();

            // ✅ FIXED: Register AuthenticationStateProvider to bridge Razor Pages auth to Blazor
            _ = builder.Services.AddScoped<Microsoft.AspNetCore.Components.Authorization.AuthenticationStateProvider, HttpContextAuthenticationStateProvider>();

            // 🛡️ Antiforgery configuration for local HTTP development
            _ = builder.Services.AddAntiforgery(options =>
            {
                // Allow cookies over plain HTTP for local development
                options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
                options.Cookie.SameSite = SameSiteMode.Lax;
            });

            WebApplication app = builder.Build();

            // FR-2: emitted post-Build because static Serilog Log.Logger is silent before host wiring.
            app.Logger.LogInformation("ACCOUNTING TARGET = {AccountingTarget} (ShopERP; business target {BusinessTarget})", accountingTarget, businessTarget);
            if (accountingTargetsSameDatabase)
            {
                app.Logger.LogError("ACCOUNTING TARGET misconfigured: accounting resolves to the business/mono database after T3 cutoff (2026-12-02). Set ACCOUNTING_REMOTE_HOST / ConnectionStrings__AccountingConnection to the dedicated accounting PostgreSQL VM.");
            }

            // Wave 2: Initialize DataProtection provider for EF Core PII encryption
            DataProtectionProviderAccessor.Initialize(app.Services.GetRequiredService<IDataProtectionProvider>());

            // PHONE-HASH: production PHAI set Security__PhoneHashKey — fallback dev deterministic.
            var phoneHashKey = app.Configuration["Security:PhoneHashKey"];
            if (!string.IsNullOrWhiteSpace(phoneHashKey))
                VanAn.CoreHub.Infrastructure.Security.PhoneHashAccessor.Initialize(phoneHashKey);

            // Architect's Directive: Ensure SQLite schema exists and optimized for concurrency
            // TESTING: Skip migration + seeding — WebApplicationFactory sets environment to "Testing"
            // and handles schema via EnsureCreated() on the shared SQLite connection. Running MigrateAsync
            // here would crash because VanAnDbContext and ShopERPDbContext share the same connection
            // (both map AccountCharts → "table already exists"). Seeding also can't run because
            // EnsureCreated() executes AFTER base.CreateHost() (which runs this Program.Main).
            if (!app.Environment.IsEnvironment("Testing"))
            using (IServiceScope scope = app.Services.CreateScope())
            {
                // MIGRATE POSTGRESQL FIRST — Gateway (in-process CoreHub) uses PostgreSQL directly.
                // If SQLite migration crashes, PostgreSQL must already be migrated so Gateway works.
                // FAIL-FAST: migration errors are rethrown (don't swallow — data integrity first).
                // T3: VanAnDbContext migration covers the mono/business database — its model is a
                // superset during transition (still maps the 18 legacy accounting tables), so in
                // mono state this maintains everything exactly as before.
                var vanAnDb = scope.ServiceProvider.GetRequiredService<VanAn.CoreHub.Infrastructure.VanAnDbContext>();
                await vanAnDb.Database.MigrateAsync();
                Console.WriteLine("PostgreSQL (business/mono) database migrated");

                // T3 (Option C): accounting migration ONLY when the split is active (connection
                // strings differ). In mono state the tables already exist in the shared database —
                // running InitialAccounting there would fail on existing tables.
                if (!string.Equals(accountingConnectionString, businessConnectionString, StringComparison.OrdinalIgnoreCase))
                {
                    var accountingDb = scope.ServiceProvider.GetRequiredService<VanAn.CoreHub.Infrastructure.AccountingDbContext>();
                    await accountingDb.Database.MigrateAsync();
                    Console.WriteLine("PostgreSQL accounting database migrated — split active");
                }

                ShopERPDbContext context = scope.ServiceProvider.GetRequiredService<ShopERPDbContext>();
                await context.Database.MigrateAsync();
                Console.WriteLine("SQLite database migrated");

                // PHONE-HASH backfill ca 2 stores — idempotent, rows cu null hash.
                await VanAn.CoreHub.Infrastructure.Security.CustomerPhoneHashBackfill.RunAsync(vanAnDb, app.Logger);
                await VanAn.CoreHub.Infrastructure.Security.CustomerPhoneHashBackfill.RunAsync(context, app.Logger);

                // Optimize SQLite for concurrency
                _ = await context.Database.ExecuteSqlRawAsync("PRAGMA journal_mode=WAL;");
                _ = await context.Database.ExecuteSqlRawAsync("PRAGMA busy_timeout=30000;");
                _ = await context.Database.ExecuteSqlRawAsync("PRAGMA cache_size=10000;");
                _ = await context.Database.ExecuteSqlRawAsync("PRAGMA synchronous=NORMAL;");

                Console.WriteLine("SQLite database optimized for concurrency");

                // Wave 0 [W0-T5]: Seed DemoUsers with BCrypt hashed passwords (work factor 12)
                // Always ensure owner user exists with Owner role (fix for config changes)
                string ownerPassword = builder.Configuration["Seed:OwnerPassword"]
                    ?? (builder.Environment.IsProduction()
                        ? throw new InvalidOperationException("Seed:OwnerPassword configuration is required in Production.")
                        : "VanAn@2026");
                string ownerUsername = builder.Configuration["Seed:OwnerUsername"] ?? "admin@vanan.vn";
                var passwordHash = BCrypt.Net.BCrypt.HashPassword(ownerPassword, 12);

                // Production tenant: 00000000-0000-0000-0000-000000000001 (default)
                // Override via Seed:TenantId env var for multi-tenant setups
                string tenantIdStr = builder.Configuration["Seed:TenantId"] ?? "00000000-0000-0000-0000-000000000001";
                var seedTenantId = new TenantId(Guid.Parse(tenantIdStr));

                var existingOwner = await context.Users.IgnoreQueryFilters()
                    .FirstOrDefaultAsync(u => u.Username == ownerUsername && u.TenantId == seedTenantId);

                if (existingOwner == null)
                {
                    // Seed all users if database is empty
                    if (!await context.Users.IgnoreQueryFilters().AnyAsync())
                    {
                        context.Users.AddRange(
                            new DemoUser(seedTenantId, ownerUsername, passwordHash, "Chủ Quán", UserRole.Owner),
                            new DemoUser(seedTenantId, "kho@vanan.vn", passwordHash, "Thủ Kho", UserRole.StoreKeeper),
                            new DemoUser(seedTenantId, "baove@vanan.vn", passwordHash, "Bảo Vệ", UserRole.Guard),
                            new DemoUser(seedTenantId, "staff@vanan.vn", passwordHash, "Phục Vụ", UserRole.Staff),
                            new DemoUser(seedTenantId, "bep@vanan.vn", passwordHash, "Bếp Trưởng", UserRole.Masterchef)
                        );
                        _ = await context.SaveChangesAsync();
                        Console.WriteLine($"Wave 0: DemoUsers seeded — owner={ownerUsername}, tenant={tenantIdStr}");
                    }
                    else
                    {
                        // Create only owner user if database has other users
                        context.Users.Add(
                            new DemoUser(seedTenantId, ownerUsername, passwordHash, "Chủ Quán", UserRole.Owner)
                        );
                        _ = await context.SaveChangesAsync();
                        Console.WriteLine($"Wave 0: Owner user created — owner={ownerUsername}, tenant={tenantIdStr}");
                    }
                }
                else if (existingOwner.Role != UserRole.Owner)
                {
                    // Fix owner role if incorrect - delete and recreate
                    context.Users.Remove(existingOwner);
                    context.Users.Add(
                        new DemoUser(seedTenantId, ownerUsername, passwordHash, "Chủ Quán", UserRole.Owner)
                    );
                    _ = await context.SaveChangesAsync();
                    Console.WriteLine($"Wave 0: Owner role fixed by recreating user — owner={ownerUsername}, oldRole={existingOwner.Role}");
                }

                // Platform SystemAdmin: Seed PlatformUser (cross-tenant, idempotent)
                // F4: password from configuration with production guard — same pattern as DemoUser seed (L384-387).
                // Hardcoding "VanAn@2026" in production would leave the platform admin password at a known default.
                string sysadminPassword = builder.Configuration["Seed:SysAdminPassword"]
                    ?? (builder.Environment.IsProduction()
                        ? throw new InvalidOperationException("Seed:SysAdminPassword configuration is required in Production.")
                        : "VanAn@2026");
                var platformUserRepo = context.PlatformUsers;
                var existingPlatformAdmin = await platformUserRepo
                    .IgnoreQueryFilters()
                    .FirstOrDefaultAsync(u => u.Username == "sysadmin@vanan.vn");

                if (existingPlatformAdmin == null)
                {
                    var sysadminHash = BCrypt.Net.BCrypt.HashPassword(sysadminPassword, 12);
                    platformUserRepo.Add(new PlatformUser(
                        "sysadmin@vanan.vn",
                        sysadminHash,
                        "System Admin",
                        "sysadmin@vanan.vn"));
                    _ = await context.SaveChangesAsync();
                    Console.WriteLine("Platform SystemAdmin seeded — sysadmin@vanan.vn");
                }

                // Wave 2: Encrypt any pre-existing plaintext PII in dev DB
                if (app.Environment.IsDevelopment())
                {
                    var migrationService = scope.ServiceProvider.GetRequiredService<CoreHub.Services.DataProtection.PiiDataMigrationService>();
                    await migrationService.MigrateAsync();
                }

                // Phase 4: Seed sample Products for KhachLink home page catalog (idempotent — only when empty).
                // Customer-facing home page shows product showcase + recommendations; without seed data
                // the catalog is empty and the page looks broken in dev. Uses the seed tenant id above
                // so products belong to the same tenant as the Owner demo user.
                if (!await context.Products.IgnoreQueryFilters().AnyAsync())
                {
                    // Deterministic GUIDs (lowercase) — match PostgreSQL products exactly.
                    // This prevents GUID case mismatch between SQLite (uppercase) and PG (lowercase)
                    // which caused FK violations and duplicate products on every restart.
                    var seedProducts = new[]
                    {
                        (Id: Guid.Parse("4bda6dc0-a111-48ca-84d8-e8615477814c"), Name: "Cà phê sữa đá", Desc: "Cà phê phin truyền thống, sữa đặc, đá lạnh", Price: 25000m, Cat: "Đồ uống", Cost: 12000m),
                        (Id: Guid.Parse("e817ea26-93d5-42bc-9dc1-8902f02b6e53"), Name: "Cà phê đen đá", Desc: "Cà phê phin truyền thống, đen, đá lạnh", Price: 20000m, Cat: "Đồ uống", Cost: 10000m),
                        (Id: Guid.Parse("55ac278b-4226-49fa-b123-574198759c79"), Name: "Bánh mì thịt nướng", Desc: "Bánh mì nướng than hoa, pate, rau sống, nước sốt", Price: 35000m, Cat: "Đồ ăn", Cost: 18000m),
                        (Id: Guid.Parse("e63cf4c6-71d1-4a0c-9f3e-1e9ac4b31008"), Name: "Phở bò tái", Desc: "Phở bò truyền thống, tái nạc, nước dùng hầm xương", Price: 55000m, Cat: "Đồ ăn", Cost: 30000m),
                        (Id: Guid.Parse("f9ca4bf4-31a0-4631-80d7-86779261908f"), Name: "Trà đào cam sả", Desc: "Trà đen, đào miếng, cam tươi, sả", Price: 40000m, Cat: "Đồ uống", Cost: 18000m),
                        (Id: Guid.Parse("b89bcfc9-343e-4bed-b5b5-56f902f1cd27"), Name: "Cơm gà xối mỡ", Desc: "Cơm sườn, gà xối mỡ hành, đồ chua", Price: 65000m, Cat: "Đồ ăn", Cost: 35000m),
                        (Id: Guid.Parse("05341491-0b92-4ee1-82e8-d7714758bf86"), Name: "Sinh tố bơ", Desc: "Sinh tố bơ tươi, sữa đặc, đá xay", Price: 38000m, Cat: "Đồ uống", Cost: 20000m),
                        (Id: Guid.Parse("5fe7d1c6-1a96-4b33-92fb-8f4baabdfb80"), Name: "Gỏi cuốn tôm", Desc: "Gỏi cuốn tôm tươi, bún, rau sống, nước mắm", Price: 45000m, Cat: "Đồ ăn", Cost: 25000m),
                        (Id: Guid.Parse("2e6f1234-e70f-46b9-aad1-97ef8c854d1e"), Name: "Bánh flan caramel", Desc: "Bánh flan mềm, caramel đậm vị", Price: 28000m, Cat: "Tráng miệng", Cost: 12000m),
                    };
                    foreach (var sp in seedProducts)
                    {
                        var p = new Product(seedTenantId, sp.Name, sp.Desc, sp.Price, sp.Cat, true, null, 0.08m, sp.Cost);
                        typeof(VanAn.Shared.Domain.Common.BaseEntity).GetProperty("Id")!.SetValue(p, sp.Id);
                        typeof(Product).GetProperty("ProductId")!.SetValue(p, new ProductId(sp.Id));
                        context.Products.Add(p);
                    }
                    _ = await context.SaveChangesAsync();
                }

                // NOTE: SINGLE-IDENTITY data alignment is no longer needed here.
                // The migration drops BusinessKey columns. Data alignment for Product.Id
                // was already done by the previous DMD-FK1 fix (before this refactor).
                // New entities created after this refactor have Id = BusinessKey by constructor.

                // Issue #114: Seed default "Sản phẩm dịch vụ" product for ALL tenants.
                // This product has Price=0 (staff enters price inline at order time), VatRate=0.10,
                // and is used for services or newly-arrived products not yet in the catalog.
                // Idempotent: checks by deterministic GUID per tenant before inserting.
                await SeedDefaultServiceProductAsync(context);


                // Seed default dev tenant into Tenants table (HKD Group 1 — quán cafe mẫu)
                // FIX: Tenant entity's TenantId (from BaseEntity) must equal its own Id for the
                // global multi-tenancy query filter to find it. Factory methods don't set TenantId,
                // so we set it via EF Core Entry API after tracking.
                if (!await context.Tenants.IgnoreQueryFilters().AnyAsync(t => t.Id == seedTenantId))
                {
                    var devTenant = VanAn.Shared.Domain.Aggregates.TenantAggregate.Tenant.CreateHouseholdBusiness(
                        seedTenantId, "Vạn An Cafe (HKD Group 1)", VanAn.Shared.Domain.HKDGroup.Group1);
                    context.Tenants.Add(devTenant);
                    // Set TenantId = own Id (multi-tenancy discriminator for self-reference)
                    context.Entry(devTenant).Property("TenantId").CurrentValue = seedTenantId;
                    await context.SaveChangesAsync();
                    Console.WriteLine($"Default tenant seeded into Tenants table — {tenantIdStr}");
                }

                // VAS Wave 1: Seed Enterprise tenant into SQLite (business DB) for feature flag routing.
                // VasFeatureFlagService queries IVanAnDbContext → ShopERPDbContext (SQLite), so the tenant
                // must exist here with Type=Enterprise_SME. Accounting data is seeded separately into PostgreSQL.
                var vasTenantId = new Guid("a5b6c7d8-1234-5678-9abc-def012345678");
                if (!await context.Tenants.IgnoreQueryFilters().AnyAsync(t => t.Id == new TenantId(vasTenantId)))
                {
                    var vasSettings = new VanAn.Shared.Domain.Aggregates.TenantAggregate.TenantSettings("contact@vanan-enterprise.vn", "028-1234-5678", "123 Le Loi, Q.1, TP.HCM", taxCode: "0301234567");
                    var vasTenant = VanAn.Shared.Domain.Aggregates.TenantAggregate.Tenant.CreateCompany(
                        new TenantId(vasTenantId), "Vạn An Trading Co. (DN vừa TT 133)", vasSettings);
                    vasTenant.SetTenantType(VanAn.Shared.Domain.TenantType.Enterprise_SME, VanAn.Shared.Domain.AccountingStandard.TT133_2016);
                    context.Tenants.Add(vasTenant);
                    // Set TenantId = own Id (multi-tenancy discriminator for self-reference)
                    context.Entry(vasTenant).Property("TenantId").CurrentValue = new TenantId(vasTenantId);
                    await context.SaveChangesAsync();
                    Console.WriteLine($"VAS W1: Enterprise tenant seeded into SQLite — {vasTenantId}");
                }

                // KhachLink Full Flow W0: Seed default shop feature settings for default tenant.
                // Defaults: kitchen=ON, loyalty=ON, accounting=ON, QR_table=OFF, voice=OFF, einvoice=OFF.
                if (!await context.ShopFeatureSettings.IgnoreQueryFilters().AnyAsync(s => s.TenantId == seedTenantId))
                {
                    var featureSettings = new CoreHub.Infrastructure.Entities.ShopFeatureSettingsEntity(seedTenantId);
                    context.ShopFeatureSettings.Add(featureSettings);
                    await context.SaveChangesAsync();
                    Console.WriteLine($"KL W0: Shop feature settings seeded for tenant {tenantIdStr}");
                }

                // W3: Seed AccountChart reference data (clear + reseed to ensure chart matches code).
                // Reference data is NOT user-editable — clear+reseed propagates label fixes + account additions/removals.
                // AccountCharts has no FK dependencies, safe to clear before HTTP requests start.
                // PostgreSQL migration already ran above (before SQLite migration).
                CoreHub.Infrastructure.IAccountingDbContext accountingContext = scope.ServiceProvider.GetRequiredService<CoreHub.Infrastructure.IAccountingDbContext>();
                await CoreHub.Infrastructure.Seed.AccountChartSeeder.CleanupAsync(accountingContext);
                int accountChartCount = await CoreHub.Infrastructure.Seed.AccountChartSeeder.SeedAsync(accountingContext);
                Console.WriteLine($"W3: AccountChart reference data seeded — {accountChartCount} accounts across 2 standards (TT 133 + TT 99)");

                // SRS v1.2 W2/B: seed AccountMappingRules regime-scope = parity hardcode.
                // Idempotent (KHÔNG cleanup — rule là admin-editable).
                int accountMapCount = await CoreHub.Infrastructure.Seed.AccountMapSeeder.SeedAsync(accountingContext);
                Console.WriteLine($"W2: AccountMappingRules seeded — {accountMapCount} regime rules");

                // Seed tenants into PostgreSQL (shared with Gateway via VanAnDbContext).
                // Gateway's HKDBookGenerationService queries Tenants table in PostgreSQL — without these rows,
                // GET /api/hkd-books returns 500 "Tenant not found" because tenants only exist in SQLite.
                // T3: tenant rows are BUSINESS data — seed through the concrete business context,
                // not a cast of the accounting context (post-repoint that cast is always null).
                var vanAnDbForSeed = scope.ServiceProvider.GetRequiredService<VanAn.CoreHub.Infrastructure.VanAnDbContext>();
                {
                    // Default HKD tenant — Factory method SetTenantId(id) makes TenantId = own Id
                    // (self-referential for multi-tenancy query filter).
                    bool hkdTenantExists = await vanAnDbForSeed.Tenants
                        .IgnoreQueryFilters()
                        .AnyAsync(t => t.Id == seedTenantId);
                    if (!hkdTenantExists)
                    {
                        var hkdTenant = VanAn.Shared.Domain.Aggregates.TenantAggregate.Tenant.CreateHouseholdBusiness(
                            seedTenantId, "Vạn An Cafe (HKD Group 1)", VanAn.Shared.Domain.HKDGroup.Group1);
                        vanAnDbForSeed.Tenants.Add(hkdTenant);
                        await vanAnDbForSeed.SaveChangesAsync();
                        Console.WriteLine($"PostgreSQL: Default HKD tenant seeded — {seedTenantId}");
                    }

                    // Sync products from SQLite → PostgreSQL (shared with Gateway via VanAnDbContext).
                    // Gateway's PublicOrdersController.CreateCheckoutOrder creates orders in PostgreSQL,
                    // and OrderItems has FK constraint: OrderItems.ProductId → Products.Id (PK).
                    // Without matching products in PostgreSQL, checkout returns 500 (FK violation).
                    //
                    // IMPORTANT: FK maps OrderItems.ProductId → Products.Id (PK), NOT Products.ProductId.
                    // So we must set Products.Id = SQLite's ProductId value, so that when checkout sends
                    // ProductId (catalog ID), it matches Products.Id (PK) in PostgreSQL.
                    // Also override Products.ProductId to match SQLite for consistency.
                    // SINGLE-IDENTITY: ProductId column dropped by migration. No stale cleanup needed
                    // (Id is sole identity). Just seed products from SQLite if missing in PostgreSQL.
                    var sqliteProducts = await context.Products
                        .IgnoreQueryFilters()
                        .Where(p => p.TenantId == seedTenantId)
                        .ToListAsync();
                    int pgProductCount = 0;
                    foreach (var sqliteProd in sqliteProducts)
                    {
                        // SINGLE-IDENTITY: Check by Id (PK) first — most reliable.
                        // Also check by Name + TenantId as fallback (case-insensitive).
                        // Both checks needed: product may exist with same Id but different Name
                        // (data drift), or same Name but different Id (re-seed with new GUID).
                        bool pgProdExists = await vanAnDbForSeed.Products
                            .IgnoreQueryFilters()
                            .AnyAsync(p => p.Id == sqliteProd.Id
                                || (p.TenantId == sqliteProd.TenantId && p.Name == sqliteProd.Name));
                        if (!pgProdExists)
                        {
                            var pgProd = new Product(
                                sqliteProd.TenantId, sqliteProd.Name, sqliteProd.Description,
                                sqliteProd.Price, sqliteProd.Category, sqliteProd.IsActive,
                                sqliteProd.ImageUrl, sqliteProd.VatRate, sqliteProd.CostPrice);
                            // SINGLE-IDENTITY: Override Id (PK) = SQLite's Id, so FK_OrderItems_Products_ProductId
                            // (which references Products.Id) matches the ProductId sent by checkout.
                            // ProductId VO is synced to Id in constructor (Id = ProductId.Value).
                            typeof(VanAn.Shared.Domain.Common.BaseEntity).GetProperty("Id")!
                                .SetValue(pgProd, sqliteProd.Id);
                            typeof(Product).GetProperty("ProductId")!.SetValue(pgProd, new ProductId(sqliteProd.Id));
                            vanAnDbForSeed.Products.Add(pgProd);
                            pgProductCount++;
                        }
                    }
                    if (pgProductCount > 0)
                    {
                        await vanAnDbForSeed.SaveChangesAsync();
                        Console.WriteLine($"PostgreSQL: Products synced from SQLite — {pgProductCount} items for tenant {seedTenantId}");
                    }

                    // VAS Wave 1: Seed Enterprise tenant + sample data for VAS report testing (idempotent)
                    var vasSeedResult = await CoreHub.Infrastructure.Seed.VasSampleDataSeeder.SeedAsync(vanAnDbForSeed, accountingContext);
                    if (vasSeedResult.Skipped)
                        Console.WriteLine("VAS W1: Enterprise tenant already seeded, skipping");
                    else
                        Console.WriteLine($"VAS W1: Seed complete — {vasSeedResult.JournalEntries} journals, {vasSeedResult.AccountingEntries} accounting entries");
                }
            }

            // Configure the HTTP request pipeline.
            if (!app.Environment.IsDevelopment())
            {
                _ = app.UseExceptionHandler("/Error");
                _ = app.UseHsts();
            }

            // W7-T5 (2026-07-05): Security headers middleware — defense in depth
            app.Use(async (context, next) =>
            {
                context.Response.Headers["X-Content-Type-Options"] = "nosniff";
                context.Response.Headers["X-Frame-Options"] = "DENY";
                context.Response.Headers["X-XSS-Protection"] = "1; mode=block";
                context.Response.Headers["Referrer-Policy"] = "strict-origin-when-cross-origin";
                context.Response.Headers["X-Permitted-Cross-Domain-Policies"] = "none";
                await next();
            });

            // Forwarded headers for nginx reverse proxy (Docker networking)
            _ = app.UseForwardedHeaders(new ForwardedHeadersOptions
            {
                ForwardedHeaders = ForwardedHeaders.XForwardedFor |
                                   ForwardedHeaders.XForwardedProto |
                                   ForwardedHeaders.XForwardedHost,
                // Clear loopback restrictions for Docker networking
                KnownProxies = { },
                KnownNetworks = { }
            });

            // Wave 7: Enable HTTPS redirection only in Production
            if (!app.Environment.IsDevelopment())
            {
                _ = app.UseHttpsRedirection();
            }

            // MIDDLEWARE ORDER COMPLIANCE - RULE #2: StaticFiles -> Routing -> Auth -> Antiforgery -> MapRazorPages
            // OCR Hub S3: Serve .onnx files (application/octet-stream) — needed for PaddleOCR WASM
            var ocrContentTypeProvider = new FileExtensionContentTypeProvider();
            ocrContentTypeProvider.Mappings[".onnx"] = "application/octet-stream";
            ocrContentTypeProvider.Mappings[".wasm"] = "application/wasm";
            // BR-9 (2026-12-10): bookmarklet installer scripts — .bat/.ps1 không có trong
            // default MIME map → UseStaticFiles 404 ("Failed - No file").
            ocrContentTypeProvider.Mappings[".bat"] = "application/octet-stream";
            ocrContentTypeProvider.Mappings[".ps1"] = "application/octet-stream";
            _ = app.UseStaticFiles(new StaticFileOptions
            {
                ContentTypeProvider = ocrContentTypeProvider
            }); // MUST be first to serve wwwroot files
            _ = app.UseRouting();
            _ = app.UseRateLimiter();
            _ = app.UseAuthentication();
            _ = app.UseAuthorization();

            // Member-as-User (2026-12-30): forced password change gate — claim must_change_pw
            // (set ở SignInUserAsync khi user.MustChangePassword) → mọi page load đều bị chặn
            // về /account/change-password cho đến khi đổi xong + đăng nhập lại.
            // Exempt: trang đổi mật khẩu, logout, Blazor circuit, static assets, health, dev-login.
            _ = app.Use(async (context, next) =>
            {
                if (context.User.HasClaim("must_change_pw", "true"))
                {
                    var path = context.Request.Path.Value ?? string.Empty;
                    var allowed =
                        path.StartsWith("/account/change-password", StringComparison.OrdinalIgnoreCase) ||
                        path.StartsWith("/Logout", StringComparison.OrdinalIgnoreCase) ||
                        path.StartsWith("/_blazor", StringComparison.OrdinalIgnoreCase) ||
                        path.StartsWith("/_framework", StringComparison.OrdinalIgnoreCase) ||
                        path.StartsWith("/_content", StringComparison.OrdinalIgnoreCase) ||
                        path.StartsWith("/css", StringComparison.OrdinalIgnoreCase) ||
                        path.StartsWith("/js", StringComparison.OrdinalIgnoreCase) ||
                        path.StartsWith("/img", StringComparison.OrdinalIgnoreCase) ||
                        path.StartsWith("/lib", StringComparison.OrdinalIgnoreCase) ||
                        path.StartsWith("/health", StringComparison.OrdinalIgnoreCase) ||
                        path.StartsWith("/dev/", StringComparison.OrdinalIgnoreCase) ||
                        path.EndsWith(".ico", StringComparison.OrdinalIgnoreCase) ||
                        path.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ||
                        path.EndsWith(".svg", StringComparison.OrdinalIgnoreCase) ||
                        path.EndsWith(".css", StringComparison.OrdinalIgnoreCase) ||
                        path.EndsWith(".js", StringComparison.OrdinalIgnoreCase) ||
                        path.EndsWith(".map", StringComparison.OrdinalIgnoreCase) ||
                        path.EndsWith(".woff", StringComparison.OrdinalIgnoreCase) ||
                        path.EndsWith(".woff2", StringComparison.OrdinalIgnoreCase);
                    if (!allowed && context.Request.Method == HttpMethods.Get)
                    {
                        context.Response.Redirect("/account/change-password?required=1");
                        return;
                    }
                }
                await next();
            });

            // Protected static files — SystemAdmin-only user guides (/guides/*)
            // Runs AFTER auth so ctx.Context.User is populated.
            // 403 for non-SystemAdmin users; file body suppressed by status code.
            var guidesPath = Path.Combine(app.Environment.WebRootPath ?? app.Environment.ContentRootPath, "guides");
            if (Directory.Exists(guidesPath))
            {
                _ = app.UseStaticFiles(new StaticFileOptions
                {
                    FileProvider = new PhysicalFileProvider(guidesPath),
                    RequestPath = "/guides",
                    OnPrepareResponse = ctx =>
                    {
                        if (!ctx.Context.User.IsInRole("SystemAdmin"))
                        {
                            ctx.Context.Response.StatusCode = StatusCodes.Status403Forbidden;
                            ctx.Context.Response.Headers["Content-Type"] = "text/html; charset=utf-8";
                        }
                    }
                });
            }

            _ = app.UseAntiforgery();

            // PROPER RAZOR PAGES ROUTING - ANTI-CHEATING RULE #2
            _ = app.MapControllers(); // If you have API controllers in ShopERP

            // A: Map OrderHub for SignalR real-time order notifications.
            // OrderSyncSubscriber broadcasts "OrderCreated" after syncing order from Gateway NATS → SQLite.
            // Blazor components (Orders/Index.razor, Orders/Detail.razor) listen on /orderHub.
            _ = app.MapHub<OrderHub>("/orderHub");

            // T-20: Dev-only login endpoint for Playwright E2E tests.
            // W5 hardening: Wrapped in #if DEBUG so the route is compiled out of Release builds.
            // The DevLoginController class itself is also #if DEBUG-guarded (see Controllers/DevLoginController.cs).
            // VanAn.Architecture.Tests enforces this via DevLoginControllerReleaseBuildGuardTests.
            // NOTE: GET /dev/login is handled by DevLoginController.LoginInfo() — do NOT register
            // a duplicate minimal API MapGet here (causes AmbiguousMatchException on GET).
#if DEBUG
            if (app.Environment.IsDevelopment())
            {
                app.Logger.LogInformation("DevLoginController registered at /dev/login (Development only)");
            }
#endif
            _ = app.MapHealthChecks("/health");
            _ = app.MapHealthChecks("/health/detail", new HealthCheckOptions
            {
                ResponseWriter = async (context, report) =>
                {
                    context.Response.ContentType = "application/json";
                    var result = new
                    {
                        status = report.Status.ToString(),
                        totalDuration = report.TotalDuration.TotalMilliseconds,
                        entries = report.Entries.ToDictionary(e => e.Key, e => new
                        {
                            status = e.Value.Status.ToString(),
                            duration = e.Value.Duration.TotalMilliseconds,
                            exception = e.Value.Exception?.Message
                        })
                    };
                    await context.Response.WriteAsJsonAsync(result);
                }
            }).RequireAuthorization("OwnerOnly");

            _ = app.MapRazorPages(); // Login.cshtml, Logout.cshtml, Guard/Scan.cshtml

            // LIVESTREAM encoder onboarding: GET /l/larix — trang "mở app / cài app" 1-chạm.
            // Grove QR trên LiveControl encode "{base}/l/larix#larix://..." — điện thoại quét →
            // trang này tự deep-link larix:// (nạp config đọc từ location.hash) nếu đã cài app,
            // không thì UA-sniff đi đúng store. Secret nằm trong hash nên KHÔNG gửi lên server
            // (fragment không đi trong HTTP request) → không lộ trong access log.
            _ = app.MapGet("/l/larix", () => Results.Content("""
                <!doctype html>
                <html lang="vi">
                <head>
                <meta charset="utf-8">
                <meta name="viewport" content="width=device-width, initial-scale=1">
                <title>Larix Broadcaster — VanAn Live</title>
                <style>
                body{font-family:system-ui,sans-serif;max-width:30rem;margin:2rem auto;padding:0 1rem;color:#222}
                a{color:#0b5ed7}
                .muted{color:#666;font-size:.9rem}
                </style>
                </head>
                <body>
                <h2>📱 Larix Broadcaster</h2>
                <p id="msg">Đang mở ứng dụng…</p>
                <p class="muted">Nếu chưa cài Larix, điện thoại sẽ tự mở trang cài đặt.
                Cài xong quay lại trang này — cấu hình phát sóng sẽ tự nạp vào app.</p>
                <p class="muted">Cài thủ công:
                <a href="https://play.google.com/store/apps/details?id=com.wmspanel.larix_broadcaster">Google Play (Android)</a> ·
                <a href="https://apps.apple.com/app/id1042474385">App Store (iPhone)</a></p>
                <script src="/js/live-encoder.js"></script>
                <script>
                (function () {
                    var hash = location.hash.length > 1 ? location.hash.slice(1) : '';
                    var enc = window.vananLiveEncoder;
                    var ua = navigator.userAgent || '';
                    var store = /android/i.test(ua)
                        ? 'https://play.google.com/store/apps/details?id=com.wmspanel.larix_broadcaster'
                        : (/iPad|iPhone|iPod/.test(ua) ? 'https://apps.apple.com/app/id1042474385' : null);
                    if (/^larix:/i.test(hash)) {
                        if (enc) enc.openOrInstall(hash);
                        else location.href = hash;
                        document.getElementById('msg').textContent =
                            'Đang mở Larix và nạp cấu hình phát sóng…';
                    } else {
                        // QR trần không kèm config → chỉ điều hướng cài app theo UA.
                        if (store) location.replace(store);
                        else document.getElementById('msg').textContent =
                            'Mở trang này trên điện thoại để cài Larix.';
                    }
                })();
                </script>
                </body>
                </html>
                """, "text/html; charset=utf-8")).AllowAnonymous();

            // LIVESTREAM encoder backup path: GET /l/rtmp — cầu nối cho app KHÔNG phải
            // Larix (Prism/IRL Pro/OBS — không đọc được grove link). QR thứ 2 trong mục
            // "Thiết lập thủ công" encode "{base}/l/rtmp#{rtmpUrl}" — điện thoại phát quét
            // → trang này cho nút Copy RTMP URL (đưa secret qua clipboard thay vì gõ tay)
            // + link cài app free đúng hệ điều hành. Secret trong fragment → không lộ log.
            _ = app.MapGet("/l/rtmp", () => Results.Content("""
                <!doctype html>
                <html lang="vi">
                <head>
                <meta charset="utf-8">
                <meta name="viewport" content="width=device-width, initial-scale=1">
                <title>Phát sóng bằng app khác — VanAn Live</title>
                <style>
                body{font-family:system-ui,sans-serif;max-width:30rem;margin:2rem auto;padding:0 1rem;color:#222}
                .btn{display:block;width:100%;padding:14px;border:none;border-radius:10px;font-size:1rem;
                     font-weight:700;cursor:pointer;background:#dc2626;color:#fff;margin:12px 0}
                .btn.ok{background:#16a34a}
                code{display:block;background:#f1f5f9;border:1px solid #e2e8f0;border-radius:8px;
                     padding:10px;word-break:break-all;font-size:.8rem;margin:8px 0}
                .muted{color:#666;font-size:.9rem}
                a{color:#0b5ed7}
                ol{padding-left:1.2rem}
                li{margin:.4rem 0}
                </style>
                </head>
                <body>
                <h2>📡 Phát bằng app khác (miễn phí, không giới hạn giờ)</h2>
                <ol>
                    <li><b>Sao chép đường dẫn phát</b> (nút đỏ dưới — đã gồm mã kết nối)</li>
                    <li>Cài app phát — chọn 1 trong 2 app miễn phí bên dưới</li>
                    <li>Trong app: chọn <b>Custom RTMP / RTMP Server</b> → <b>dán</b> đường dẫn → phát</li>
                </ol>
                <button id="copyBtn" class="btn" onclick="copyUrl()">📋 Sao chép đường dẫn phát</button>
                <code id="urlBox">…</code>
                <p class="muted">⚠️ Không gửi link này cho ai — ai có link đều phát được vào buổi live của bạn.</p>
                <p class="muted"><b>App miễn phí đề xuất:</b><br>
                • <b>Prism Live Studio</b> —
                <a href="https://play.google.com/store/apps/details?id=com.prism.live">Android</a> ·
                <a href="https://apps.apple.com/app/id1319056339">iPhone</a><br>
                • <b>IRL Pro</b> (SRT — chống rớt mạng tốt hơn) —
                <a href="https://play.google.com/store/apps/details?id=app.irlpro.android">Android</a> ·
                <a href="https://irlpro.app">iPhone</a></p>
                <script>
                var url = location.hash.length > 1 ? location.hash.slice(1) : '';
                var box = document.getElementById('urlBox');
                var btn = document.getElementById('copyBtn');
                if (/^rtmps?:\/\//i.test(url)) { box.textContent = url; }
                else {
                    box.textContent = 'Link thiếu cấu hình — quét lại mã QR trên trang /live của ShopERP.';
                    btn.disabled = true; btn.style.opacity = .5;
                }
                function copyUrl() {
                    navigator.clipboard.writeText(url).then(function () {
                        btn.textContent = '✅ Đã sao chép — mở app và dán vào ô Server/RTMP URL';
                        btn.className = 'btn ok';
                    }, function () {
                        // Clipboard bị chặn (HTTP/thiếu quyền) → hiện link để copy tay.
                        btn.textContent = 'Nhấn giữ ô link bên dưới để sao chép';
                        box.style.userSelect = 'all';
                    });
                }
                </script>
                </body>
                </html>
                """, "text/html; charset=utf-8")).AllowAnonymous();

            _ = app.MapRazorComponents<Components.App>()
                .AddInteractiveServerRenderMode();
            // Blazor is the main app — unmatched routes fall through to Blazor App.razor
            // (which renders NotFound or redirects to /sitemap via Home.razor)

            string urls = builder.Configuration["ASPNETCORE_URLS"] ?? "http://0.0.0.0:5003";
            await app.RunAsync(urls);
        }

        /// <summary>
        /// <summary>
        /// Issue #114: Seed default "Sản phẩm dịch vụ" product for ALL tenants.
        /// This product has Price=0 (staff enters price inline at order time), VatRate=0.10,
        /// Category="Dịch vụ", and is used for services or newly-arrived products not yet in catalog.
        /// Idempotent: checks by deterministic GUID per tenant before inserting.
        /// The product GUID is derived from tenant GUID + a fixed namespace to ensure uniqueness per tenant.
        /// </summary>
        private static async Task SeedDefaultServiceProductAsync(ShopERPDbContext context)
        {
            try
            {
                // Get all tenants (IgnoreQueryFilters for cross-tenant)
                var tenants = await context.Tenants
                    .IgnoreQueryFilters()
                    .Where(t => !t.IsDeleted)
                    .Select(t => new { t.Id, TenantId = t.TenantId })
                    .ToListAsync();

                // Fixed namespace GUID for deterministic product ID generation (per tenant)
                // Using a fixed namespace ensures the same tenant always gets the same product GUID.
                Guid namespaceGuid = Guid.Parse("a4f5e2c1-7b3d-4e9f-b8a2-1c6d5e7f9a0b");

                int seeded = 0;
                int updated = 0;
                foreach (var tenant in tenants)
                {
                    // Generate deterministic product GUID from tenant ID + namespace
                    // Format: first 16 bytes = tenant GUID, last 16 bytes = namespace GUID → XOR → new GUID
                    // Simpler: use tenant GUID with a fixed suffix to ensure uniqueness
                    Guid productId = GenerateDefaultServiceProductId(tenant.Id);

                    // Check if product already exists for this tenant
                    bool exists = await context.Products
                        .IgnoreQueryFilters()
                        .AnyAsync(p => p.Id == productId);

                    if (exists)
                    {
                        // #114 r1 fix: Existing service product may have been seeded before IsPosOnly flag
                        // was added. Update IsPosOnly=true so POS shows inline price/name/VAT inputs.
                        var existingProduct = await context.Products
                            .IgnoreQueryFilters()
                            .FirstOrDefaultAsync(p => p.Id == productId);
                        if (existingProduct != null && !existingProduct.IsPosOnly)
                        {
                            existingProduct.Update(
                                existingProduct.Name, existingProduct.Description, existingProduct.Price,
                                existingProduct.Category, existingProduct.IsActive, existingProduct.ImageUrl,
                                existingProduct.VatRate, isPosOnly: true);
                            updated++;
                        }
                        continue;
                    }

                    var tenantIdValue = tenant.TenantId ?? new TenantId(tenant.Id);
                    var product = new Product(
                        tenantIdValue,
                        name: "Sản phẩm dịch vụ",
                        description: "Sản phẩm mặc định cho dịch vụ hoặc sản phẩm mới chưa kịp đưa vào danh mục. Nhập giá + VAT khi lên đơn.",
                        price: 0m,
                        category: "Dịch vụ",
                        isActive: true,
                        imageUrl: null,
                        vatRate: 0.10m,
                        costPrice: 0m,
                        isPosOnly: true);  // #114: POS-only — hidden from catalog/KhachLink

                    // Set deterministic Id (Single-Identity Pattern: Id = ProductId)
                    typeof(VanAn.Shared.Domain.Common.BaseEntity).GetProperty("Id")!.SetValue(product, productId);
                    typeof(Product).GetProperty("ProductId")!.SetValue(product, new ProductId(productId));

                    context.Products.Add(product);
                    seeded++;
                }

                if (seeded > 0 || updated > 0)
                {
                    _ = await context.SaveChangesAsync();
                    Console.WriteLine($"Issue #114: Seeded {seeded} new + updated {updated} existing 'Sản phẩm dịch vụ' product(s) for {tenants.Count} tenant(s)");
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Issue #114: Failed to seed default service product — {ex.Message}");
                // Non-fatal: don't crash startup if product seeding fails
            }
        }

        /// <summary>
        /// Generate a deterministic GUID for the default service product based on tenant ID.
        /// Uses a fixed suffix to ensure uniqueness per tenant while being reproducible across restarts.
        /// </summary>
        private static Guid GenerateDefaultServiceProductId(Guid tenantId)
        {
            // Take tenant GUID bytes and XOR with a fixed mask to produce a unique, deterministic product GUID
            byte[] tenantBytes = tenantId.ToByteArray();
            byte[] maskBytes = Guid.Parse("a4f5e2c1-7b3d-4e9f-b8a2-1c6d5e7f9a0b").ToByteArray();
            byte[] resultBytes = new byte[16];
            for (int i = 0; i < 16; i++)
            {
                resultBytes[i] = (byte)(tenantBytes[i] ^ maskBytes[i]);
            }
            return new Guid(resultBytes);
        }

        /// <summary>
        /// SaaS W1: Validate Production configuration — fail fast if env var references remain
        /// unresolved or required secrets are missing. Prevents accidental deployment with placeholder config.
        /// SaaS W3 fix: appsettings.Production.json now uses ${VAR} env var references (not __REPLACE_* sentinels).
        /// .NET ConfigurationBinder does NOT auto-resolve ${VAR} — env vars must be set with __-separated keys
        /// (e.g. Jwt__Secret, Brevo__ApiKey). This validator catches both unresolved ${VAR} placeholders
        /// and missing env vars.
        /// </summary>
        private static void ValidateProductionConfig(ConfigurationManager configuration)
        {
            var failures = new List<string>();

            // Check for unresolved ${VAR} references or __REPLACE_* sentinels — both signal
            // that the env var was not set. .NET config uses __-separated env var keys (e.g. Jwt__Secret).
            string[] sentinelKeys =
            [
                "Jwt:Secret",
                "DataProtection:KeyDirectory",
                "Brevo:ApiKey",
                "Brevo:SenderEmail",
                "Esms:ApiKey",
                "Esms:SecretKey",
                "Esms:BrandName",
                "ConnectionStrings:Redis"
            ];

            foreach (var key in sentinelKeys)
            {
                string? value = configuration[key];
                if (string.IsNullOrWhiteSpace(value)
                    || value.Contains("__REPLACE_", StringComparison.Ordinal)
                    || (value.StartsWith("${", StringComparison.Ordinal) && value.EndsWith("}", StringComparison.Ordinal)))
                {
                    failures.Add($"Config '{key}' is missing or unresolved. Set via env var (e.g. {key.Replace(":", "__", StringComparison.Ordinal)}).");
                }
            }

            // JWT secret length check
            string? jwtSecret = configuration["Jwt:Secret"];
            if (!string.IsNullOrWhiteSpace(jwtSecret)
                && !jwtSecret.Contains("__REPLACE_", StringComparison.Ordinal)
                && !(jwtSecret.StartsWith("${", StringComparison.Ordinal) && jwtSecret.EndsWith("}", StringComparison.Ordinal))
                && jwtSecret.Length < 32)
            {
                failures.Add("Jwt:Secret must be at least 32 characters for HS256 security.");
            }

            if (failures.Count > 0)
            {
                throw new InvalidOperationException(
                    "Production configuration validation failed:\n" + string.Join("\n", failures.Select(f => $"  - {f}")));
            }
        }
    }
}
