using Microsoft.AspNetCore.Authentication;

using Microsoft.AspNetCore.Authentication.Cookies;

using Microsoft.AspNetCore.Authentication.JwtBearer;

using Microsoft.AspNetCore.DataProtection;

using Microsoft.AspNetCore.HttpOverrides;

using System.Security.Claims;

using Microsoft.EntityFrameworkCore;

using Microsoft.IdentityModel.Tokens;

using System.ComponentModel.DataAnnotations.Schema;

using System.Text;

using System.Threading.RateLimiting;

using VanAn.Shared.Services;

using VanAn.Shared.Domain.Common;

using VanAn.Shared.Domain;

using VanAn.CoreHub.Services;

using VanAn.CoreHub.Services.BusinessRegistration;

using VanAn.CoreHub.Domain.Repositories;

using VanAn.CoreHub.Repositories;

using VanAn.CoreHub.Infrastructure.Repositories;

using VanAn.Gateway.Middleware;

using VanAn.Gateway.Hubs;

using VanAn.Gateway.Services;

using VanAn.CoreHub.Infrastructure;

using VanAn.CoreHub.Infrastructure.Messaging;

using Serilog;

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("VanAn.Tests")]

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("VanAn.Core.Tests")]



namespace VanAn.Gateway

{

    public partial class Program

    {

        public static async Task Main(string[] args)

        {

            // Npgsql 7+: Enable legacy timestamp behavior so DateTime with Kind=Unspecified works

            // with PostgreSQL 'timestamp with time zone' columns (same switch as ShopERP).

            AppContext.SetSwitch("Npgsql.EnableLegacyTimestampBehavior", true);



            // Wave 4: Clear the default inbound claim type map so JWT short-form claims ("role", "sub")

            // are NOT silently remapped to long Microsoft schema URLs at runtime.

            // This ensures RoleClaimType = "role" matches exactly what arrives in the JWT payload.

            System.IdentityModel.Tokens.Jwt.JwtSecurityTokenHandler.DefaultInboundClaimTypeMap.Clear();



            WebApplicationBuilder builder = WebApplication.CreateBuilder(args);



            // Architect: Dynamic file logging configuration

            _ = builder.Host.UseSerilog((context, config) =>

            {

                _ = config.WriteTo.Console();



                // Architect: Only enable Disk I/O logging if explicitly turned on in appsettings

                if (context.Configuration.GetValue<bool>("LoggingConfig:EnableFileLogging"))

                {

                    string? appName = System.Reflection.Assembly.GetExecutingAssembly().GetName().Name;

                    _ = config.WriteTo.File(

                        path: Path.Combine(AppContext.BaseDirectory, "Logs", $"{appName}-.txt"),

                        rollingInterval: RollingInterval.Day,

                        retainedFileCountLimit: 2

                    );

                }

            });



            // Add services to the container.

            // SaaS W1: Validate Production config — fail fast if __REPLACE_* sentinels remain

            if (builder.Environment.IsProduction())

            {

                ValidateProductionConfig(builder.Configuration);

            }



            _ = builder.Services.AddControllers()

                .AddJsonOptions(options =>

                {

                    options.JsonSerializerOptions.ReferenceHandler = System.Text.Json.Serialization.ReferenceHandler.IgnoreCycles;

                    // Fix #87: Serialize enums as strings (CommerceMode, OrderStatus, etc.)

                    // ShopERP clients expect string values, not int.

                    options.JsonSerializerOptions.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter());

                });

            // 2026-09-21 FIX (admin panel 500): Persistent Data Protection key ring.

            // The Gateway previously ran with the lazy EphemeralDataProtectionProvider fallback in

            // DataProtectionProviderAccessor.CreateProtector() → a NEW key every container restart →

            // Customer.PhoneNumber/Email ciphertext (EncryptedStringConverter, Wave 2 PII) written by a

            // previous instance could not be decrypted → CryptographicException "The payload was invalid"

            // → HTTP 500 on community-admin eligible (includeIneligible) + activate-role.

            // Persist keys to a mounted volume (DataProtection:KeyDirectory, default /app/keys) so the

            // ring is stable across restarts. ApplicationName mirrors ShopERP ("VanAnShopERP") so the

            // purpose strings are consistent if the key rings are ever shared.

            string dataProtectionKeyDir = builder.Configuration.GetSection("DataProtection")["KeyDirectory"]

                ?? Path.Combine(AppContext.BaseDirectory, "keys");

            _ = Directory.CreateDirectory(dataProtectionKeyDir);

            _ = builder.Services.AddDataProtection()

                .PersistKeysToFileSystem(new DirectoryInfo(dataProtectionKeyDir))

                .SetApplicationName(builder.Configuration.GetSection("DataProtection")["ApplicationName"] ?? "VanAnShopERP");



            // Phase 2 Scaling: SignalR with Redis backplane — enables horizontal scaling of Gateway.

            // Without backplane, multiple Gateway instances can't broadcast SignalR messages to clients

            // connected to other instances. Redis backplane syncs messages across all instances.

            var signalRBuilder = builder.Services.AddSignalR();

            var gatewayRedisConnection = builder.Configuration.GetConnectionString("Redis");

            if (!string.IsNullOrWhiteSpace(gatewayRedisConnection))

            {

                signalRBuilder.AddStackExchangeRedis(gatewayRedisConnection, options =>

                {

                    options.Configuration.ChannelPrefix = StackExchange.Redis.RedisChannel.Literal("VanAn-SignalR");

                });

                Log.Information("SignalR Redis backplane configured: {RedisConnection}", gatewayRedisConnection);

            }

            else

            {

                Log.Information("SignalR Redis backplane NOT configured (ConnectionStrings:Redis empty) — single-instance mode");

            }



            // Phase 1 Scaling: Response caching — enables [ResponseCache] attributes on controllers.

            // Reduces PG load for catalog/recommended endpoints (cache 5 min at CDN/browser).

            _ = builder.Services.AddResponseCaching();



            // Phase 1 Scaling: Rate limiting — classify by endpoint type to prevent abuse.

            // checkout: 10 req/min/IP (write — DB write + outbox + NATS publish)

            // catalog: 60 req/min/IP (read — cached query, cheap)

            // auth: 5 req/min/IP (BCrypt — brute-force protection)

            // Default: 120 req/min/IP (general API)

            _ = builder.Services.AddRateLimiter(options =>

            {

                options.AddPolicy("checkout", context =>

                {

                    string clientIp = context.Connection.RemoteIpAddress?.ToString() ?? "unknown";

                    return RateLimitPartition.GetFixedWindowLimiter(clientIp, _ => new FixedWindowRateLimiterOptions

                    {

                        PermitLimit = 10,

                        Window = TimeSpan.FromMinutes(1),

                        QueueProcessingOrder = QueueProcessingOrder.OldestFirst,

                        QueueLimit = 0

                    });

                });



                options.AddPolicy("catalog", context =>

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

                // Booking P4.1 (SRS §25 — public endpoints MUST be rate-limited).

                // 120 req/min/IP: cho phép status polling 5s (~12/min) + tải trang + retry mà không chặn khách.

                options.AddPolicy("booking-public", context =>

                {

                    string clientIp = context.Connection.RemoteIpAddress?.ToString() ?? "unknown";

                    return RateLimitPartition.GetFixedWindowLimiter(clientIp, _ => new FixedWindowRateLimiterOptions

                    {

                        PermitLimit = 120,

                        Window = TimeSpan.FromMinutes(1),

                        QueueProcessingOrder = QueueProcessingOrder.OldestFirst,

                        QueueLimit = 0

                    });

                });



                // Phí nền tảng P4: public store.visit ingest — 60 req/min/IP (task_p4).

                options.AddPolicy("public-metering", context =>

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



                // Task AI-P4 (SRS v1.1 §6.1): tenant-ai public chat surface — 60 req/min/IP.
                // Session-level cap (20 msg/session/giờ, PO-3) is enforced inside the controller.
                options.AddPolicy("tenant-ai-public", context =>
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



                // W2-1 Entry Points Retention (2026-11-14): public cooperative directory —
                // anonymous + cacheable, 60 req/min/IP (same tier as tenant-ai-public).
                options.AddPolicy("cooperatives-public", context =>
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

                // Interaction Ecosystem I2 / T-I5 (2026-11-29): realtime public surface —
                // RealtimeController had NO rate limit at all. 60 req/min per IDENTITY,
                // not per-IP: staff traffic is proxied through the ShopERP VPS (one shared
                // IP for every shop) so an IP partition would 429 all staff collectively.
                // Partition key: device-id → customer-token → bearer → IP fallback.
                options.AddPolicy("realtime-public", context =>
                {
                    var req = context.Request;
                    string key =
                        req.Headers.TryGetValue("X-Customer-Device-Id", out var dev) && !string.IsNullOrWhiteSpace(dev) ? $"d:{dev}"
                        : req.Headers.TryGetValue("X-Customer-Token", out var tok) && !string.IsNullOrWhiteSpace(tok) ? $"c:{tok.ToString()[..Math.Min(16, tok.ToString().Length)]}"
                        : req.Headers.TryGetValue("Authorization", out var auth) && !string.IsNullOrWhiteSpace(auth) ? $"a:{auth.ToString()[..Math.Min(24, auth.ToString().Length)]}"
                        : context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
                    return RateLimitPartition.GetFixedWindowLimiter(key, _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = 60,
                        Window = TimeSpan.FromMinutes(1),
                        QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
                        QueueLimit = 0
                    });
                });

                // Interaction Ecosystem I3 / T-I7 (2026-11-29): concierge — every call may
                // cost an LLM call, so the cap is tighter than realtime-public (20/min).
                // Same identity partition (device-id → token → bearer → IP): anonymous
                // concierge users share storefront IPs, per-IP would 429 whole cafés.
                options.AddPolicy("concierge-public", context =>
                {
                    var req = context.Request;
                    string key =
                        req.Headers.TryGetValue("X-Customer-Device-Id", out var dev) && !string.IsNullOrWhiteSpace(dev) ? $"d:{dev}"
                        : req.Headers.TryGetValue("X-Customer-Token", out var tok) && !string.IsNullOrWhiteSpace(tok) ? $"c:{tok.ToString()[..Math.Min(16, tok.ToString().Length)]}"
                        : req.Headers.TryGetValue("Authorization", out var auth) && !string.IsNullOrWhiteSpace(auth) ? $"a:{auth.ToString()[..Math.Min(24, auth.ToString().Length)]}"
                        : context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
                    return RateLimitPartition.GetFixedWindowLimiter(key, _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = 20,
                        Window = TimeSpan.FromMinutes(1),
                        QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
                        QueueLimit = 0
                    });
                });

                options.AddPolicy("auth", context =>

                {

                    string clientIp = context.Connection.RemoteIpAddress?.ToString() ?? "unknown";

                    return RateLimitPartition.GetFixedWindowLimiter(clientIp, _ => new FixedWindowRateLimiterOptions

                    {

                        PermitLimit = 5,

                        Window = TimeSpan.FromMinutes(1),

                        QueueProcessingOrder = QueueProcessingOrder.OldestFirst,

                        QueueLimit = 0

                    });

                });

            });



            // Crawl-to-Onboard (2026-08-25, M5): Rate limit for claim submit endpoint.

            // 3 requests per IP per day — prevents abuse of owner claim form.

            // Applied via [EnableRateLimiting("claim-submit")] on POST /api/v1/tenants/{id}/claims.

            _ = builder.Services.AddRateLimiter(options =>

            {

                options.AddPolicy("claim-submit", context =>

                {

                    string clientIp = context.Connection.RemoteIpAddress?.ToString() ?? "unknown";

                    return RateLimitPartition.GetFixedWindowLimiter(clientIp, _ => new FixedWindowRateLimiterOptions

                    {

                        PermitLimit = 3,

                        Window = TimeSpan.FromHours(24),

                        QueueProcessingOrder = QueueProcessingOrder.OldestFirst,

                        QueueLimit = 0

                    });

                });



                // Crawl-to-Onboard Phase 6 (O1): Rate limit for anonymous GPKD image upload.

                // 10 uploads per IP per hour — generous for legitimate owners, blocks bulk abuse.
                // P6 (2026-11-11): 10→30 — thumbnail (thumb=true) đi kèm 1 ảnh gốc → 2 requests/ảnh;
                // onboarding self-serve chụp GPKD + biển hiệu + menu (2-3 shots) ≈ 8-10 uploads.

                options.AddPolicy("image-upload", context =>

                {

                    string clientIp = context.Connection.RemoteIpAddress?.ToString() ?? "unknown";

                    return RateLimitPartition.GetFixedWindowLimiter(clientIp, _ => new FixedWindowRateLimiterOptions

                    {

                        PermitLimit = 30,

                        Window = TimeSpan.FromHours(1),

                        QueueProcessingOrder = QueueProcessingOrder.OldestFirst,

                        QueueLimit = 0

                    });

                });

                // PR1A (VanAn Priority): consent/sharing writes are customer-authenticated legal
                // actions. 30/hour matches the existing customer write/upload abuse pattern;
                // reads remain unrestricted.
                // F14 round 2: partition theo customer token thay IP — endpoint này đã
                // customer-authenticated nên per-customer đúng ngữ nghĩa hơn per-IP, đồng thời
                // né hẳn vấn đề XFF/ForwardLimit=1/Cloudflare khiến per-IP không khả thi
                // (client-supplied XFF không bao giờ được middleware xử lý → toàn hệ thống
                // share chung bucket của nginx edge). Fallback IP cho request không token.
                options.AddPolicy("priority-write", context =>

                {

                    string partitionKey;
                    var token = context.Request.Headers["X-Customer-Token"].FirstOrDefault();
                    if (!string.IsNullOrEmpty(token))
                    {
                        var hash = System.Security.Cryptography.SHA256.HashData(
                            System.Text.Encoding.UTF8.GetBytes(token));
                        partitionKey = "cust:" + Convert.ToHexString(hash)[..16];
                    }
                    else
                    {
                        partitionKey = "ip:" + (context.Connection.RemoteIpAddress?.ToString() ?? "unknown");
                    }

                    return RateLimitPartition.GetFixedWindowLimiter(partitionKey, _ => new FixedWindowRateLimiterOptions

                    {

                        PermitLimit = 30,

                        Window = TimeSpan.FromHours(1),

                        QueueProcessingOrder = QueueProcessingOrder.OldestFirst,

                        QueueLimit = 0

                    });

                });

            });



            // GTM Drill Machine W1 (2026-09-06): Rate limit for public Merchant Audit.

            // 10 requests per IP per hour — anonymous report generation, blocks enumeration/scraping.

            // Applied via [EnableRateLimiting("growth-audit")] on GET /api/v1/growth/audit.

            // NOTE: Directory SSR calls this endpoint server-side — GrowthAuditService forwards

            // the end-user IP via X-Forwarded-For and UseForwardedHeaders (app pipeline) rewrites

            // RemoteIpAddress, so the partition key is the END USER's IP, not the Directory container.

            _ = builder.Services.AddRateLimiter(options =>

            {

                options.AddPolicy("credential-presentation-create", context =>
                {
                    var key = context.Request.Headers["X-Customer-Token"].FirstOrDefault()
                        ?? context.Connection.RemoteIpAddress?.ToString()
                        ?? "unknown";
                    var limit = Math.Clamp(builder.Configuration.GetValue<int?>("Priority:CredentialPresentationRateLimitPerMin") ?? 10, 1, 1000);
                    return RateLimitPartition.GetFixedWindowLimiter($"cred-pres:{key}", _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = limit,
                        Window = TimeSpan.FromMinutes(1),
                        QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
                        QueueLimit = 0
                    });
                });

                options.AddPolicy("credential-verify", context =>
                {
                    var tenantKey = context.User.FindFirst("tenant_id")?.Value
                        ?? context.User.FindFirst("tenantid")?.Value
                        ?? context.Connection.RemoteIpAddress?.ToString()
                        ?? "unknown";
                    var limit = Math.Clamp(builder.Configuration.GetValue<int?>("Priority:CredentialVerifyRateLimitPerMin") ?? 30, 1, 1000);
                    return RateLimitPartition.GetFixedWindowLimiter($"cred-verify:{tenantKey}", _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = limit,
                        Window = TimeSpan.FromMinutes(1),
                        QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
                        QueueLimit = 0
                    });
                });

                options.AddPolicy("growth-audit", context =>

                {

                    string clientIp = context.Connection.RemoteIpAddress?.ToString() ?? "unknown";

                    return RateLimitPartition.GetFixedWindowLimiter(clientIp, _ => new FixedWindowRateLimiterOptions

                    {

                        PermitLimit = 10,

                        Window = TimeSpan.FromHours(1),

                        QueueProcessingOrder = QueueProcessingOrder.OldestFirst,

                        QueueLimit = 0

                    });

                });

                // GTM Drill Machine W2 (2026-09-08): Rate limit for merchant registration submission.

                // 5 requests per IP per 24h — generous hơn claim (3/24h) vì registration nhẹ hơn (no GPKD).

                // Applied via [EnableRateLimiting("registration-submit")] on POST /api/v1/tenant-registrations.

                options.AddPolicy("registration-submit", context =>

                {

                    string clientIp = context.Connection.RemoteIpAddress?.ToString() ?? "unknown";

                    return RateLimitPartition.GetFixedWindowLimiter(clientIp, _ => new FixedWindowRateLimiterOptions

                    {

                        PermitLimit = 5,

                        Window = TimeSpan.FromHours(24),

                        QueueProcessingOrder = QueueProcessingOrder.OldestFirst,

                        QueueLimit = 0

                    });

                });

                // Self-Serve Onboarding (2026-11-09): rate limits cho merchant signup public.

                // merchant-signup: 5/24h/IP (pattern registration-submit) ·

                // signup-otp: 3/10min/IP (P4 stub) · signup-status: 20/h/IP.

                options.AddPolicy("merchant-signup", context =>

                {

                    string clientIp = context.Connection.RemoteIpAddress?.ToString() ?? "unknown";

                    return RateLimitPartition.GetFixedWindowLimiter(clientIp, _ => new FixedWindowRateLimiterOptions

                    {

                        PermitLimit = 5,

                        Window = TimeSpan.FromHours(24),

                        QueueProcessingOrder = QueueProcessingOrder.OldestFirst,

                        QueueLimit = 0

                    });

                });

                options.AddPolicy("signup-otp", context =>

                {

                    string clientIp = context.Connection.RemoteIpAddress?.ToString() ?? "unknown";

                    return RateLimitPartition.GetFixedWindowLimiter(clientIp, _ => new FixedWindowRateLimiterOptions

                    {

                        PermitLimit = 3,

                        Window = TimeSpan.FromMinutes(10),

                        QueueProcessingOrder = QueueProcessingOrder.OldestFirst,

                        QueueLimit = 0

                    });

                });

                options.AddPolicy("signup-status", context =>

                {

                    string clientIp = context.Connection.RemoteIpAddress?.ToString() ?? "unknown";

                    return RateLimitPartition.GetFixedWindowLimiter(clientIp, _ => new FixedWindowRateLimiterOptions

                    {

                        PermitLimit = 20,

                        Window = TimeSpan.FromHours(1),

                        QueueProcessingOrder = QueueProcessingOrder.OldestFirst,

                        QueueLimit = 0

                    });

                });

                // P6 (2026-11-11): OCR cloud assist — anonymous, 20/h/IP. Abuse cost nhỏ
                // (provider free/cheap + request size limit), NAT share chấp nhận được.
                // Applied via [EnableRateLimiting("ocr-assist")] on POST /api/v1/ocr-assist.
                options.AddPolicy("ocr-assist", context =>

                {

                    string clientIp = context.Connection.RemoteIpAddress?.ToString() ?? "unknown";

                    return RateLimitPartition.GetFixedWindowLimiter(clientIp, _ => new FixedWindowRateLimiterOptions

                    {

                        PermitLimit = 20,

                        Window = TimeSpan.FromHours(1),

                        QueueProcessingOrder = QueueProcessingOrder.OldestFirst,

                        QueueLimit = 0

                    });

                });

                // Return 429 (Too Many Requests) instead of default 503 for rate-limited audit requests.

                options.OnRejected = async (context, cancellationToken) =>

                {

                    // Sprint 3 P3.3: Log rate limit hit as security event (potential brute-force / abuse)

                    try

                    {

                        var auditService = context.HttpContext.RequestServices

                            .GetService<VanAn.CoreHub.Services.IAuditTrailService>();

                        if (auditService != null)

                        {

                            var clientIp = context.HttpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";

                            var userAgent = context.HttpContext.Request.Headers.UserAgent.ToString();

                            var endpoint = context.HttpContext.Request.Path.Value ?? "unknown";

                            // .NET 8 RateLimitLease has no GetAllTags() — use fallback label

                            var policy = "rate-limited";



                            await auditService.LogSecurityEventAsync(

                                VanAn.Shared.Domain.Audit.AuditActionType.RateLimitHit,

                                $"Rate limit hit: policy '{policy}' on '{endpoint}' from IP {clientIp}",

                                correlationId: clientIp,

                                ipAddress: clientIp,

                                userAgent: userAgent,

                                cancellationToken);

                        }

                    }

                    catch

                    {

                        // Best-effort — don't block 429 response if audit fails

                    }



                    context.HttpContext.Response.StatusCode = StatusCodes.Status429TooManyRequests;

                    context.HttpContext.Response.ContentType = "application/json";

                    await context.HttpContext.Response.WriteAsync(

                        """{"message":"Quá giới hạn yêu cầu. Vui lòng thử lại sau 1 giờ."}""", cancellationToken);

                };

            });



