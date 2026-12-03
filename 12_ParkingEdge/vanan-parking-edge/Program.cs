using VanAn.CoreHub.Services.Providers;
using VanAn.CoreHub.Services.Providers.Camera;
using VanAn.CoreHub.Services.Providers.Camera.HttpSnapshot;
using VanAn.CoreHub.Services.Providers.Camera.Onvif;
using VanAn.ParkingEdge;

var builder = Host.CreateApplicationBuilder(args);

// Cameras local config — env Cameras__* override file (B1 test: env wins)
builder.Configuration.AddJsonFile("cameras.json", optional: true, reloadOnChange: false);

builder.Services.AddMemoryCache();
builder.Services.AddSingleton<ICameraEndpointValidator>(
    new CameraEndpointValidator(
        builder.Configuration.GetSection("Parking:AllowedPrivateCidrs").Get<string[]>()));

builder.Services.AddSingleton<ICameraProviderRegistry>(_ =>
{
    var registry = new CameraProviderRegistry();
    registry.AutoRegisterFromAssembly(typeof(OnvifCameraProvider).Assembly);
    return registry;
});
builder.Services.AddSingleton<OnvifCameraProvider>();
builder.Services.AddSingleton<HttpSnapshotCameraProvider>();
builder.Services.AddSingleton<ICameraProviderFactory, CameraProviderFactory>();

// Local camera map: Cameras[] từ appsettings + env Cameras__*; TenantId từ Edge:TenantId
builder.Services.AddSingleton(sp =>
{
    var tenantId = Guid.Parse(builder.Configuration["Edge:TenantId"]
        ?? throw new InvalidOperationException("Edge:TenantId required"));
    var cameras = builder.Configuration.GetSection("Cameras").Get<List<EdgeCameraConfig>>() ?? new();
    return new CameraMap(tenantId, cameras);
});

builder.Services.AddSingleton<EdgeCameraExecutor>();
builder.Services.AddHostedService<EdgeWorker>();

var host = builder.Build();

// Startup summary — KHÔNG log password (B1 §7)
var map = host.Services.GetRequiredService<CameraMap>();
var logger = host.Services.GetRequiredService<ILoggerFactory>().CreateLogger("Startup");
logger.LogInformation("Parking edge agent starting: {Count} camera(s) configured", map.Count);

host.Run();
