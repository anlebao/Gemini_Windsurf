using Microsoft.AspNetCore.DataProtection;
using VanAn.Directory.Components;
using VanAn.Directory.Services;
using VanAn.UI.Platform.Core.Interfaces;
using VanAn.UI.Platform.Adapters;
using VanAn.UI.Platform.Extensions;
using System.Text.Json;
using System.Text.Json.Serialization;

var builder = WebApplication.CreateBuilder(args);

// Blazor SSR (.NET 8 interactive server render mode)
builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();

// IHttpContextAccessor — DirectoryLayout reads Request.Host.Host to resolve domain (server-side)
builder.Services.AddHttpContextAccessor();

// UI Platform — VanAnButton/VanAnCard inject ICssAdapter
builder.Services.AddScoped<ICssAdapter, BootstrapAdapter>();

// Realtime Platform P4 (F4): realtime chat/map clients + endpoint provider
// (host-agnostic RCL registration — the 3rd host referencing UI.Platform).
builder.Services.AddRealtimePlatform();

// Personalized DidYouMean W2: shared client-side correction store (localStorage,
// post-render only — Directory SSR gọi trong interactive handlers, an toàn).
builder.Services.AddScoped<VanAn.UI.Platform.Services.SearchCorrectionStore>();
builder.Services.AddScoped<VanAn.UI.Platform.Services.SearchResultCache>();

// JSON options — Gateway API returns enums as strings (e.g. "theme":"Classic")
// System.Text.Json default uses numbers for enums → JsonException
var gatewayJsonOptions = new JsonSerializerOptions(JsonSerializerDefaults.Web);
gatewayJsonOptions.Converters.Add(new JsonStringEnumConverter());
builder.Services.AddSingleton(gatewayJsonOptions);

// HttpClient cho Gateway API calls
builder.Services.AddHttpClient<InstanceConfigService>(client =>
{
    client.BaseAddress = new Uri(builder.Configuration["Gateway:BaseUrl"] ?? "http://localhost:5001/");
});
builder.Services.AddHttpClient<ShopConfigService>(client =>
{
    client.BaseAddress = new Uri(builder.Configuration["Gateway:BaseUrl"] ?? "http://localhost:5001/");
});
builder.Services.AddHttpClient<CatalogService>(client =>
{
    client.BaseAddress = new Uri(builder.Configuration["Gateway:BaseUrl"] ?? "http://localhost:5001/");
});
// GTM Drill Machine W1 (2026-09-06): Merchant Audit — forwards end-user IP via X-Forwarded-For
// so Gateway growth-audit rate limiter partitions by the user's IP (see GrowthAuditService doc).
builder.Services.AddHttpClient<GrowthAuditService>(client =>
{
    client.BaseAddress = new Uri(builder.Configuration["Gateway:BaseUrl"] ?? "http://localhost:5001/");
});

// Interaction Ecosystem I3: platform concierge client → Gateway /api/public/concierge/*
// (ClientOverride on AiChatWidget — cross-tenant, tenantId ignored, T-I12).
builder.Services.AddHttpClient<VanAn.UI.Platform.Components.Ai.IAiChatClient, ConciergeService>(client =>
{
    client.BaseAddress = new Uri(builder.Configuration["Gateway:BaseUrl"] ?? "http://localhost:5001/");
});

// Phí nền tảng P4: usage metering client — thin per-host wrapper (task_p4 D2).
// Missing Metering:* config → client self-disables (staging works without metering).
builder.Services.AddHttpClient<VanAn.Shared.Domain.Common.IMeteringClient, MeteringApiClient>(client =>
{
    var baseUrl = builder.Configuration["Metering:BaseUrl"];
    if (!string.IsNullOrWhiteSpace(baseUrl)) client.BaseAddress = new Uri(baseUrl);
    client.Timeout = TimeSpan.FromSeconds(3);
    var callerId = builder.Configuration["Metering:CallerId"];
    var callerKey = builder.Configuration["Metering:CallerKey"];
    if (!string.IsNullOrEmpty(callerId)) client.DefaultRequestHeaders.TryAddWithoutValidation("X-Caller-Id", callerId);
    if (!string.IsNullOrEmpty(callerKey)) client.DefaultRequestHeaders.TryAddWithoutValidation("X-Metering-Key", callerKey);
});