            // Register CoreHub DbContext for monolithic architecture (in-process services)

            string connectionString = builder.Configuration.GetSection("ConnectionStrings")["DefaultConnection"]

                ?? throw new InvalidOperationException("ConnectionStrings:DefaultConnection configuration is required in Gateway.");

            // Phase 1 Scaling: Increase Npgsql pool size for production (default 100 → 300).

            // 1000 tenant × 10% online = 100 concurrent query → default pool exhausts → 503.

            // Only append for Npgsql (production); SQLite (dev) doesn't need pool tuning.

            // NOTE: Npgsql accepts "Maximum Pool Size" (display name) or "MaxPoolSize" (property name),

            // but NOT "MaximumPoolSize" (camelCase no space) — that throws KeyNotFoundException.

            if (!connectionString.StartsWith("Data Source=", StringComparison.OrdinalIgnoreCase)

                && !connectionString.Contains("Maximum Pool Size", StringComparison.OrdinalIgnoreCase)

                && !connectionString.Contains("MaxPoolSize", StringComparison.OrdinalIgnoreCase))

            {

                connectionString += ";Maximum Pool Size=300;Minimum Pool Size=10;Connection Idle Lifetime=300";

            }

            _ = builder.Services.AddDbContext<VanAn.CoreHub.Infrastructure.IVanAnDbContext, VanAn.CoreHub.Infrastructure.VanAnDbContext>(options =>

            {

                // Auto-detect provider: SQLite ("Data Source=") for local dev, Npgsql ("Host=") for production

                if (connectionString.StartsWith("Data Source=", StringComparison.OrdinalIgnoreCase))

                    options.UseSqlite(connectionString);

                else

                    options.UseNpgsql(connectionString, npgsql =>

                    {

                        // Phase 1 Scaling: retry on transient failures (connection reset, failover)

                        npgsql.EnableRetryOnFailure(

                            maxRetryCount: 3,

                            maxRetryDelay: TimeSpan.FromSeconds(2),

                            errorCodesToAdd: null);

                    });

            });



            // T3 (Option C — approved 2026-12-02): dedicated AccountingDbContext, additive registration.

            // Transition behavior: ConnectionStrings:AccountingConnection UNSET → falls back to the

            // business connection string (mono-DB — physically same database as today, zero behavior change).

            // Post-split: env var points at the dedicated accounting database (phase 5-6 repoint).

            string accountingConnectionString =

                builder.Configuration.GetConnectionString("AccountingConnection")

                ?? connectionString;



            if (!accountingConnectionString.StartsWith("Data Source=", StringComparison.OrdinalIgnoreCase)

                && !accountingConnectionString.Contains("Maximum Pool Size", StringComparison.OrdinalIgnoreCase)

                && !accountingConnectionString.Contains("MaxPoolSize", StringComparison.OrdinalIgnoreCase))

            {

                accountingConnectionString += ";Maximum Pool Size=100;Minimum Pool Size=5;Connection Idle Lifetime=300";

            }



            string accountingTarget = ConnectionStringTarget.DescribePostgresTarget(accountingConnectionString);

            string businessTarget = ConnectionStringTarget.DescribePostgresTarget(connectionString);

            bool accountingTargetsSameDatabase = ConnectionStringTarget.IsSamePostgresDatabase(accountingConnectionString, connectionString);



            _ = builder.Services.AddDbContext<VanAn.CoreHub.Infrastructure.AccountingDbContext>(options =>

            {

                if (accountingConnectionString.StartsWith("Data Source=", StringComparison.OrdinalIgnoreCase))

                    options.UseSqlite(accountingConnectionString);

                else

                    options.UseNpgsql(accountingConnectionString, npgsql =>

                    {

                        npgsql.EnableRetryOnFailure(

                            maxRetryCount: 3,

                            maxRetryDelay: TimeSpan.FromSeconds(2),

                            errorCodesToAdd: null);

                    });

            });



            // Accounting repositories (AccountingEntryRepository, HKDBookRepository, AuditLogRepository) inject IAccountingDbContext.

            // Post-T3 this resolves to AccountingDbContext (was: VanAnDbContext cast — same instance as business).

            _ = builder.Services.AddScoped<VanAn.CoreHub.Infrastructure.IAccountingDbContext>(provider =>

                provider.GetRequiredService<VanAn.CoreHub.Infrastructure.AccountingDbContext>());



            // Wave 0: JWT + Cookie dual-scheme authentication

            // Cookie is default scheme (keeps Blazor UI working).

            // JwtBearer is secondary scheme for API endpoints — validate tokens issued by ShopERP.

            var jwtSecret = builder.Configuration["Jwt:Secret"]

                ?? throw new InvalidOperationException("Jwt:Secret configuration is required in Gateway.");

            var jwtIssuer = builder.Configuration["Jwt:Issuer"] ?? "VanAnShopERP";

            var jwtAudience = builder.Configuration["Jwt:Audience"] ?? "VanAnApi";



            // VA-FI-MVP2 Bug 3 fix: Register IJwtTokenService for ShopErpProductCatalogService

            // (mints short-lived Owner JWTs to authenticate HTTP calls to ShopERP /api/products/manage).

            // Same secret/issuer/audience as ShopERP — tokens are cross-validated.

            _ = builder.Services.AddScoped<CoreHub.Services.IJwtTokenService, CoreHub.Services.JwtTokenService>();



            // Camera provider stack (T3/A1) — registry auto-discovery + factory singleton

            _ = builder.Services.AddSingleton<CoreHub.Services.Providers.Camera.ICameraProviderRegistry>(sp =>

            {

                var registry = new CoreHub.Services.Providers.Camera.CameraProviderRegistry();

                registry.AutoRegisterFromAssembly(typeof(CoreHub.Services.Providers.Camera.ICameraProvider).Assembly);

                return registry;

            });

            _ = builder.Services.AddSingleton<CoreHub.Services.Providers.Camera.ICameraProviderFactory, CoreHub.Services.Providers.Camera.CameraProviderFactory>();

            _ = builder.Services.AddSingleton<CoreHub.Services.Providers.Camera.ICameraEndpointValidator>(sp =>
                new CoreHub.Services.Providers.Camera.CameraEndpointValidator(
                    builder.Configuration.GetSection("Parking:AllowedPrivateCidrs").Get<string[]>()));

            builder.Services.AddMemoryCache();

            _ = builder.Services.AddSingleton<CoreHub.Services.Providers.Camera.Onvif.OnvifCameraProvider>();

            _ = builder.Services.AddSingleton<CoreHub.Services.Providers.Camera.HttpSnapshot.HttpSnapshotCameraProvider>();

            // A4: parking camera config + capture service
            _ = builder.Services.AddSingleton<CoreHub.Services.Resilience.ICircuitBreakerService, CoreHub.Services.Resilience.CircuitBreakerService>();
            _ = builder.Services.AddSingleton<CoreHub.Services.Camera.ICameraCredentialProtector, CoreHub.Services.Camera.CameraCredentialProtector>();
            _ = builder.Services.AddScoped<CoreHub.Repositories.IParkingCameraRepository, CoreHub.Repositories.ParkingCameraRepository>();
            _ = builder.Services.AddScoped<CoreHub.Services.Camera.ICameraCaptureService, CoreHub.Services.Camera.CameraCaptureService>();

            // D1: delivery evidence (ảnh 3 chặng bàn giao) — flag Delivery:EvidenceEnabled default OFF
            _ = builder.Services.AddScoped<CoreHub.Repositories.IDeliveryEvidenceRepository, CoreHub.Repositories.DeliveryEvidenceRepository>();
            _ = builder.Services.AddScoped<CoreHub.Services.IDeliveryEvidenceService, CoreHub.Services.DeliveryEvidenceService>();

            // B1: edge agent — dispatcher singleton (correlation → TCS) + agent repo
            _ = builder.Services.AddSingleton<CoreHub.Services.Camera.IEdgeCaptureDispatcher, VanAn.Gateway.Services.Camera.EdgeCaptureDispatcher>();
            _ = builder.Services.AddScoped<CoreHub.Repositories.IParkingEdgeAgentRepository, CoreHub.Repositories.ParkingEdgeAgentRepository>();



            _ = builder.Services.AddAuthentication(options =>

            {

                // Cookie remains the default scheme — Blazor UI continues to work unchanged

                options.DefaultScheme = CookieAuthenticationDefaults.AuthenticationScheme;

            })

