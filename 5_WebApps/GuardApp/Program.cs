using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;
using VanAn.GuardApp;
using VanAn.GuardApp.Services;
using VanAn.GuardApp.Services.Offline;

var builder = WebAssemblyHostBuilder.CreateDefault(args);
builder.RootComponents.Add<App>("#app");
builder.RootComponents.Add<HeadOutlet>("head::after");

var gatewayBase = builder.Configuration["Gateway:BaseUrl"] ?? "http://localhost:5001";
builder.Services.AddScoped(_ => new HttpClient { BaseAddress = new Uri(gatewayBase) });
builder.Services.AddScoped<IGuardAuthService, GuardAuthService>();
builder.Services.AddScoped<DeviceSession>();
builder.Services.AddScoped<IOfflineSessionStore, IndexedDbSessionStore>();
builder.Services.AddScoped<ITokenBatchStore, IndexedDbTokenBatchStore>();
builder.Services.AddScoped<IOfflineSyncTransport, HttpOfflineSyncTransport>();
builder.Services.AddScoped<IGuardClock, GuardClock>();
builder.Services.AddScoped<IssueService>();
builder.Services.AddScoped<VerifyService>();
builder.Services.AddScoped<CheckoutService>();
builder.Services.AddScoped<SyncEngine>();
builder.Services.AddScoped<UnlockService>();
builder.Services.AddScoped<TokenReservationService>();

await builder.Build().RunAsync();