// Self-Serve Onboarding P2 (2026-11-09): flags public endpoint — cache 60s, fail-safe ẩn CTA
builder.Services.AddHttpClient<OnboardingFlagsClient>(client =>
{
    client.BaseAddress = new Uri(builder.Configuration["Gateway:BaseUrl"] ?? "http://localhost:5001/");
    client.Timeout = TimeSpan.FromSeconds(5);
});

// IMemoryCache — cache instance config + store data 5 phút
builder.Services.AddMemoryCache();

// 2026-12-13 FIX (deploy hang): Persistent Data Protection key ring — pattern
// copy từ Gateway/ShopERP. Trước đây ephemeral key → sau mỗi container restart,
// antiforgery/cookie token cũ không decrypt được ("key not found in key ring")
// + circuit died → user kẹt ở spinner. Volume /app/keys giữ ring ổn định.
string dataProtectionKeyDir = builder.Configuration.GetSection("DataProtection")["KeyDirectory"]
    ?? Path.Combine(AppContext.BaseDirectory, "keys");
_ = Directory.CreateDirectory(dataProtectionKeyDir);
_ = builder.Services.AddDataProtection()
    .PersistKeysToFileSystem(new DirectoryInfo(dataProtectionKeyDir))
    .SetApplicationName(builder.Configuration.GetSection("DataProtection")["ApplicationName"] ?? "VanAnShopERP");

// DIR-QR: resolver classify decoded QR → route (pure C#, QrScan:ExtraHosts = tenant custom domains)
builder.Services.AddScoped(sp => new DirectoryQrResolver(
    builder.Configuration["KhachLink:DefaultDomain"] ?? "khachvip.online",
    builder.Configuration.GetSection("QrScan:ExtraHosts").Get<string[]>() ?? Array.Empty<string>()));

var app = builder.Build();

app.UseStaticFiles();
app.UseAntiforgery();

app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();

// Health check endpoint cho Docker + nginx
app.MapGet("/health", () => Results.Ok(new { status = "Healthy", service = "VanAn Directory SSR" }));

// DIR-C1: SSR store-card links → /go: ghi directory.redirect metering (trước đây
// trong NavigateToStore circuit handler) rồi 302. Allowlist host = KhachLink
// DefaultDomain hoặc instance đã đăng ký (InstanceConfigService) — chặn open-redirect.
app.MapGet("/go", async (HttpContext ctx, InstanceConfigService instances,
    VanAn.Shared.Domain.Common.IMeteringClient metering, IConfiguration cfg) =>
{
    var to = ctx.Request.Query["to"].ToString();
    if (!Uri.TryCreate(to, UriKind.Absolute, out var uri) || uri.Scheme != "https")
        return Results.BadRequest();

    var defaultDomain = cfg["KhachLink:DefaultDomain"] ?? "khachvip.online";
    var allowed = uri.Host.Equals(defaultDomain, StringComparison.OrdinalIgnoreCase)
        || await instances.GetByDomainAsync(uri.Host) is not null;
    if (!allowed)
        return Results.BadRequest();

    if (Guid.TryParse(ctx.Request.Query["t"], out var tenantId) && tenantId != Guid.Empty)
    {
        _ = metering.RecordUsageAsync(new VanAn.Shared.Domain.Common.MeteringUsageEvent(
            tenantId, "directory.redirect", 1, "redirect", DateTime.UtcNow,
            $"dir-redirect:{tenantId}:{Guid.NewGuid()}",
            MetadataJson: $"{{\"host\":\"{uri.Host}\"}}"));
    }
    return Results.Redirect(uri.ToString());
});

app.Run();