                .AddCookie(CookieAuthenticationDefaults.AuthenticationScheme, options =>

                {

                    options.LoginPath = "/login";

                    options.ExpireTimeSpan = TimeSpan.FromHours(8);

                    // W4 Fix: Forward to JWT Bearer when Authorization header is present.

                    // This enables dual-scheme auth: Cookie for Blazor UI, JWT for API tests.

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

                    // Wave 4: DefaultInboundClaimTypeMap is cleared at startup so claims stay as short-form.

                    // RoleClaimType = "role" and NameClaimType = "sub" must match the JWT payload keys exactly.

                    options.MapInboundClaims = false;

                    options.TokenValidationParameters = new TokenValidationParameters

                    {

                        ValidateIssuerSigningKey = true,

                        IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtSecret)),

                        // FIX: IdentityModel v7.1.2 doesn't auto-try IssuerSigningKey when JWT has no kid header.

                        // JwtTokenService issues HS256 tokens without kid (symmetric key) — resolver must

                        // explicitly return the configured key. Without this, all [Authorize] endpoints return 401

                        // with "The signature key was not found".

                        IssuerSigningKeyResolver = (_, _, _, validationParameters) => new[] { validationParameters.IssuerSigningKey },

                        ValidateIssuer = true,

                        ValidIssuer = jwtIssuer,

                        ValidateAudience = true,

                        ValidAudience = jwtAudience,

                        ValidateLifetime = true,

                        ClockSkew = TimeSpan.Zero,

                        // FIX: JwtTokenService emits role as ClaimTypes.Role (long-form URI

                        // http://schemas.microsoft.com/ws/2008/06/identity/claims/role).

                        // With MapInboundClaims=false above, the claim type stays as the long-form URI.

                        // RoleClaimType must match the actual claim type so RequireRole() finds it.

                        RoleClaimType = ClaimTypes.Role,

                        NameClaimType = "sub"

                    };

