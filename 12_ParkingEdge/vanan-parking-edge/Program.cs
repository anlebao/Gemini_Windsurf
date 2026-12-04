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

// D2: video clip pipeline — recorder (ffmpeg segment ring buffer) + janitor +
// extractor + clip handler. Recorder chỉ spawn cho camera Record=true & rtspUrl.
builder.Services.AddSingleton(sp => new RecorderOptions
{
    FfmpegPath = builder.Configuration["Edge:FfmpegPath"] ?? "ffmpeg",
    SegmentSeconds = builder.Configuration.GetValue("Edge:SegmentSeconds", 30),
    WatchdogSeconds = builder.Configuration.GetValue("Edge:WatchdogSeconds", 10),
    RestartDelaySeconds = builder.Configuration.GetValue("Edge:RestartDelaySeconds", 10),
    RetentionHours = builder.Configuration.GetValue("Edge:RetentionHours", 72),
    MaxStorageMb = builder.Configuration.GetValue("Edge:MaxStorageMb", 0),
    JanitorSweepMinutes = builder.Configuration.GetValue("Edge:JanitorSweepMinutes", 15)
});
builder.Services.AddSingleton<ISegmentStore>(sp =>
    new FileSystemSegmentStore(builder.Configuration["Edge:SegmentRoot"]
        ?? Path.Combine(AppContext.BaseDirectory, "segments")));
builder.Services.AddSingleton<IRecorderProcessRunner, FfmpegProcessRunner>();
builder.Services.AddHttpClient<IR2Uploader, HttpR2Uploader>();
builder.Services.AddSingleton(sp => new ClipExtractor(
    sp.GetRequiredService<ISegmentStore>(),
    sp.GetRequiredService<IRecorderProcessRunner>(),
    sp.GetRequiredService<IR2Uploader>(),
    sp.GetRequiredService<ILogger<ClipExtractor>>(),
    builder.Configuration.GetValue("Edge:SegmentSeconds", 30),
    builder.Configuration["Edge:FfmpegPath"] ?? "ffmpeg"));
builder.Services.AddSingleton(sp => new SegmentRecorder(
    sp.GetRequiredService<CameraMap>(),
    sp.GetRequiredService<ISegmentStore>(),
    sp.GetRequiredService<IRecorderProcessRunner>(),
    sp.GetRequiredService<ILogger<SegmentRecorder>>(),
    sp.GetRequiredService<RecorderOptions>()));
builder.Services.AddSingleton<ClipRequestHandler>();
builder.Services.AddHostedService<SegmentRecorderHost>();
builder.Services.AddHostedService<RingBufferJanitorHost>();

builder.Services.AddHostedService<EdgeWorker>();

var host = builder.Build();

// Startup summary — KHÔNG log password (B1 §7)
var map = host.Services.GetRequiredService<CameraMap>();
var logger = host.Services.GetRequiredService<ILoggerFactory>().CreateLogger("Startup");
logger.LogInformation("Parking edge agent starting: {Count} camera(s) configured", map.Count);

host.Run();
