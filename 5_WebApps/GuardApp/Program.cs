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

// T2 BrowserDirect capture
builder.Services.AddScoped<VanAn.GuardApp.Services.Capture.ICameraNet,
    VanAn.GuardApp.Services.Capture.JsCameraNet>();
builder.Services.AddScoped<VanAn.GuardApp.Services.Capture.CameraProbe>();
builder.Services.AddScoped<VanAn.GuardApp.Services.Capture.ICameraCredentialStore,
    VanAn.GuardApp.Services.Capture.JsCameraCredentialStore>();
builder.Services.AddScoped<VanAn.GuardApp.Services.Capture.ICredentialVault,
    VanAn.GuardApp.Services.Capture.CredentialVault>();
builder.Services.AddScoped<VanAn.GuardApp.Services.Capture.ICameraConfigStore,
    VanAn.GuardApp.Services.Capture.JsCameraConfigStore>();

// T1 kiosk + device camera
builder.Services.AddScoped<VanAn.GuardApp.Services.Capture.IDeviceCamera,
    VanAn.GuardApp.Services.Capture.JsDeviceCamera>();
builder.Services.AddScoped<VanAn.GuardApp.Services.Capture.IKioskBridge,
    VanAn.GuardApp.Services.Capture.JsKioskBridge>();

await builder.Build().RunAsync();