                    // ATRS-3 (D3): token version check — claim `tv` so với version hiện tại (PG).
                    // Lệch → token đã bị revoke (recovery COMPLETED/security event) → 401.
                    options.Events = new JwtBearerEvents
                    {
                        OnTokenValidated = async context =>
                        {
                            try
                            {
                                var sub = context.Principal?.FindFirst("sub")?.Value;
                                if (Guid.TryParse(sub, out var userId) && userId != Guid.Empty)
                                {
                                    var versionService = context.HttpContext.RequestServices
                                        .GetRequiredService<VanAn.Gateway.Services.ITokenVersionService>();
                                    var version = await versionService.GetVersionAsync(userId, context.HttpContext.RequestAborted);
                                    if (version.HasValue)
                                    {
                                        var tv = int.TryParse(context.Principal?.FindFirst("tv")?.Value, out var v) ? v : 0;
                                        if (tv != version.Value)
                                        {
                                            context.Fail("Token version mismatch — token đã bị thu hồi.");
                                            return;
                                        }
                                    }
                                }
                            }
                            catch (Exception ex)
                            {
                                // Fail-open: lỗi version check không được chặn request (auth outage an toàn hơn).
                                var logger = context.HttpContext.RequestServices
                                    .GetRequiredService<ILoggerFactory>().CreateLogger("TokenVersionCheck");
                                logger.LogWarning(ex, "Token version check skipped (fail-open)");
                            }
                        }
                    };

                });



            _ = builder.Services.AddAuthorizationBuilder()

                .AddPolicy("RequireTenantAccess", policy =>

                    policy.RequireAuthenticatedUser()

                           .RequireClaim("tenant_id"))

                .AddPolicy("RequireOwnerRole", policy =>

                    policy.RequireAuthenticatedUser()

                           .RequireClaim("tenant_id")

                           .RequireRole("Owner"))

                // Guard Offline-First (F2): device-bound token (role GuardDevice + tenant_id)
                .AddPolicy("GuardDevice", policy =>

                    policy.RequireAuthenticatedUser()

                           .RequireClaim("tenant_id")

                           .RequireRole("GuardDevice"))

                .AddPolicy("RequireStoreKeeperRole", policy =>

                    policy.RequireAuthenticatedUser()

                           .RequireClaim("tenant_id")

                           .RequireRole("StoreKeeper"))

                // Wave 5: SystemAdmin — cross-tenant operations (Tenant CRUD) - platform-level admin

                .AddPolicy("SystemAdmin", policy =>

                    policy.RequireAuthenticatedUser()

                           .RequireRole("SystemAdmin"))

                // Membership Infrastructure (2026-09-29): HTX quyết định kết nạp thành viên (SRS §3.1, §6.5) —
                // officer = Owner của tenant HTX (tenant_id claim + Owner role). KHÔNG phải SystemAdmin.
                // Phase 2+: mở rộng sang MembershipOfficer role / PermissionGroup nếu cần phân quyền chi tiết.
                .AddPolicy("HtxMembershipOfficer", policy =>

                    policy.RequireAuthenticatedUser()

                           .RequireClaim("tenant_id")

                           .RequireRole("Owner"))

                // Member-as-User (2026-12-30): thành viên HTX đăng nhập ShopERP (User JWT).
                // tenant_id = HTX của member + role HtxMember → chỉ self-service endpoints (/me, /me/statement).
                // Isolation tự nhiên: member resolve theo sub + tenant_id — không truy cập được member khác.
                .AddPolicy("HtxMember", policy =>

                    policy.RequireAuthenticatedUser()

                           .RequireClaim("tenant_id")

                           .RequireRole("HtxMember"));



            // Wave 1 Phase 2: Register ITenantProvider for Gateway controllers

            _ = builder.Services.AddHttpContextAccessor();

            _ = builder.Services.AddScoped<ITenantProvider, HttpContextTenantProvider>();



            // Crawl-to-Onboard Phase 6 (O1): IImageStorageService (Cloudinary) for GPKD image upload.

            // KhachLink Claim form uploads GPKD image → Gateway → Cloudinary → URL stored in TenantClaimRequest.

            // Same registration as ShopERP (Program.cs:488). Cloudinary no-ops if config missing (dev/test safe).

            _ = builder.Services.AddScoped<IImageStorageService, CloudinaryImageStorageService>();



            // Phase 2 (Multi-VPS Checkout): Normalize JWT role claims — accept both short-form ("role")

            // and long-form (ClaimTypes.Role URI) in Bearer JWTs. See RoleClaimNormalizer for details.

            _ = builder.Services.AddTransient<IClaimsTransformation, VanAn.Gateway.Infrastructure.RoleClaimNormalizer>();



            // Add YARP Reverse Proxy

            _ = builder.Services.AddReverseProxy()

                .LoadFromConfig(builder.Configuration.GetSection("ReverseProxy"));



            // Register VietQR Service

            _ = builder.Services.AddHttpClient<IVietQrService, VietQrService>();

            _ = builder.Services.AddScoped<IVietQrService, VietQrService>();



            // W17: Named HttpClient to forward requests to ShopERP

            _ = builder.Services.AddHttpClient("shoperp", client =>

            {

                client.BaseAddress = new Uri(

                    builder.Configuration["ShopERP:BaseUrl"] ?? "http://shoperp:80/");

                client.Timeout = TimeSpan.FromSeconds(10);

            });



            // TRA SOÁT SỐ LIỆU P2 (G8): R11 cross-store mirror — Gateway → ShopERP internal API
            // (X-Internal-Api-Key, timeout <3s, fail-open: lỗi → null → R11 skip Info).
            _ = builder.Services.AddHttpClient<VanAn.CoreHub.Services.Reconcile.IMirrorOrderProvider, VanAn.CoreHub.Services.Reconcile.MirrorOrderHttpProvider>(client =>
            {
                client.BaseAddress = new Uri(builder.Configuration["ShopERP:BaseUrl"] ?? "http://shoperp:80/");
                client.Timeout = TimeSpan.FromSeconds(3);
                string? apiKey = builder.Configuration["InternalLoyalty:ApiKey"];
                if (!string.IsNullOrEmpty(apiKey)) client.DefaultRequestHeaders.TryAddWithoutValidation("X-Internal-Api-Key", apiKey);
            });

            // SRS v1.2 W6/E: R13 inventory-vs-GL — Gateway → ShopERP internal valuation API
            // (cùng cấu hình mirror: X-Internal-Api-Key, timeout <3s, fail-open → R13 skip Info).
            _ = builder.Services.AddHttpClient<VanAn.CoreHub.Services.Reconcile.IInventoryValuationProvider, VanAn.CoreHub.Services.Reconcile.InventoryValuationHttpProvider>(client =>
            {
                client.BaseAddress = new Uri(builder.Configuration["ShopERP:BaseUrl"] ?? "http://shoperp:80/");
                client.Timeout = TimeSpan.FromSeconds(3);
                string? apiKey = builder.Configuration["InternalLoyalty:ApiKey"];
                if (!string.IsNullOrEmpty(apiKey)) client.DefaultRequestHeaders.TryAddWithoutValidation("X-Internal-Api-Key", apiKey);
            });

            // TRA SOÁT SỐ LIỆU P3: reconcile service R1-R12 (read-only, SystemAdmin controller).
            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.Reconcile.IAccountingReconcileService, VanAn.CoreHub.Services.Reconcile.AccountingReconcileService>();



            // Phí nền tảng P4: usage metering client — thin per-host wrapper (task_p4 D2).
            // Missing Metering:* config → client self-disables (staging works without metering).
            _ = builder.Services.AddHttpClient<IMeteringClient, Services.MeteringApiClient>(client =>
            {
                var baseUrl = builder.Configuration["Metering:BaseUrl"];
                if (!string.IsNullOrWhiteSpace(baseUrl)) client.BaseAddress = new Uri(baseUrl);
                client.Timeout = TimeSpan.FromSeconds(3);
                var callerId = builder.Configuration["Metering:CallerId"];
                var callerKey = builder.Configuration["Metering:CallerKey"];
                if (!string.IsNullOrEmpty(callerId)) client.DefaultRequestHeaders.TryAddWithoutValidation("X-Caller-Id", callerId);
                if (!string.IsNullOrEmpty(callerKey)) client.DefaultRequestHeaders.TryAddWithoutValidation("X-Metering-Key", callerKey);
            });

            // Issue #197 (D1=A): tenant group claims cho metering guard/ingest (PG source of truth).
            _ = builder.Services.AddScoped<VanAn.Shared.Domain.Common.IMeteringTenantAttributeResolver, Services.MeteringTenantAttributeResolver>();



            // Task AI-P4: vanan-ai storefront forwarder — typed client into the internal
            // vanan-ai service (SRS §6.4: timeout 35s > LLM 30s; X-Caller-Id + X-Ai-Key
            // default headers; signed ctx added per-request by the forwarder).
            // Missing TenantAi:BaseUrl/CtxSigningSecret → forwarder self-disables (503 graceful).
            _ = builder.Services.AddHttpClient<Services.TenantAiForwarder>(client =>
            {
                var baseUrl = builder.Configuration["TenantAi:BaseUrl"];
                if (!string.IsNullOrWhiteSpace(baseUrl)) client.BaseAddress = new Uri(baseUrl);
                client.Timeout = TimeSpan.FromSeconds(35);
                client.DefaultRequestHeaders.TryAddWithoutValidation(
                    "X-Caller-Id", builder.Configuration["TenantAi:CallerId"] ?? "gateway");
                var callerKey = builder.Configuration["TenantAi:GatewayCallerKey"]
                    ?? builder.Configuration["TenantAi:CallerKey"];
                if (!string.IsNullOrEmpty(callerKey))
                    client.DefaultRequestHeaders.TryAddWithoutValidation("X-Ai-Key", callerKey);
            });



            // Crawl-to-Onboard (Phase 5): Named HttpClient to forward crawl triggers to crawler worker

            _ = builder.Services.AddHttpClient("crawler", client =>

            {

                client.BaseAddress = new Uri(

                    builder.Configuration["Crawler:BaseUrl"] ?? "http://crawler:5010");

                client.Timeout = TimeSpan.FromMinutes(5); // crawl can take minutes

            });



            // 2026-10-01: doanhnghiep.vn business-info lookup proxy (MST → company info
            // for ShopERP phiếu thu/phiếu chi). API key sent via x-api-key, server-side only.

            _ = builder.Services.AddHttpClient("doanhnghiep", client =>

            {

                client.BaseAddress = new Uri(builder.Configuration["BusinessLookup:BaseUrl"] ?? "https://doanhnghiep.vn");

                client.Timeout = TimeSpan.FromSeconds(15);

                var key = builder.Configuration["BusinessLookup:ApiKey"];

                if (!string.IsNullOrWhiteSpace(key))

                    client.DefaultRequestHeaders.TryAddWithoutValidation("x-api-key", key);

            });

            _ = builder.Services.Configure<BusinessLookupOptions>(builder.Configuration.GetSection("BusinessLookup"));



            // Register MST Lookup Service (Business Lookup Proxy for KhachLink)

            _ = builder.Services.AddHttpClient("VietQR", client =>

            {

                client.BaseAddress = new Uri("https://api.vietqr.io/v2/");

                client.Timeout = TimeSpan.FromSeconds(3);

            });

            _ = builder.Services.AddScoped<IMstLookupService, MstLookupService>();



            // Register Swagger for API documentation

            _ = builder.Services.AddSwaggerGen(c =>

            {

                c.SwaggerDoc("v1", new()

                {

                    Title = "VanAn Gateway API",

                    Version = "v1",

                    Description = "VanAn Ecosystem Gateway Service API Documentation"

                });

            });



            // Register ShopConfig Service

            _ = builder.Services.AddScoped<IShopConfigService, ShopConfigService>();

            // W3-2d: public tenant-read single source (search/nearby/store-info/by-slug + flag/domain maps)

            _ = builder.Services.AddScoped<VanAn.Gateway.Services.ITenantSearchService, VanAn.Gateway.Services.TenantSearchService>();
            _ = builder.Services.AddScoped<VanAn.Gateway.Services.IMyStoresService, VanAn.Gateway.Services.MyStoresService>();
            _ = builder.Services.AddScoped<VanAn.Gateway.Services.IFeaturedProductSearchService, VanAn.Gateway.Services.FeaturedProductSearchService>();



            // Register Onboarding Service

            _ = builder.Services.AddHttpClient<IOnboardingService, OnboardingService>();

            _ = builder.Services.AddScoped<IOnboardingService, OnboardingService>();



            // Wave 4: Notification services (INotificationService required by TenantManagementService + UserManagementService)

            _ = builder.Services.AddHttpClient<VanAn.CoreHub.Services.IEmailService, VanAn.CoreHub.Services.BrevoEmailService>(client =>

            {

                client.Timeout = TimeSpan.FromSeconds(15);

            });

            _ = builder.Services.AddHttpClient<VanAn.CoreHub.Services.ISmsService, VanAn.CoreHub.Services.EsmsNotificationService>(client =>

            {

                client.Timeout = TimeSpan.FromSeconds(15);

            });

            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.INotificationService, VanAn.CoreHub.Services.CompositeNotificationService>();



            // Wave 4: Register Tenant Onboarding Service dependencies (used by TenantOnboardingService orchestrator)

            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.ITenantManagementService, VanAn.CoreHub.Services.TenantManagementService>();

            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.IUserManagementService, VanAn.CoreHub.Services.UserManagementService>();
            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.IUserSelfService, VanAn.CoreHub.Services.UserSelfService>();

            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.IRoleAssignmentService, VanAn.CoreHub.Services.RoleAssignmentService>();

            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.IPermissionGroupService, VanAn.CoreHub.Services.PermissionGroupService>();



            // Community Commerce Sprint 0 v1.2/v1.4: RiskScoringService + WalletService base (PG-only)

            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.IRiskScoringService, VanAn.CoreHub.Services.RiskScoringService>();

            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.IWalletService, VanAn.CoreHub.Services.WalletService>();
            // A1 TNCN (2026-12-08): khấu trừ tại nguồn khi chi trả cá nhân (TT 111/2013)
            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.ITncnWithholdingService, VanAn.CoreHub.Services.TncnWithholdingService>();
            // A2 (2026-12-08): invoice obligation layer — checklist chứng từ theo kỳ
            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.Orchestration.IHKDRevenueClassificationService, VanAn.CoreHub.Services.Orchestration.HKDRevenueClassificationService>();
            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.Compliance.IInvoiceObligationService, VanAn.CoreHub.Services.Compliance.InvoiceObligationService>();

            // A3 Phase B — payment gateway (Tingee Model D: platform creds env + per-tenant merchant/shop/VA)
            _ = builder.Services.AddSingleton(VanAn.CoreHub.Services.Providers.Payments.TingeeGatewayOptions.From(builder.Configuration));
            _ = builder.Services.AddHttpClient<VanAn.CoreHub.Services.Providers.Payments.IPaymentProvider, VanAn.CoreHub.Services.Providers.Payments.TingeeProvider>();
            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.Payments.PaymentGatewayService>();

            // B4 — document template subsystem (render + clone + generated snapshot)
            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.Documents.DocumentTemplateService>();
            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.Documents.DocumentParamContextService>();

            // F3 fix 2026-07-26: DeviceRegistrationService — max 3 active devices per Customer enforcement

            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.IDeviceRegistrationService, VanAn.CoreHub.Services.DeviceRegistrationService>();

            // CC-S1-T1/T2 (Sprint 1): CommunityOrderService — nearby orders (Haversine) + accept (concurrency-safe)

            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.ICommunityOrderService, VanAn.CoreHub.Services.CommunityOrderService>();



            // CC-S2 (Sprint 2): DeliveryWorkflowService — delivery state machine + GPS location recording

            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.IDeliveryWorkflowService, VanAn.CoreHub.Services.DeliveryWorkflowService>();

            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.IChatService, VanAn.CoreHub.Services.ChatService>();

            // UNIVERSAL AI ASSISTANT W1 (2026-11-22): QR PNG cho AssistantLink qr.png.
            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.IQrCodeService, VanAn.CoreHub.Services.QrCodeService>();



            // Realtime Platform P2 (2026-09-17): subject-agnostic messaging + live location.

            // Order-specific access rules move into a keyed authorizer so the legacy hubs and the

            // generic hubs share one implementation; an unregistered subject type is denied.

            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.IRealtimeMessagingService, VanAn.CoreHub.Services.RealtimeMessagingService>();

            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.ILiveLocationService, VanAn.CoreHub.Services.LiveLocationService>();

            _ = builder.Services.AddKeyedScoped<VanAn.CoreHub.Services.IRealtimeParticipantAuthorizer, VanAn.CoreHub.Services.Adapters.OrderRealtimeAuthorizer>(

                VanAn.Shared.Domain.RealtimeSubjectType.Order);

            // Realtime Platform P5 (2026-09-18): shop chat — the shop side is a tenant (staff JWT

            // tenant_id claim == SubjectId), the customer side is a conversation participant.

            _ = builder.Services.AddKeyedScoped<VanAn.CoreHub.Services.IRealtimeParticipantAuthorizer, VanAn.CoreHub.Services.Adapters.ShopRealtimeAuthorizer>(

                VanAn.Shared.Domain.RealtimeSubjectType.Shop);

            // Comms matrix card #2 (2026-12-29): salesman ↔ referred customer chat — SubjectId is
            // the SalesReferral id; access = referral parties or staff of the referral's tenant.
            _ = builder.Services.AddKeyedScoped<VanAn.CoreHub.Services.IRealtimeParticipantAuthorizer, VanAn.CoreHub.Services.Adapters.SalesmanRealtimeAuthorizer>(

                VanAn.Shared.Domain.RealtimeSubjectType.Salesman);

            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.IRealtimeSubjectResolver, VanAn.CoreHub.Services.RealtimeSubjectResolver>();



            // Realtime Platform P3 (2026-09-17): identity for the generic hubs + /api/realtime/*.

            // Order matters — the resolver returns the first validator that accepts, so a signed-in

            // customer carrying a device guid is treated as the customer (higher trust wins).

            // Each validator reads the query string before the header: a browser WebSocket handshake

            // cannot set custom headers, which is what kept guests on HTTP polling until now (F3).

            _ = builder.Services.AddScoped<VanAn.Gateway.Realtime.IRealtimeTokenValidator, VanAn.Gateway.Realtime.CustomerTokenValidator>();

            _ = builder.Services.AddScoped<VanAn.Gateway.Realtime.IRealtimeTokenValidator, VanAn.Gateway.Realtime.DeviceTokenValidator>();

            _ = builder.Services.AddScoped<VanAn.Gateway.Realtime.IRealtimeTokenValidator, VanAn.Gateway.Realtime.StaffJwtValidator>();

            _ = builder.Services.AddScoped<VanAn.Gateway.Realtime.RealtimeIdentityResolver>();



            // CC-S4 (Sprint 4): Salesman + Composite QR Referral + App-Install Bonus + Risk Scoring + FraudFlag

            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.ISalesmanService, VanAn.CoreHub.Services.SalesmanService>();

            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.IAppInstallAttributionService, VanAn.CoreHub.Services.AppInstallAttributionService>();

            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.IProductReferralConfigService, VanAn.CoreHub.Services.ProductReferralConfigService>();

            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.IFraudFlagService, VanAn.CoreHub.Services.FraudFlagService>();



            // CC-S6 (Sprint 6): Community Admin + Fraud Review services

            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.ICommunityAdminService, VanAn.CoreHub.Services.CommunityAdminService>();

            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.IFraudReviewService, VanAn.CoreHub.Services.FraudReviewService>();



            // Sprint 7 — Commerce Mode Toggle: CommerceMode + CommunityFund services

            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.ICommerceModeService, VanAn.CoreHub.Services.CommerceModeService>();

            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.ICommunityFundService, VanAn.CoreHub.Services.CommunityFundService>();



            // CC-S6-T5 — Collaborator SMS OTP + Deposit Wallet (toggle-gated)

            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.ICollaboratorVerificationService, VanAn.CoreHub.Services.CollaboratorVerificationService>();



            // CE-2.5: Collaborator Join Request service
            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.Community.ICollaboratorJoinRequestService,
                VanAn.CoreHub.Services.Community.CollaboratorJoinRequestService>();

            // Loyalty Alliance System — Phase 2A: mode resolver + cross-tenant wallet service (PG-only)


            _ = builder.Services.AddScoped<VanAn.Shared.Services.ILoyaltyModeResolver, VanAn.CoreHub.Services.LoyaltyModeResolver>();

            // PR7A (SRS v2.3): VIP silo sales-mode resolver — đọc TenantPriorityConfigs PG replica.
            _ = builder.Services.AddScoped<VanAn.Shared.Services.IPrioritySalesModeResolver, VanAn.CoreHub.Services.Priority.PrioritySalesModeResolver>();

            _ = builder.Services.AddScoped<VanAn.Shared.Services.IAllianceWalletService, VanAn.CoreHub.Services.AllianceWalletService>();



            // Loyalty Consistency Fix Phase 0 (Option B): Internal API key for service-to-service auth.

            // ShopERP HTTP proxies call /api/internal/loyalty/* with X-Internal-Api-Key header.

            // Config: InternalLoyalty:ApiKey (env var: InternalLoyalty__ApiKey). Validated by InternalApiKeyAttribute.

            // No explicit DI binding needed — InternalApiKeyAttribute reads via IConfiguration at request time.



            // Wave 4: Register Tenant Onboarding Service + industry seed strategies

            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.Onboarding.ITenantOnboardingService, VanAn.CoreHub.Services.Onboarding.TenantOnboardingService>();
            // OCR Onboarding S2 (2026-10-25): scan GPKD/biển hiệu/menu → Pending → Verify
            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.Onboarding.ITenantOcrOnboardingService, VanAn.CoreHub.Services.Onboarding.TenantOcrOnboardingService>();

            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.Onboarding.IIndustrySeedStrategy, VanAn.CoreHub.Services.Onboarding.Strategies.FnbSeedStrategy>();

            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.Onboarding.IIndustrySeedStrategy, VanAn.CoreHub.Services.Onboarding.Strategies.SpaSeedStrategy>();

            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.Onboarding.IIndustrySeedStrategy, VanAn.CoreHub.Services.Onboarding.Strategies.HotelSeedStrategy>();

            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.Onboarding.IIndustrySeedStrategy, VanAn.CoreHub.Services.Onboarding.Strategies.BarberSeedStrategy>();

            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.Onboarding.IIndustrySeedStrategy, VanAn.CoreHub.Services.Onboarding.Strategies.ClothesSeedStrategy>();

            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.Onboarding.IIndustrySeedStrategy, VanAn.CoreHub.Services.Onboarding.Strategies.HealthySeedStrategy>();

            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.Onboarding.IIndustrySeedStrategy, VanAn.CoreHub.Services.Onboarding.Strategies.PetShopSeedStrategy>();

            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.Onboarding.IIndustrySeedStrategy, VanAn.CoreHub.Services.Onboarding.Strategies.RetailSeedStrategy>();



            // Crawl-to-Onboard Pipeline (2026-08-25): Claim service + Duplicate detection service

            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.Claims.ITenantClaimService, VanAn.CoreHub.Services.Claims.TenantClaimService>();

            // GTM Drill Machine W2 (2026-09-08): Tenant registration lifecycle + Turnstile verification.

            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.Registrations.ITenantRegistrationService, VanAn.CoreHub.Services.Registrations.TenantRegistrationService>();

            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.Registrations.ITurnstileVerificationService, VanAn.CoreHub.Services.Registrations.TurnstileVerificationService>();

            _ = builder.Services.AddHttpClient("Turnstile");

            // Self-Serve Onboarding (2026-11-09): merchant self-signup + platform entry-point flags.

            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.Onboarding.IPlatformOnboardingFlagsService, VanAn.CoreHub.Services.Onboarding.PlatformOnboardingFlagsService>();

            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.Onboarding.IMerchantSignupService, VanAn.CoreHub.Services.Onboarding.MerchantSignupService>();

            // P4 / ID-P3 (2026-11-10, user duyệt): OTP merchant signup — email-first (Brevo 0đ) + composite fallback
            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.Otp.BrevoEmailOtpChannel>();
            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.Otp.IIdentityOtpChannel, VanAn.CoreHub.Services.Otp.FallbackOtpChannel>();
            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.Onboarding.IMerchantSignupOtpService, VanAn.CoreHub.Services.Onboarding.MerchantSignupOtpService>();

            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.IDuplicateDetectionService, VanAn.CoreHub.Services.DuplicateDetectionService>();

            // Membership Infrastructure (2026-09-29): Application lifecycle + Member registry + Consent + HtxProfile.
            // PG-only (Gateway source of truth — A3). HTX review queue (KHÔNG phải SysAdmin — Phase 4 authz).
            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.Membership.IMembershipApplicationService, VanAn.CoreHub.Services.Membership.MembershipApplicationService>();
            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.Membership.IMemberRegistryService, VanAn.CoreHub.Services.Membership.MemberRegistryService>();
            // CEE CE-1.1 (2026-12-20): sổ vốn góp + point-in-time membership + roster quản trị HTX.
            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.Cooperative.IMembershipStatusLookup, VanAn.CoreHub.Services.Cooperative.MembershipStatusLookup>();
            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.Cooperative.ICoopCapitalLedgerService, VanAn.CoreHub.Services.Cooperative.CoopCapitalLedgerService>();
            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.Cooperative.ICoopGovernanceService, VanAn.CoreHub.Services.Cooperative.CoopGovernanceService>();
            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.Cooperative.IDistributionResolutionService, VanAn.CoreHub.Services.Cooperative.DistributionResolutionService>();
            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.Cooperative.ITransactionClassifier, VanAn.CoreHub.Services.Cooperative.TransactionClassifierService>();
            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.Cooperative.IPatronageService, VanAn.CoreHub.Services.Cooperative.PatronageService>();
            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.Cooperative.IHtxFundService, VanAn.CoreHub.Services.Cooperative.HtxFundService>();
            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.Cooperative.IMemberStatementService, VanAn.CoreHub.Services.Cooperative.MemberStatementService>();
            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.Cooperative.ICoopRevenueCostService, VanAn.CoreHub.Services.Cooperative.CoopRevenueCostService>();
            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.Cooperative.ICoopDistributionService, VanAn.CoreHub.Services.Cooperative.CoopDistributionService>();
            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.Membership.IConsentService, VanAn.CoreHub.Services.Membership.ConsentService>();
            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.Membership.IHtxProfileService, VanAn.CoreHub.Services.Membership.HtxProfileService>();
            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.Membership.IHtxAdmissionRuleService, VanAn.CoreHub.Services.Membership.HtxAdmissionRuleService>();
            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.Membership.IMembershipDocumentService, VanAn.CoreHub.Services.Membership.MembershipDocumentService>();
            // DV-1 (2026-12-10): Customer Document Vault — giấy tờ gắn người, tái dùng cross-flow.
            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.IdentityDocument.IIdentityDocumentService, VanAn.CoreHub.Services.IdentityDocument.IdentityDocumentService>();
            // Notification Hub (2026-10-15): thông báo owner + inbox khách (ghi PG — source of truth)
            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.INotificationCenterService, VanAn.CoreHub.Services.NotificationCenterService>();
            // Notification Hub (2026-10-15): NATS notification.created → NotificationsHub (badge realtime)
            _ = builder.Services.AddHostedService<VanAn.Gateway.Services.NotificationHubNotifier>();
            // Issue #195 (2026-10-19): configurable order flow — PG resolve + SystemAdmin CRUD.
            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.OrderFlowService>();
            _ = builder.Services.AddScoped<VanAn.Shared.Services.IOrderFlowService>(sp => sp.GetRequiredService<VanAn.CoreHub.Services.OrderFlowService>());
            _ = builder.Services.AddScoped<VanAn.Shared.Services.IOrderFlowAdminService>(sp => sp.GetRequiredService<VanAn.CoreHub.Services.OrderFlowService>());
            // VOICE SERVICE C3 (2026-11-11): per-tenant voice config (kill-switch + open calling) — Gateway PG.
            _ = builder.Services.AddScoped<VanAn.Shared.Services.IVoiceTenantConfigService, VanAn.CoreHub.Services.VoiceTenantConfigService>();
            // 2026-10-03 (membership v2 — Luồng 2): nâng cấp cộng tác viên (Salesman/Shipper) thành tenant profile.
            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.Membership.ICollaboratorTenantProvisioningService, VanAn.CoreHub.Services.Membership.CollaboratorTenantProvisioningService>();

            // Booking & Staff Scheduling (SRS v1.1 MVP — P2 Services core, 2026-10-05).
            // Data sống ở Gateway PG (D1) — public + tenant booking API đều ở Gateway.
            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.Booking.IStaffService, VanAn.CoreHub.Services.Booking.StaffService>();
            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.Booking.IOfferingService, VanAn.CoreHub.Services.Booking.OfferingService>();
            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.Booking.IAvailabilityService, VanAn.CoreHub.Services.Booking.AvailabilityService>();
            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.Booking.IBookingService, VanAn.CoreHub.Services.Booking.BookingService>();

            // P3 (2026-10-06) — QR attribution / Commission ledger / Financial facts / Tax adapter.
            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.Booking.IQRAttributionService, VanAn.CoreHub.Services.Booking.QRAttributionService>();
            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.Booking.ITaxWithholdingPolicyAdapter, VanAn.CoreHub.Services.Booking.TaxWithholdingPolicyAdapter>();
            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.Booking.ICommissionService, VanAn.CoreHub.Services.Booking.CommissionService>();
            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.Booking.IBookingFinancialService, VanAn.CoreHub.Services.Booking.BookingFinancialService>();
            // Fix 2b (2026-10-14): consumer DepositPaid/PaymentCaptured/ServiceCompleted → AccountingEntry (511/3331; cọc 3387).
            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.Booking.IBookingAccountingService, VanAn.CoreHub.Services.Booking.BookingAccountingService>();



            // Register Voice Command Services

            _ = builder.Services.AddScoped<IVoiceCommandService, VoiceCommandService>();

            _ = builder.Services.AddScoped<IAudioStorageService, AudioStorageService>();

            _ = builder.Services.AddMemoryCache();

            // ATRS-3 (D3): token version service — revoke token cũ qua claim tv
            _ = builder.Services.AddScoped<VanAn.Gateway.Services.ITokenVersionService, VanAn.Gateway.Services.TokenVersionService>();

            _ = builder.Services.AddScoped<ILocalizationService, LocalizationService>();



            // Wave 14: HMAC Request Signing — register CoreHub repo + service + Gateway adapter

            _ = builder.Services.AddScoped<VanAn.Shared.Repositories.IApiKeyRepository, VanAn.CoreHub.Infrastructure.Repositories.ApiKeyRepository>();

            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.IApiKeyManagementService, VanAn.CoreHub.Services.ApiKeyManagementService>();

            _ = builder.Services.AddScoped<IHmacApiKeyLookup, HmacApiKeyLookupAdapter>();



            // Wave 7: HKD Book accounting services — register repositories + services + calc engine.

            // PRIOR BUG: AccountingEntriesController injected IHKDBookService/IAccountingService/IReversalService

            // but Gateway Program.cs never registered them → runtime 500 on any endpoint using them.

            // Hidden because GatewayStartupTests only hit /health + auth-challenge routes.

            // Repository layer

            _ = builder.Services.AddScoped<IAccountingEntryRepository, AccountingEntryRepository>();

            _ = builder.Services.AddScoped<IHKDBookRepository, HKDBookRepository>();

            _ = builder.Services.AddScoped<IAuditLogRepository, AuditLogRepository>();

            _ = builder.Services.AddScoped<VanAn.CoreHub.Repositories.ISocialCampaignRepository, VanAn.CoreHub.Infrastructure.Repositories.SocialCampaignRepository>();

            _ = builder.Services.AddScoped<VanAn.Shared.Services.ISocialCampaignService, VanAn.CoreHub.Services.SocialCampaignService>();

            // P3 FIX: Register missing repositories needed by services

            _ = builder.Services.AddScoped<VanAn.CoreHub.Repositories.IOrderRepository, VanAn.CoreHub.Repositories.OrderRepository>();

            _ = builder.Services.AddScoped<VanAn.CoreHub.Repositories.IProductRepository, VanAn.CoreHub.Repositories.ProductRepository>();

            _ = builder.Services.AddScoped<VanAn.CoreHub.Domain.Repositories.ICustomerRepository, VanAn.CoreHub.Infrastructure.Repositories.CustomerRepository>();

            // #126: Guard QR Verify — repositories + R2 storage service + Guard service

            _ = builder.Services.AddScoped<VanAn.CoreHub.Repositories.IVehicleSessionRepository, VanAn.CoreHub.Repositories.VehicleSessionRepository>();

            _ = builder.Services.AddScoped<VanAn.CoreHub.Repositories.IGuardScanLogRepository, VanAn.CoreHub.Repositories.GuardScanLogRepository>();

            _ = builder.Services.AddSingleton<VanAn.CoreHub.Services.IR2StorageService, VanAn.CoreHub.Services.R2StorageService>();

            // P6 (2026-11-11): OCR cloud assist (Gemini default + Vision fallback) — typed HttpClient.
            _ = builder.Services.AddHttpClient<VanAn.CoreHub.Services.Ocr.IOcrAssistService, VanAn.CoreHub.Services.Ocr.OcrAssistService>(client =>
            {
                client.Timeout = TimeSpan.FromSeconds(40);
            });

            // BR-2 (2026-12-09): Business Registration Automation — 1-điểm-DI (SRS §3.11 boundary).
            _ = builder.Services.AddBusinessRegistrationModule();
            _ = builder.Services.AddHostedService<VanAn.CoreHub.Services.BusinessRegistration.RegistrationMailIngestWorker>();
            _ = builder.Services.AddHostedService<VanAn.CoreHub.Services.BusinessRegistration.BizRegRetentionWorker>();
            // DV-1 Phase 3 (NĐ13): purge vault docs Rejected/Superseded/deleted +30d — dry-run
            // mặc định, destructive khi SystemSetting IdentityDocs.Retention.Enabled = "true".
            _ = builder.Services.AddHostedService<VanAn.CoreHub.Services.IdentityDocument.IdentityDocsRetentionWorker>();

            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.IGuardService, VanAn.CoreHub.Services.GuardService>();

            // Guard Offline-First F2 (2026-12-03): device pairing + token batch + batch sync
            _ = builder.Services.AddScoped<VanAn.CoreHub.Repositories.IGuardDeviceRepository, VanAn.CoreHub.Repositories.GuardDeviceRepository>();
            _ = builder.Services.AddScoped<VanAn.CoreHub.Repositories.IGuardTokenRepository, VanAn.CoreHub.Repositories.GuardTokenRepository>();
            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.Guard.IGuardDeviceService, VanAn.CoreHub.Services.Guard.GuardDeviceService>();
            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.Guard.IGuardTokenService, VanAn.CoreHub.Services.Guard.GuardTokenService>();
            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.Guard.IGuardSyncService, VanAn.CoreHub.Services.Guard.GuardSyncService>();

            // R2 Cleanup: photo cleanup service + background hosted service

            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.IR2CleanupService, VanAn.CoreHub.Services.R2CleanupService>();

            _ = builder.Services.Configure<VanAn.CoreHub.Infrastructure.R2CleanupOptions>(

                builder.Configuration.GetSection("R2Cleanup"));

            _ = builder.Services.AddHostedService<VanAn.CoreHub.Infrastructure.R2CleanupHostedService>();

            _ = builder.Services.AddScoped<VanAn.CoreHub.Infrastructure.Repositories.ITenantProviderConfigurationService, VanAn.CoreHub.Infrastructure.Repositories.TenantProviderConfigurationService>();

            // Phase 5: Customer segmentation service for bulk push campaigns

            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.ICustomerSegmentationService, VanAn.CoreHub.Services.CustomerSegmentationService>();

            // Core services

            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.IAccountingService, VanAn.CoreHub.Services.AccountingEntryService>();

            // NHẬP LIỆU & SỔ SÁCH P2 (#4, 2026-10-07): phiếu tay → JournalEntry (Sổ HKD/BCTC) + backfill
            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.Journal.IManualEntryJournalBridge, VanAn.CoreHub.Services.Journal.ManualEntryJournalBridge>();
            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.Journal.IBackfillJournalEntriesService, VanAn.CoreHub.Services.Journal.BackfillJournalEntriesService>();
            // SRS v1.2 W2 (2026-10-31): account map resolver + voucher numbering + attachments
            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.Journal.IAccountMapResolver, VanAn.CoreHub.Services.Journal.AccountMapResolver>();
            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.IVasFeatureFlagService, VanAn.CoreHub.Services.VasFeatureFlagService>();
            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.IVoucherNumberService, VanAn.CoreHub.Services.VoucherNumberService>();
            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.IAttachmentService, VanAn.CoreHub.Services.AttachmentService>();
            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.IInternalTransferService, VanAn.CoreHub.Services.InternalTransferService>();
            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.IBankAccountService, VanAn.CoreHub.Services.BankAccountService>();
            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.Purchase.IPurchaseReceiptService, VanAn.CoreHub.Services.Purchase.PurchaseReceiptService>();
            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.Journal.IAccountMapRuleService, VanAn.CoreHub.Services.Journal.AccountMapRuleService>();
            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.Reconcile.IReconciliationItemService, VanAn.CoreHub.Services.Reconcile.ReconciliationItemService>();
            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.Reconcile.IBankStatementService, VanAn.CoreHub.Services.Reconcile.BankStatementService>();

            _ = builder.Services.AddScoped<IHKDBookService, HKDBookService>();

            _ = builder.Services.AddScoped<IReversalService, ReversalService>();

            _ = builder.Services.AddScoped<IPeriodClosingService, PeriodClosingService>();

            _ = builder.Services.AddScoped<IAuditTrailService, AuditTrailService>();

            // Sprint 3 EXPANDED: async audit queue + background writer

            _ = builder.Services.AddSingleton<VanAn.CoreHub.Services.AuditLogQueue>();

            _ = builder.Services.AddHostedService<VanAn.CoreHub.Services.AuditLogBackgroundWriter>();

            // P3 FIX: Register missing services referenced by Gateway controllers

            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.IBuildService, VanAn.CoreHub.Services.BuildService>();

            _ = builder.Services.AddScoped<VanAn.Shared.Services.IKitchenService, VanAn.CoreHub.Services.KitchenService>();

            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.IOrderService, VanAn.CoreHub.Services.OrderService>();

            // Section 5 fix (2026-09-16): OrdersController injects IOrderWorkflowService for unified

            // state-machine transitions (PUT /api/orders/{id}/status). Without this registration, DI

            // resolution throws InvalidOperationException → UnifiedErrorHandler returns 400 for ALL

            // OrdersController endpoints. ShopERP Program.cs line 216 already registers this; Gateway was missing it.

            _ = builder.Services.AddScoped<VanAn.Shared.Services.IOrderWorkflowService, VanAn.CoreHub.Services.OrderWorkflowService>();

            // W2-T6: Shop feature toggle settings — needed by OrderService.ConfirmPaymentAsync for accounting bypass

            _ = builder.Services.AddScoped<VanAn.Shared.Services.IShopFeatureSettingsService, VanAn.CoreHub.Services.ShopFeatureSettingsService>();
            // CAFE TAKE-AWAY W3-1 (D1): mã lấy đồ — counter per-tenant per-day (application layer)
            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.IPickupCodeService, VanAn.CoreHub.Services.PickupCodeService>();

            // LIVESTREAM (SRS G3): control-plane phiên live — key hash, MediaMTX hooks, metering-ready
            _ = builder.Services.Configure<VanAn.CoreHub.Services.LivestreamOptions>(
                builder.Configuration.GetSection(VanAn.CoreHub.Services.LivestreamOptions.SectionName));
            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.ILivestreamService, VanAn.CoreHub.Services.LivestreamService>();
            // PU2: live→push trigger — notify tạo scope riêng (fire-and-forget từ webhook).
            // PushNotificationService chỉ đăng ký khi VAPID có cấu hình — thiếu → notify skip gửi.
            _ = builder.Services.AddScoped<VanAn.CoreHub.Domain.Repositories.IPushSubscriptionRepository,
                VanAn.CoreHub.Infrastructure.Repositories.PushSubscriptionRepository>();
            if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("VAPID_PRIVATE_KEY"))
                || !string.IsNullOrEmpty(builder.Configuration["PushNotifications:VapidPrivateKey"]))
            {
                _ = builder.Services.AddScoped<VanAn.CoreHub.Services.PushNotificationService>();
            }
            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.ILiveNotifyService, VanAn.CoreHub.Services.LiveNotifyService>();
            // LIVESTREAM W3: live chat ring buffer — Singleton (shared state xuyên requests)
            _ = builder.Services.AddSingleton<VanAn.CoreHub.Services.ILiveChatService, VanAn.CoreHub.Services.LiveChatService>();
            // LIVESTREAM W4: watchdog — phiên Live >3h không unpublish → auto-end + chốt phí
            _ = builder.Services.AddHostedService<VanAn.CoreHub.Services.LivestreamWatchdogService>();

            _ = builder.Services.AddHttpClient<VanAn.CoreHub.Services.IShopInstanceService, VanAn.CoreHub.Services.ShopInstanceService>();

            // Edge-Cell S2-9 (2026-12-06): cell fleet registry service (DbContext + HttpClient for tunnel probe)
            _ = builder.Services.AddHttpClient<VanAn.CoreHub.Services.ICellFleetService, VanAn.CoreHub.Services.CellFleetService>();

            // PA-10 (FR-9): receipt↔voucher reconcile map sau WAN heal.
            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.ICellReceiptReconcileService,
                VanAn.CoreHub.Services.CellReceiptReconcileService>();

            // KhachLink Multi-Profile R1: KhachLink instance management (no HttpClient needed — DbContext only)

            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.IKhachLinkInstanceService, VanAn.CoreHub.Services.KhachLinkInstanceService>();
            // Instance Feature Gate (2026-11-27): X-KhachLink-Domain → NavFlags kill-switch over tenant flags.
            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.IInstanceFeatureGate, VanAn.CoreHub.Services.InstanceFeatureGate>();

            // Domain Reseller R1: GoDaddy registrar service (HttpClient internally — no IHttpClientFactory needed for v1 MVP)

            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.DomainRegistrar.IDomainRegistrarService, VanAn.CoreHub.Services.DomainRegistrar.GodaddyRegistrarService>();

            // Domain Reseller R1: TenantDomain management service (DbContext only)

            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.ITenantDomainService, VanAn.CoreHub.Services.TenantDomainService>();

            // VA-FI-MVP2 (2026-08-21): Financial Intelligence — BusinessProfile service + repository

            _ = builder.Services.AddScoped<VanAn.CoreHub.Repositories.IBusinessProfileRepository, VanAn.CoreHub.Repositories.BusinessProfileRepository>();

            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.FinancialIntelligence.IBusinessProfileService, VanAn.CoreHub.Services.FinancialIntelligence.BusinessProfileService>();

            // VA-FI-MVP2 Phase 2: Calculation services (2026-08-21) — pure deterministic, Trust Level 1.

            // Prerequisites: IncomeStatementService + AccountChartService (consumed by BreakEven/ProfitSummary/TargetProfit).

            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.IIncomeStatementService, VanAn.CoreHub.Services.IncomeStatementService>();

            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.IAccountChartService, VanAn.CoreHub.Services.AccountChartService>();

            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.FinancialIntelligence.IProfitSummaryService, VanAn.CoreHub.Services.FinancialIntelligence.ProfitSummaryService>();

            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.FinancialIntelligence.IBreakEvenAnalysisService, VanAn.CoreHub.Services.FinancialIntelligence.BreakEvenAnalysisService>();

            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.FinancialIntelligence.IUnitEconomicsService, VanAn.CoreHub.Services.FinancialIntelligence.UnitEconomicsService>();

            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.FinancialIntelligence.ITargetProfitService, VanAn.CoreHub.Services.FinancialIntelligence.TargetProfitService>();

            // VA-FI-MVP2 Bug 3 fix (2026-08-22): ShopERP product catalog HTTP bridge.

            // Fetches products from ShopERP SQLite (Option C Phase 3 — Gateway PG Products empty).

            // Used by UnitEconomicsService + BreakEvenAnalysisService.AnalyzeMultiProductAsync.

            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.FinancialIntelligence.IShopErpProductCatalogService, VanAn.Gateway.Services.ShopErpProductCatalogService>();

            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.IProviderManager, VanAn.CoreHub.Services.ProviderManager>();

            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.IExcelExportService, VanAn.CoreHub.Services.ExcelExportService>();

            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.Orchestration.IWebhookService, VanAn.CoreHub.Services.Orchestration.WebhookService>();

            _ = builder.Services.AddScoped<VanAn.Shared.Services.IInventoryService, VanAn.CoreHub.Services.InventoryService>();

            // Calc engine (Wave 3 wiring replicated for Gateway in-process host)

            // Dependency order: IFormulaEngine -> IPreAggregationService -> IDataProvider

            // -> IBookResultCache -> TemplateFactory (concrete) -> IHKDBookGenerationService

            // Lazy<IFormulaEngine> breaks circular dependency: FormulaEngine -> DataProvider

            // -> PreAggregation -> FormulaEngine (SmartPreAggregationService uses Lazy<IFormulaEngine>)

            _ = builder.Services.AddScoped<Lazy<VanAn.CoreHub.Services.Formula.IFormulaEngine>>(

                sp => new Lazy<VanAn.CoreHub.Services.Formula.IFormulaEngine>(() => sp.GetRequiredService<VanAn.CoreHub.Services.Formula.IFormulaEngine>()));

            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.Formula.IFormulaEngine, VanAn.CoreHub.Services.Formula.ProductionFormulaEngine>();

            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.PreAggregation.IPreAggregationService, VanAn.CoreHub.Services.PreAggregation.SmartPreAggregationService>();

            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.Data.IDataProvider, VanAn.CoreHub.Services.Data.ScopedDataProvider>();

            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.Cache.IBookResultCache, VanAn.CoreHub.Services.Cache.BookResultCache>();

            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.Template.TemplateFactory>();

            // BUG-B6-2: Lazy<TemplateFactory> cho SmartPreAggregationService (vòng lặp
            // PreAgg → Factory → DataProvider → PreAgg — cùng pattern Lazy<IFormulaEngine>).
            _ = builder.Services.AddScoped<Lazy<VanAn.CoreHub.Services.Template.TemplateFactory>>(
                sp => new Lazy<VanAn.CoreHub.Services.Template.TemplateFactory>(() => sp.GetRequiredService<VanAn.CoreHub.Services.Template.TemplateFactory>()));

            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.Template.IHKDBookGenerationService, VanAn.CoreHub.Services.Template.HKDBookGenerationService>();
            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.IDnsnBookService, VanAn.CoreHub.Services.DnsnBookService>();



            // W-1-T5 (S4, S5): Register NATS subscribers for SQLite→PostgreSQL sync flow

            // DataSyncSubscriber: subscribes vanan.shoperp.> → writes Order/Customer status to PostgreSQL

            // Runs in Gateway scope (has VanAnDbContext = PostgreSQL).

            // Degraded mode: if NATS unavailable, services log warning and skip events.

            // Settlement Batch-2 (TC-05, Q2 approved 2026-09-22): SimpleAccountingEventHandler
            // RETIRED — it wrote duplicate gross-amount revenue entries to PG per OrderCompleted
            // (no dedup, no period guard). Authoritative path: OrderService.GenerateAccountingEntriesAsync
            // (payment-confirm, net 511/3331/632) + WalletService COD/external-payment trigger.

            _ = builder.Services.AddHostedService<VanAn.Gateway.Services.DataSyncSubscriber>();
            _ = builder.Services.AddHostedService<VanAn.Gateway.Services.Priority.PriorityBookingAutoCheckinWorker>(); // PR6B CI-A



            // Phase 3.5: EInvoiceSyncSubscriber — subscribes vanan.shoperp.einvoice.synced.>

            // ShopERP publishes e-invoice result after submission → this subscriber updates PG ElectronicInvoice table.

            _ = builder.Services.AddHostedService<VanAn.Gateway.Services.EInvoiceSyncSubscriber>();



            // Sync: Register Outbox + NatsSyncWorker for Gateway→ShopERP sync (PostgreSQL → NATS → SQLite)

            // Gateway writes orders to PostgreSQL; Outbox event is enqueued by OrderService.CreateOrderFromCommandAsync.

            // NatsSyncWorker polls Outbox (PostgreSQL) and publishes to NATS → ShopERP subscriber syncs to SQLite.

            // RC-2 fix: Gateway publishes with prefix "cloud" (vanan.cloud.*) to distinguish from

            // ShopERP's SQLite→PG direction (vanan.shoperp.*). ShopERP OrderSyncSubscriber listens to vanan.cloud.*.

            _ = builder.Services.AddSingleton<INatsEventPublisher, NatsEventPublisher>();

            _ = builder.Services.AddScoped<IOutboxRepository, OutboxRepository>();

            // PR1A (VanAn Priority): consent engine + sharing grants — PG-only/platform-level.
            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.Priority.IConsentService, VanAn.CoreHub.Services.Priority.ConsentService>();
            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.Priority.ISharingGrantService, VanAn.CoreHub.Services.Priority.SharingGrantService>();

            // PR1D (VanAn Priority): opt-in flags + onboarding orchestration over PR1A services.
            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.Priority.IPriorityOnboardingService, VanAn.CoreHub.Services.Priority.PriorityOnboardingService>();
            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.Priority.IPriorityMechanismGate, VanAn.CoreHub.Services.Priority.PriorityMechanismGate>(); // PR6A

            // PR1B (VanAn Priority): consent enforcement — fail-closed decisions, short-TTL
            // decision cache, NATS invalidation subscriber. Internal surface only;
            // legacy customer endpoints are untouched.
            _ = builder.Services.AddSingleton<VanAn.Gateway.Services.Priority.PriorityAccessDecisionCache>();
            _ = builder.Services.AddSingleton<VanAn.Gateway.Services.Priority.IMinorRestrictionPolicy, VanAn.Gateway.Services.Priority.NullMinorRestrictionPolicy>();
            _ = builder.Services.AddScoped<VanAn.Gateway.Services.Priority.IPriorityConsentEnforcementService, VanAn.Gateway.Services.Priority.PriorityConsentEnforcementService>();
            _ = builder.Services.AddHostedService<VanAn.Gateway.Services.Priority.PriorityConsentInvalidationSubscriber>();
            // PR2B (task card §4.4): owner notification center audit trail — consume
            // vanan.shoperp.priority.check.in.completed → TenantNotification (category
            // Priority=11), dedup via ProcessedSyncEvent, body không PII.
            _ = builder.Services.AddHostedService<VanAn.Gateway.Services.Priority.PriorityCheckInNotificationSubscriber>();
            _ = builder.Services.AddHostedService<VanAn.Gateway.Services.Priority.PriorityCreditBurnSubscriber>();
            _ = builder.Services.AddHostedService<VanAn.Gateway.Services.Priority.PriorityCreditExpiryWorker>();

            // PR2D (VanAn Priority service fee): resolve config từ PG replica (up-sync từ
            // ShopERP canonical qua vanan.shoperp.priority.config.changed). Consumed by
            // OrderService checkout + PublicOrdersController fee-preview.
            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.Priority.ITenantPriorityConfigService, VanAn.CoreHub.Services.Priority.TenantPriorityConfigService>();

            // PR2A (VanAn Priority): check-in orchestration — eligibility gate
            // (tenant flag + opt-in/mode + consent Presence) + multi-VPS routing
            // tới ShopERP internal endpoint. Dùng chung cho public API + booking hook.
            _ = builder.Services.AddScoped<VanAn.Gateway.Services.Priority.IPrioritySessionGatewayService, VanAn.Gateway.Services.Priority.PrioritySessionGatewayService>();
            _ = builder.Services.AddScoped<VanAn.Gateway.Services.Priority.IPriorityOrderSessionResolver, VanAn.Gateway.Services.Priority.PriorityOrderSessionResolver>();
            // PR2C: hub experience + presentation-pass orchestration.
            _ = builder.Services.AddScoped<VanAn.Gateway.Services.Priority.IPriorityExperienceGatewayService, VanAn.Gateway.Services.Priority.PriorityExperienceGatewayService>();

            // PR3B (VanAn Priority membership): subscription lifecycle — customer-global
            // (Customer × global level). Payment link qua pipeline Tingee hiện có
            // (platform-level config TenantId.Empty); renewal job hourly + reminder
            // T-7/T-3/T-1 + grace + downgrade. Kill switch: config
            // PrioritySubscription:RenewalJobEnabled + toggle "PrioritySubscriptionRenewalJob".
            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.Priority.IPriorityPaymentLinkService, VanAn.CoreHub.Services.Priority.PriorityPaymentLinkService>();
            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.Priority.IPrioritySubscriptionService, VanAn.CoreHub.Services.Priority.PrioritySubscriptionService>();
            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.Priority.IPriorityGiftService, VanAn.CoreHub.Services.Priority.PriorityGiftService>();
            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.Priority.IPriorityGiftPaymentLinkService, VanAn.CoreHub.Services.Priority.PriorityGiftPaymentLinkService>();
            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.Priority.IPriorityCreditWalletService, VanAn.CoreHub.Services.Priority.PriorityCreditWalletService>();
            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.Priority.PriorityCreditExpiryNoticeService>(); // M1: T-2h vé expiry notice
            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.Priority.IPriorityGrantService, VanAn.CoreHub.Services.Priority.PriorityGrantService>();
            _ = builder.Services.AddSingleton<VanAn.Gateway.Services.Priority.StaffCheckinRateLimiter>();
            _ = builder.Services.AddScoped<VanAn.Gateway.Services.Priority.IPriorityStaffCheckinService, VanAn.Gateway.Services.Priority.PriorityStaffCheckinService>();
            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.Priority.PriorityCheckinBurnService>();

            // PR4B: guidance consent gate — Gateway-authoritative check (PR1B purposes)
            // cho internal endpoint; AI assist opt-in qua TenantAiForwarder priority caller.
            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.Priority.IPriorityGuidanceConsentService, VanAn.CoreHub.Services.Priority.PriorityGuidanceConsentService>();

            // PR4A (concierge call grants): server-issued grants + ShopERP route forward +
            // revocation consumer (session.ended + consent.revoked). Fail-closed everywhere.
            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.Priority.IPriorityConciergeCallService, VanAn.CoreHub.Services.Priority.PriorityConciergeCallService>();
            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.Priority.IPriorityShopInternalClient, VanAn.Gateway.Services.Priority.PriorityConciergeShopClient>();
            _ = builder.Services.AddSingleton<VanAn.Gateway.Services.Priority.PriorityConciergeRateLimiter>();
            _ = builder.Services.AddHostedService<VanAn.Gateway.Services.Priority.PriorityConciergeGrantRevocationSubscriber>();
            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.Priority.PrioritySubscriptionRenewalService>();
            _ = builder.Services.AddHostedService<VanAn.CoreHub.Services.Priority.PrioritySubscriptionRenewalJob>();

            // PR1C (VanAn Priority): privacy rights service + access audit + erasure planner.
            // The restriction service + audit recorder are consumed OPTIONALLY by PR1B
            // enforcement (hide flags = additional restriction; shared-profile access audit).
            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.Privacy.IDataAccessAuditRecorder, VanAn.CoreHub.Services.Privacy.DataAccessAuditRecorder>();
            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.Privacy.IPrivacyErasurePlanner, VanAn.CoreHub.Services.Privacy.PrivacyErasurePlanner>();
            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.Privacy.ICustomerPrivacyRestrictionService, VanAn.CoreHub.Services.Privacy.CustomerPrivacyRestrictionService>();
            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.Privacy.IPrivacyRightsService, VanAn.CoreHub.Services.Privacy.PrivacyRightsService>();
            // PR1C §7: DataAccessAudit retention purge — DRY-RUN until SystemSetting
            // PrivacyRetentionWorker_Enabled="true"; window via PrivacyAuditRetentionDays (730d).
            _ = builder.Services.AddHostedService<VanAn.CoreHub.Services.Privacy.PrivacyDataRetentionWorker>();

            // PR5A (VanAn Priority): Credentials & Issuers — issuer registry, vault/HTX-derived
            // credentials, one-time presentations (Consent + DataAccessAudit), and reconciliation worker.
            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.Credentials.ICredentialIssuerService, VanAn.CoreHub.Services.Credentials.CredentialIssuerService>();
            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.Credentials.ICustomerCredentialService, VanAn.CoreHub.Services.Credentials.CustomerCredentialService>();
            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.Credentials.ICredentialPresentationService, VanAn.CoreHub.Services.Credentials.CredentialPresentationService>();
            _ = builder.Services.AddHostedService<VanAn.CoreHub.Services.Credentials.CredentialReconciliationWorker>();

            // PR5B (VanAn Priority): HTX + Partner Expansion — regional PartnerNetwork governance,
            // tenant trust-policy resolution, and post-onboarding partner completion.
            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.PartnerNetworks.IPartnerNetworkService, VanAn.CoreHub.Services.PartnerNetworks.PartnerNetworkService>();
            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.PartnerNetworks.IPartnerNetworkTrustService, VanAn.CoreHub.Services.PartnerNetworks.PartnerNetworkTrustService>();
            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.Registrations.IPartnerOnboardingCompletionService, VanAn.CoreHub.Services.Registrations.PartnerOnboardingCompletionService>();

            // BCT Compliance G1: tenant legal profile + storefront legal pages.
            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.Compliance.ITenantLegalComplianceService, VanAn.CoreHub.Services.Compliance.TenantLegalComplianceService>();

            _ = builder.Services.AddHostedService<NatsSyncWorker>();



            // CC-S4 (Sprint 4 v1.2): Background jobs for risk scoring cooling period + held timeout

            _ = builder.Services.AddHostedService<VanAn.CoreHub.Services.CoolingPeriodJob>();

            _ = builder.Services.AddHostedService<VanAn.CoreHub.Services.HeldTimeoutJob>();

            // COD risk control (G2): hourly — flag + suspend shipper quá hạn nộp COD
            _ = builder.Services.AddHostedService<VanAn.CoreHub.Services.RemittanceSlaJob>();



            // VALCN v2.0 Phase 3: Loyalty budget reset jobs (Gateway — PG is source of truth for LoyaltyTenantConfigs)

            _ = builder.Services.AddHostedService<VanAn.CoreHub.Services.LoyaltyBudgetDailyResetJob>();

            _ = builder.Services.AddHostedService<VanAn.CoreHub.Services.LoyaltyBudgetMonthlyResetJob>();

            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.ILoyaltyBudgetService, VanAn.CoreHub.Services.LoyaltyBudgetService>();



            // Loyalty rewards repository + service — required by RefundOrchestrationService (Phase 4)

            // and by LoyaltyRewardsService itself for SubtractPointsAsync reversal path.

            _ = builder.Services.AddScoped<VanAn.CoreHub.Repositories.ILoyaltyRewardsRepository, VanAn.CoreHub.Infrastructure.Repositories.LoyaltyRewardsRepository>();

            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.ILoyaltyRewardsService, VanAn.CoreHub.Services.LoyaltyRewardsService>();

            // Loyalty Points Integrity (Batch 2, T1.2): PG ledger — single source of truth for

            // loyalty award/spend/refund/reversal (OrderWorkflowService + RefundOrchestrationService

            // + InternalLoyaltyController). Emergency rollback: feature flag LoyaltyLedgerV2.

            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.ILoyaltyPointLedgerService, VanAn.CoreHub.Services.LoyaltyPointLedgerService>();

            // Loyalty Points Integrity (Batch 1): unified PG→SQLite mirror sync publisher.

            // Used by LoyaltyRewardsService (Silo) + AllianceWalletService (Alliance) — publishes

            // vanan.cloud.loyalty.changed.{deviceId} (+ Outbox routing key) → ShopERP LoyaltySyncSubscriber.

            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.LoyaltyBalanceSyncPublisher>();



            // VALCN v2.0 Phase 4: Refund orchestration (4-step reversal on cancel — feature-flagged, default OFF)

            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.IRefundOrchestrationService, VanAn.CoreHub.Services.RefundOrchestrationService>();



            // VALCN v2.0 Phase 7: Network dashboard (cross-tenant aggregate metrics — read-only, 10-min cache)

            _ = builder.Services.AddScoped<VanAn.CoreHub.Services.INetworkDashboardService, VanAn.CoreHub.Services.NetworkDashboardService>();



            // REQ-1.2: Background service toggle — runtime on/off via SystemSetting (PG) + admin UI

            _ = builder.Services.AddSingleton<CoreHub.Services.IBackgroundServiceToggleService, CoreHub.Services.BackgroundServiceToggleService>();



            // VALCN v2.0 Phase 1: Feature flag toggle — default OFF (existing behavior preserved)

            _ = builder.Services.AddSingleton<CoreHub.Services.IFeatureFlagService, CoreHub.Services.FeatureFlagService>();



            // OCR Hub S2: OCR engine config — default Tesseract (backward compat)

            _ = builder.Services.AddSingleton<CoreHub.Services.IOcrConfigService, CoreHub.Services.OcrConfigService>();



            _ = builder.Services.AddScoped<CoreHub.Services.IOrderService, CoreHub.Services.OrderService>();



            // W0-T3: Register IOrderNotificationService (SignalR broadcast abstraction)

            // Implemented in Gateway using IHubContext<OrderHub> — CoreHub stays pure class library.

            _ = builder.Services.AddScoped<VanAn.CoreHub.Interfaces.IOrderNotificationService, VanAn.Gateway.Services.OrderNotificationService>();



            // Wave 14: Build HmacSigningOptions from configuration

            var hmacOptions = new VanAn.Gateway.Middleware.HmacSigningOptions();

            var protectedPaths = builder.Configuration

                .GetSection("HmacSigning:ProtectedPaths")

                .Get<string[]>() ?? [];

            hmacOptions.ProtectedPaths = protectedPaths.Select(p => new PathString(p)).ToList();

            _ = builder.Services.AddSingleton(hmacOptions);



            // Dynamic CORS: static origins from config + dynamic from KhachLinkInstance registry.

            // DynamicCorsService (Singleton) reads IMemoryCache only — no DB call in CORS callback.

            // DynamicCorsCacheHostedService pre-warms cache on startup + every 5 min.

            // No BuildServiceProvider() — uses host container's IDynamicCorsService (Singleton, safe from root).

            _ = builder.Services.AddSingleton<IDynamicCorsService, DynamicCorsService>();

            _ = builder.Services.AddHostedService<DynamicCorsCacheHostedService>();

            // I5-P2: platform corpus sync → vanan-ai ProductKnowledge (PlatformTenant).
            _ = builder.Services.AddHostedService<VanAn.Gateway.Services.PlatformCorpusSyncWorker>();



            // Capture IServiceProvider — set after builder.Build() (line below).

            // The lambda is executed per-request (not at registration), so late binding is safe.

            IServiceProvider? rootProvider = null;

            _ = builder.Services.AddCors(options =>

            {

                options.AddPolicy("DynamicCors", policy =>

                {

                    policy.SetIsOriginAllowed(origin =>

                    {

                        // rootProvider is set immediately after builder.Build() (line 440).

                        // First request arrives after app.Run() — rootProvider is never null at request time.

                        var corsService = rootProvider!.GetRequiredService<IDynamicCorsService>();

                        return corsService.IsOriginAllowed(origin);

                    })

                    .AllowAnyMethod()

                    .AllowAnyHeader()

                    // #134-fix: Short preflight cache (60s) so deactivation of KhachLink

                    // instances takes effect faster. Default browser preflight cache is

                    // 5 min (Chrome) which delays enforcement of disabled instances.

                    .SetPreflightMaxAge(TimeSpan.FromSeconds(60));

                    // NO AllowCredentials — KhachLink WASM uses JWT Bearer, not cookies.

                });

            });



            // #130: Increase Kestrel max request body size for photo upload (default 30MB, explicit for clarity)

            builder.WebHost.ConfigureKestrel(options =>

            {

                options.Limits.MaxRequestBodySize = 10_000_000; // 10MB

            });



            WebApplication app = builder.Build();

            // FR-2: emitted post-Build because static Serilog Log.Logger is silent before host wiring.
            app.Logger.LogInformation("ACCOUNTING TARGET = {AccountingTarget} (Gateway; business target {BusinessTarget})", accountingTarget, businessTarget);
            if (accountingTargetsSameDatabase)
            {
                app.Logger.LogError("ACCOUNTING TARGET misconfigured: accounting resolves to the business/mono database after T3 cutoff (2026-12-02). Set ACCOUNTING_REMOTE_HOST / ConnectionStrings__AccountingConnection to the dedicated accounting PostgreSQL VM.");
            }

            rootProvider = app.Services;  // Late-bind for DynamicCors SetIsOriginAllowed lambda



            // 2026-09-21 FIX: Wire the DI DataProtection provider (persistent key ring) into the

            // static accessor used by EF Core EncryptedStringConverter (Customer.PhoneNumber/Email).

            // Without this the accessor falls back to an EPHEMERAL provider → keys rotate per restart.

            VanAn.CoreHub.Infrastructure.DataProtection.DataProtectionProviderAccessor.Initialize(

                app.Services.GetRequiredService<Microsoft.AspNetCore.DataProtection.IDataProtectionProvider>());

            // PHONE-HASH: key tu config Security:PhoneHashKey (env Security__PhoneHashKey).
            // Vang -> dev fallback deterministic (production PHAI set).
            var phoneHashKey = app.Configuration["Security:PhoneHashKey"];
            if (!string.IsNullOrWhiteSpace(phoneHashKey))
                VanAn.CoreHub.Infrastructure.Security.PhoneHashAccessor.Initialize(phoneHashKey);



            try

            {

                Log.Information("🚀 Starting Vạn An Gateway Service...");



                // Apply PostgreSQL migrations on Gateway startup (production).

                // The Gateway uses VanAnDbContext (PG) for Tenants, Orders, Accounting, etc.

                // Previously relied on ShopERP to apply PG migrations — but if the Gateway starts

                // before ShopERP (or ShopERP is on an older version), PG is missing new columns

                // (e.g., TenantSettings_LegalForm/NavColor) and all Tenant queries fail with 500.

                // Fix #101: Gateway applies its own PG migrations on startup.

                if (!connectionString.StartsWith("Data Source=", StringComparison.OrdinalIgnoreCase))

                {

                    try

                    {

                        using var migrateScope = app.Services.CreateScope();

                        var vanAnDb = migrateScope.ServiceProvider.GetRequiredService<VanAn.CoreHub.Infrastructure.VanAnDbContext>();

                        await vanAnDb.Database.MigrateAsync();

                        // PHONE-HASH backfill: rows cu null hash -> recompute (idempotent).
                        await VanAn.CoreHub.Infrastructure.Security.CustomerPhoneHashBackfill.RunAsync(
                            vanAnDb, app.Logger);

                        Log.Information("PostgreSQL database migrated (Gateway)");



                        // T3 (Option C): migrate the accounting database ONLY when the split is active

                        // (AccountingConnection configured AND different from the business connection).

                        // In mono-DB transition state the business migration above already covers all tables —

                        // running InitialAccounting there would fail on existing tables.

                        string? accountingConn = builder.Configuration.GetConnectionString("AccountingConnection");

                        string? businessConn = builder.Configuration.GetConnectionString("DefaultConnection");

                        bool accountingSplitActive = !string.IsNullOrWhiteSpace(accountingConn)

                            && !string.Equals(accountingConn, businessConn, StringComparison.OrdinalIgnoreCase);

                        if (accountingSplitActive)

                        {

                            var accountingDb = migrateScope.ServiceProvider.GetRequiredService<VanAn.CoreHub.Infrastructure.AccountingDbContext>();

                            await accountingDb.Database.MigrateAsync();

                            Log.Information("Accounting database migrated (Gateway) — split active");

                        }



                        // Order sync seed: ensure ShopInstance exists + tenants assigned.

                        // Without this, NATS routing key mismatch → orders never sync to ShopERP.

                        await SeedShopInstanceAndAssignTenantsAsync(migrateScope.ServiceProvider);

                        // TT 71/2024 (Q3 — 2026-10-01): backfill tenant HTX cũ (đã có HtxProfile active)
                        // → Type=HTX + AccountingStandard=TT71_2024. Idempotent (MarkAsHtx no-op khi đã HTX).

                        await BackfillHtxTenantTypesAsync(migrateScope.ServiceProvider);

                        // Issue #195 (2026-10-19): seed system default order-flow profiles
                        // (luồng bếp mặc định + booking Thanh toán→Hoàn thành). Idempotent.
                        try
                        {
                            var orderFlow = migrateScope.ServiceProvider
                                .GetRequiredService<VanAn.CoreHub.Services.OrderFlowService>();
                            await orderFlow.EnsureSystemDefaultsAsync();
                        }
                        catch (Exception flowSeedEx)
                        {
                            Log.Warning(flowSeedEx, "OrderFlow system defaults seed failed — builtin fallback applies");
                        }

                        // BR (BusinessRegistration): seed 23 mẫu platform templates — idempotent
                        // theo (Code,Version); endpoint templates/seed vẫn còn cho chạy tay.
                        try
                        {
                            var bizregDb = migrateScope.ServiceProvider
                                .GetRequiredService<VanAn.CoreHub.Infrastructure.IVanAnDbContext>();
                            var seeded = await VanAn.CoreHub.Services.BusinessRegistration
                                .BizRegTemplateCatalog.EnsureSeededAsync(bizregDb);
                            if (seeded > 0) Log.Information("BizReg templates seeded: {Count}", seeded);
                        }
                        catch (Exception bizregSeedEx)
                        {
                            Log.Warning(bizregSeedEx, "BizReg template seed failed — pack generate sẽ tự seed lại lần đầu");
                        }

                    }

                    catch (Exception migrateEx)

                    {

                        Log.Warning(migrateEx, "PostgreSQL migration skipped (may already be applied by ShopERP)");

                    }

                }



                // Local dev SQLite schema sync: ShopERP's migration creates AccountingEntries with

                // audit columns only (AccountingEntry DbSet removed from ShopERPDbContext per ADR-001).

                // Gateway uses VanAnDbContext which expects full business columns (AccountCode, Amount,

                // EntryType, etc.). On SQLite local dev, patch the missing columns via ALTER TABLE.

                // Production uses PostgreSQL where VanAnDbContext migrations create the full schema.

                if (connectionString.StartsWith("Data Source=", StringComparison.OrdinalIgnoreCase))

                {

                    try

                    {

                        await EnsureSqliteAccountingSchemaAsync(app.Services);

                    }

                    catch (Exception schemaEx)

                    {

                        Log.Warning(schemaEx, "SQLite schema patch skipped (table may not exist yet in test/dev)");

                    }

                }



                // Configure the HTTP request pipeline.

                if (app.Environment.IsDevelopment())

                {

                    _ = app.UseSwagger();

                    _ = app.UseSwaggerUI();

                }



                // Add unified error handling middleware

                _ = app.UseMiddleware<UnifiedErrorHandler>();



                // Wave 7: Enable HTTPS redirection only in Production

                if (!app.Environment.IsDevelopment())

                {

                    _ = app.UseHttpsRedirection();

                }



                // Forwarded headers for nginx reverse proxy (Docker networking)

                // F14: collection-initializer rỗng `KnownProxies = { }` là NO-OP —
                // phải Clear() thật thì XFF mới được trust. Không Clear → mọi request
                // có RemoteIp = nginx ingress container → rate limiter partition sai
                // (toàn hệ thống share chung 1 bucket). An toàn vì gateway không publish
                // port ra host — nginx là entry duy nhất, XFF do chính chain ta append.
                var forwardedHeaderOptions = new ForwardedHeadersOptions

                {

                    ForwardedHeaders = ForwardedHeaders.XForwardedFor |

                                       ForwardedHeaders.XForwardedProto |

                                       ForwardedHeaders.XForwardedHost

                };

                forwardedHeaderOptions.KnownProxies.Clear();

                forwardedHeaderOptions.KnownNetworks.Clear();

                _ = app.UseForwardedHeaders(forwardedHeaderOptions);



                _ = app.UseCors("DynamicCors");



                // Wave 1 Phase 2: Authentication & Authorization middleware

                _ = app.UseAuthentication();

                _ = app.UseAuthorization();



                // Phase 1 Scaling: Rate limiting middleware — must run after auth (so [EnableRateLimiting] attributes apply)

                // but before MapControllers (so endpoint policies are enforced).

                _ = app.UseRateLimiter();



                // Phase 1 Scaling: Response caching middleware — serves cached responses for [ResponseCache] endpoints.

                // Must run after auth (so authorized responses aren't cached for wrong users) but before MapControllers.

                _ = app.UseResponseCaching();



                // Wave 14: HMAC Request Signing — validate signatures on protected paths

                _ = app.UseMiddleware<VanAn.Gateway.Middleware.HmacSigningMiddleware>();



                // Add Localization Middleware

                _ = app.UseMiddleware<LocalizationMiddleware>();



                // W4 Fix: Map controllers BEFORE YARP so Gateway's own API endpoints

                // (OrdersController, VietQrController, etc.) take priority over the

                // YARP fallback catch-all route ({**catch-all} → khachlink-cluster).

                // Without this, /api/* requests get forwarded to KhachLink (HTML) instead

                // of being handled by Gateway controllers.

                _ = app.MapControllers();

                _ = app.MapHub<OrderHub>("/orderHub");

                _ = app.MapHub<KitchenHub>("/kitchenhub");

                // DEPRECATED — removal when 30d zero joins (comms-matrix card #3).
                // Telemetry: "LEGACY-HUB USAGE" log lines inside the hubs.
                _ = app.MapHub<LocationHub>("/hubs/location");

                // DEPRECATED — removal when 30d zero joins (comms-matrix card #3).
                _ = app.MapHub<ChatHub>("/hubs/chat");

                // Realtime Platform P3 (2026-09-17): subject-agnostic hubs. The order-specific hubs

                // above stay mapped — KhachLink builds that predate this still connect to them.

                _ = app.MapHub<MessagingHub>("/hubs/messaging");

                // LIVESTREAM W3: live chat read-only subscribe (guest OK — ghi qua HTTP POST)
                _ = app.MapHub<LiveChatHub>("/hubs/live-chat");

                _ = app.MapHub<TrackingHub>("/hubs/tracking");

                // Notification Hub (2026-10-15): /hubs/notifications — badge realtime owner + khách
                _ = app.MapHub<VanAn.Gateway.Hubs.NotificationsHub>("/hubs/notifications");

                // B1: edge agent (LAN capture) — outbound-only, per-agent key auth
                _ = app.MapHub<VanAn.Gateway.Hubs.ParkingEdgeHub>("/hubs/parking-edge");



                // Add YARP Reverse Proxy (after controllers so it only catches non-API routes)

                _ = app.MapReverseProxy();



                // Health check endpoint

                _ = app.MapGet("/health", () => Results.Ok(new { Status = "Healthy", Service = "VanAn Gateway", Timestamp = DateTime.UtcNow }));



                // Phase 1 Scaling: Detailed health check — returns PG connection count, memory usage, process info.

                // Used by monitoring (Phase 3 Prometheus) + capacity dashboard (Phase 2 admin UI).

                _ = app.MapGet("/health/detail", async (VanAnDbContext db) =>

                {

                    try

                    {

                        // PG connection count — should stay < 250 when 1000 tenant active (pool max 300)

                        var conn = db.Database.GetDbConnection();

                        await conn.OpenAsync();

                        using var cmd = conn.CreateCommand();

                        cmd.CommandText = "SELECT count(*) FROM pg_stat_activity";

                        var pgConnections = Convert.ToInt32(await cmd.ExecuteScalarAsync());

                        await conn.CloseAsync();



                        var process = System.Diagnostics.Process.GetCurrentProcess();

                        var memoryMb = process.WorkingSet64 / (1024 * 1024);



                        return Results.Ok(new

                        {

                            Status = "Healthy",

                            Service = "VanAn Gateway",

                            Timestamp = DateTime.UtcNow,

                            PostgresConnections = pgConnections,

                            PostgresPoolMax = 300,

                            MemoryMb = memoryMb,

                            MemoryLimitMb = 1024,

                            UptimeMinutes = (int)(DateTime.UtcNow - System.Diagnostics.Process.GetCurrentProcess().StartTime.ToUniversalTime()).TotalMinutes,

                            GcTotalMemoryMb = GC.GetTotalMemory(false) / (1024 * 1024),

                            Gen0Collections = GC.CollectionCount(0),

                            Gen1Collections = GC.CollectionCount(1),

                            Gen2Collections = GC.CollectionCount(2)

                        });

                    }

                    catch (Exception ex)

                    {

                        return Results.Problem(

                            title: "Health check failed",

                            detail: ex.Message,

                            statusCode: 503);

                    }

                });



                // ÉP CỨNG BINDING - Fix 404

                // Respect ASPNETCORE_URLS env (Docker: http://+:80). Fallback to 5001 for local dev.

                var aspUrls = Environment.GetEnvironmentVariable("ASPNETCORE_URLS");

                if (!string.IsNullOrEmpty(aspUrls))

                {

                    app.Run();

                }

                else

                {

                    app.Urls.Add("http://0.0.0.0:5001");

                    app.Run("http://0.0.0.0:5001");

                }

            }

            catch (Exception ex)

            {

                Log.Fatal(ex, "❌ Gateway Service terminated unexpectedly");

            }

            finally

            {

                Log.CloseAndFlush();

            }

        }



        /// <summary>

        /// SaaS W1: Validate Production configuration — fail fast if __REPLACE_* sentinels remain.

        /// </summary>

        private static void ValidateProductionConfig(ConfigurationManager configuration)

        {

            string? jwtSecret = configuration["Jwt:Secret"];

            if (string.IsNullOrWhiteSpace(jwtSecret) || jwtSecret.Contains("__REPLACE_", StringComparison.Ordinal))

            {

                throw new InvalidOperationException("Jwt:Secret is missing or still has __REPLACE_* sentinel. Set via Jwt__Secret env var.");

            }

            if (jwtSecret.Length < 32)

            {

                throw new InvalidOperationException("Jwt:Secret must be at least 32 characters for HS256 security.");

            }

        }



        /// <summary>

        /// Local dev SQLite schema patch: add missing business columns to AccountingEntries table.

        /// ShopERP's ShopERPDbContext migration creates AccountingEntries with audit columns only

        /// (AccountingEntry DbSet removed per ADR-001). Gateway's VanAnDbContext expects full

        /// business columns. This method patches the gap via ALTER TABLE ADD COLUMN (SQLite-safe,

        /// idempotent — checks PRAGMA table_info before adding).

        /// </summary>

        private static async Task EnsureSqliteAccountingSchemaAsync(IServiceProvider services)

        {

            using IServiceScope scope = services.CreateScope();

            VanAnDbContext context = scope.ServiceProvider.GetRequiredService<VanAnDbContext>();



            // Columns that VanAnDbContext expects but ShopERP's migration doesn't create.

            // SQLite ALTER TABLE ADD COLUMN is null-tolerant for existing rows.

            (string Name, string Type)[] requiredColumns =

            [

                ("Amount", "REAL NOT NULL DEFAULT 0"),

                ("EntryType", "INTEGER NOT NULL DEFAULT 0"),

                ("VatRate", "INTEGER NOT NULL DEFAULT 0"),

                ("AccountingBookType", "INTEGER NOT NULL DEFAULT 0"),

                ("PeriodYear", "INTEGER NOT NULL DEFAULT 2000"),

                ("PeriodMonth", "INTEGER NOT NULL DEFAULT 1"),

                ("ReversalEntryId", "TEXT"),

                ("Description", "TEXT NOT NULL DEFAULT ''"),

                ("AccountCode", "TEXT"),

                ("Vendor", "TEXT"),

                ("Category", "TEXT"),

                ("Reference", "TEXT"),

                ("IndustrySector", "INTEGER"),

            ];



            // Query existing columns

            var existingColumns = await context.Database.SqlQueryRaw<ColumnInfo>(

                "PRAGMA table_info(AccountingEntries)").ToListAsync();

            var existingNames = existingColumns.Select(c => c.Name).ToHashSet();



            int added = 0;

            foreach ((string name, string type) in requiredColumns)

            {

                if (!existingNames.Contains(name))

                {

                    await context.Database.ExecuteSqlRawAsync(

                        $"ALTER TABLE AccountingEntries ADD COLUMN {name} {type}");

                    added++;

                }

            }



            if (added > 0)

            {

                Log.Information("SQLite schema patch: added {Count} missing columns to AccountingEntries", added);

            }

        }



        private class ColumnInfo

        {

            public int Cid { get; set; }

            public string Name { get; set; } = string.Empty;

            public string Type { get; set; } = string.Empty;

            public int NotNull { get; set; }

            [Column("dflt_value")]

            public string? DfltValue { get; set; }

            public int Pk { get; set; }

        }



        /// <summary>

        /// Order sync seed: ensures all tenants are assigned to an active ShopInstance.

        ///

        /// Without this, NATS routing key is null → orders published to unrouted subject

        /// → ShopERP subscriber never receives them → orders don't appear in ShopERP UI.

        ///

        /// Logic:

        /// 1. If SEED_SHOP_INSTANCE_ID is set and no matching ShopInstance exists → auto-create it

        /// 2. Find target ShopInstance — prefer SEED_SHOP_INSTANCE_ID match, else first active

        /// 3. Assign all unassigned tenants to it

        /// 4. If SEED_SHOP_INSTANCE_ID is set, reassign tenants currently on a DIFFERENT ShopInstance

        ///    (handles config drift: tenants assigned to old ID after secret change)

        ///

        /// SEED_SHOP_INSTANCE_ID env var (optional): if set, auto-creates the ShopInstance if

        /// missing and reassigns all tenants to it. Otherwise, the first active ShopInstance is used.

        /// </summary>

        /// <summary>
        /// TT 71/2024 (Q3 — 2026-10-01): backfill tenant HTX cũ (đã có HtxProfile active) →
        /// Type=HTX + AccountingStandard=TT71_2024 (Chế độ kế toán HTX).
        /// Idempotent: MarkAsHtx() no-op khi tenant đã là HTX; chỉ đụng tenant có HtxProfile active.
        /// </summary>
        private static async Task BackfillHtxTenantTypesAsync(IServiceProvider serviceProvider)
        {
            try
            {
                using var scope = serviceProvider.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<VanAnDbContext>();

                // Tenants có HtxProfile active (Membership Infrastructure — marker "tenant là HTX").
                var htxTenantIds = await db.HtxProfiles
                    .IgnoreQueryFilters()
                    .Where(p => !p.IsDeleted)
                    .Select(p => p.TenantId.Value)
                    .ToListAsync();
                if (htxTenantIds.Count == 0)
                    return;

                // .Value trên TenantId VO không translate được trong Contains — lọc Type ở SQL,
                // membership check in-memory (Known Error #1 pattern).
                var candidates = await db.Tenants
                    .IgnoreQueryFilters()
                    .Where(t => t.Type != VanAn.Shared.Domain.TenantType.HTX)
                    .ToListAsync();
                var tenantsToFix = candidates.Where(t => htxTenantIds.Contains(t.Id.Value)).ToList();

                int updated = 0;
                foreach (var tenant in tenantsToFix)
                {
                    tenant.MarkAsHtx();
                    updated++;
                }

                if (updated > 0)
                {
                    await db.SaveChangesAsync();
                    Log.Information("TT71 backfill: {Count} tenant(s) marked HTX/TT71_2024 (HtxProfile active)", updated);
                }
            }
            catch (Exception backfillEx)
            {
                Log.Warning(backfillEx, "TT71 HTX backfill failed (non-fatal — HtxProfileService vẫn set Type khi tạo profile mới)");
            }
        }

        private static async Task SeedShopInstanceAndAssignTenantsAsync(IServiceProvider serviceProvider)

        {

            try

            {

                var db = serviceProvider.GetRequiredService<VanAnDbContext>();



                // 1. Parse SEED_SHOP_INSTANCE_ID (optional)

                Guid? preferredShopInstanceId = null;

                string? seedIdStr = Environment.GetEnvironmentVariable("SEED_SHOP_INSTANCE_ID");

                if (Guid.TryParse(seedIdStr, out Guid seedId) && seedId != Guid.Empty)

                {

                    preferredShopInstanceId = seedId;

                }



                // 2. If SEED_SHOP_INSTANCE_ID is set but ShopInstance doesn't exist → auto-create

                // VA-FI-MVP2 Bug 3 fix: use ShopERP:BaseUrl from config (not "http://localhost")

                // so Gateway-to-ShopERP HTTP forwarding works in multi-VPS deployments.

                var config = serviceProvider.GetRequiredService<Microsoft.Extensions.Configuration.IConfiguration>();

                string seedBaseUrl = Environment.GetEnvironmentVariable("ShopERP__BaseUrl")

                    ?? config["ShopERP:BaseUrl"]

                    ?? "http://shoperp:80/";

                if (preferredShopInstanceId.HasValue)

                {

                    bool exists = await db.ShopInstances

                        .IgnoreQueryFilters()

                        .AnyAsync(s => s.Id == preferredShopInstanceId.Value);

                    if (!exists)

                    {

                        var seedInstance = new ShopInstance(

                            baseUrl: seedBaseUrl,

                            label: $"Seeded {preferredShopInstanceId.Value.ToString()[..8]}",

                            maxTenants: 100);

                        // BaseEntity.Id has protected setter — use reflection to set the seed ID

                        // (seed operation, not domain business logic)

                        typeof(BaseEntity).GetProperty(nameof(BaseEntity.Id))!

                            .SetValue(seedInstance, preferredShopInstanceId.Value);

                        db.ShopInstances.Add(seedInstance);

                        await db.SaveChangesAsync();

                        Log.Information("SeedShopInstance: auto-created ShopInstance {Id} (label={Label}, baseUrl={BaseUrl})",

                            seedInstance.Id, seedInstance.Label, seedInstance.BaseUrl);

                    }

                }



                // 2b. Fix existing ShopInstances with "http://localhost" BaseUrl (config drift from

                // pre-fix seed code). Update to current ShopERP:BaseUrl so HTTP forwarding works.

                var localhostInstances = await db.ShopInstances

                    .IgnoreQueryFilters()

                    .Where(s => s.BaseUrl == "http://localhost")

                    .ToListAsync();

                if (localhostInstances.Count > 0)

                {

                    foreach (var inst in localhostInstances)

                    {

                        typeof(ShopInstance).GetProperty(nameof(ShopInstance.BaseUrl))!

                            .SetValue(inst, seedBaseUrl);

                    }

                    await db.SaveChangesAsync();

                    Log.Information("SeedShopInstance: updated {Count} ShopInstance(s) with localhost BaseUrl → {BaseUrl}",

                        localhostInstances.Count, seedBaseUrl);

                }



                // 3. Find target ShopInstance — prefer SEED_SHOP_INSTANCE_ID match, else first active

                var shopInstances = await db.ShopInstances

                    .IgnoreQueryFilters()

                    .Where(s => s.IsActive)

                    .ToListAsync();



                ShopInstance? targetInstance = preferredShopInstanceId.HasValue

                    ? shopInstances.FirstOrDefault(s => s.Id == preferredShopInstanceId.Value)

                    : null;

                targetInstance ??= shopInstances.FirstOrDefault();



                if (targetInstance == null)

                {

                    Log.Warning("SeedShopInstance: no active ShopInstance found — tenants cannot be assigned. " +

                                "Create a ShopInstance via POST /api/v1/shop-instances");

                    return;

                }



                // 4. Assign unassigned tenants + reassign tenants on a DIFFERENT ShopInstance (config drift fix)

                var tenantsToAssign = await db.Tenants

                    .IgnoreQueryFilters()

                    .Where(t => t.ShopInstanceId == null || t.ShopInstanceId != targetInstance.Id)

                    .ToListAsync();



                if (tenantsToAssign.Count > 0)

                {

                    int unassignedCount = tenantsToAssign.Count(t => t.ShopInstanceId == null);

                    int reassignedCount = tenantsToAssign.Count - unassignedCount;

                    foreach (var tenant in tenantsToAssign)

                    {

                        tenant.AssignToShopInstance(targetInstance.Id);

                    }

                    await db.SaveChangesAsync();

                    Log.Information("SeedShopInstance: assigned {Unassigned} new + reassigned {Reassigned} drifted tenant(s) to ShopInstance {Id} ({Label})",

                        unassignedCount, reassignedCount, targetInstance.Id, targetInstance.Label);

                }

                else

                {

                    Log.Debug("SeedShopInstance: all tenants already assigned to ShopInstance {Id}", targetInstance.Id);

                }



                // #121.2: Seed default coordinates for tenants without lat/lng (test data).

                // Default: HCM District 7 (10.7326, 106.7196) — enables Store Finder distance display.

                var tenantsWithoutCoords = await db.Tenants

                    .IgnoreQueryFilters()

                    .Where(t => t.Settings != null && t.Settings.Latitude == null && t.Settings.Longitude == null)

                    .ToListAsync();



                if (tenantsWithoutCoords.Count > 0)

                {

                    // Spread tenants slightly around default point so distances differ

                    double baseLat = 10.7326, baseLng = 106.7196;

                    // Tenant + TenantSettings both have private setters — use reflection (seed operation, not domain logic)

                    var settingsProp = typeof(VanAn.Shared.Domain.Aggregates.TenantAggregate.Tenant)

                        .GetProperty(nameof(VanAn.Shared.Domain.Aggregates.TenantAggregate.Tenant.Settings))!;

                    for (int i = 0; i < tenantsWithoutCoords.Count; i++)

                    {

                        var t = tenantsWithoutCoords[i];

                        double offset = i * 0.005; // ~500m per tenant

                        var newSettings = t.Settings!.WithCoordinates(baseLat + offset, baseLng + offset);

                        settingsProp.SetValue(t, newSettings);

                    }

                    await db.SaveChangesAsync();

                    Log.Information("SeedCoords: set default coordinates for {Count} tenant(s) (HCM D7 area)", tenantsWithoutCoords.Count);

                }

            }

            catch (Exception ex)

            {

                Log.Warning(ex, "SeedShopInstance: failed — order sync may not work until tenants are assigned manually");

            }

        }

    }



    public partial class Program { }

}

