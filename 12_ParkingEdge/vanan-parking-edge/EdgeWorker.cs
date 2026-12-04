using Microsoft.AspNetCore.SignalR.Client;
using VanAn.CoreHub.Services.Camera;

namespace VanAn.ParkingEdge;

/// <summary>
/// B1: worker nối outbound-only tới Gateway hub `/hubs/parking-edge`.
/// Reconnect tự động (WithAutomaticReconnect), heartbeat 30s, nhận CaptureRequest
/// → EdgeCameraExecutor → CaptureResponse. Không log credential/ảnh.
/// </summary>
public sealed class EdgeWorker : BackgroundService
{
    private readonly IConfiguration _config;
    private readonly EdgeCameraExecutor _executor;
    private readonly ClipRequestHandler _clipHandler;
    private readonly ILogger<EdgeWorker> _logger;
    private HubConnection? _conn;

    public EdgeWorker(IConfiguration config, EdgeCameraExecutor executor,
        ClipRequestHandler clipHandler, ILogger<EdgeWorker> logger)
    {
        _config = config;
        _executor = executor;
        _clipHandler = clipHandler;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var baseUrl = _config["Gateway:BaseUrl"]?.TrimEnd('/')
            ?? throw new InvalidOperationException("Gateway:BaseUrl required");
        var agentId = _config["Edge:AgentId"]
            ?? throw new InvalidOperationException("Edge:AgentId required");
        var key = _config["Edge:Key"]
            ?? throw new InvalidOperationException("Edge:Key required (env EDGE__KEY)");
        var heartbeatSeconds = _config.GetValue("Edge:HeartbeatSeconds", 30);

        var url = $"{baseUrl}/hubs/parking-edge?agentId={Uri.EscapeDataString(agentId)}&key={Uri.EscapeDataString(key)}";

        _conn = new HubConnectionBuilder()
            .WithUrl(url)
            .WithAutomaticReconnect() // backoff mặc định 0/2/10/30s — reconnect < 60s (acceptance)
            .Build();

        _conn.On<EdgeCaptureRequest>("CaptureRequest", async req =>
        {
            var resp = await _executor.ExecuteAsync(req, stoppingToken);
            await _conn!.InvokeAsync("CaptureResponse", resp, stoppingToken);
        });

        // D2: clip request — extractor cắt ring buffer + PUT presigned R2 (video
        // không qua hub). Agent cũ không đăng ký handler này → cloud timeout xử lý.
        _conn.On<EdgeClipRequest>("ClipRequest", async req =>
        {
            var resp = await _clipHandler.HandleAsync(req, stoppingToken);
            await _conn!.InvokeAsync("ClipResponse", resp, stoppingToken);
        });

        _conn.Reconnected += _ =>
        {
            _logger.LogInformation("Edge agent reconnected to gateway");
            return Task.CompletedTask;
        };

        // Connect + retry vĩnh viễn (box có thể mất mạng tạm thời)
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await _conn.StartAsync(stoppingToken);
                _logger.LogInformation("Edge agent connected to {BaseUrl} (agentId={AgentId})", baseUrl, agentId);
                break;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Gateway connect failed — retry in 10s");
                await Task.Delay(TimeSpan.FromSeconds(10), stoppingToken);
            }
        }

        // Heartbeat loop
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(heartbeatSeconds));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            if (_conn.State == HubConnectionState.Connected)
            {
                try { await _conn.InvokeAsync("Heartbeat", stoppingToken); }
                catch (Exception ex) { _logger.LogWarning(ex, "Heartbeat failed"); }
            }
        }
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        if (_conn is not null)
            await _conn.DisposeAsync();
        await base.StopAsync(cancellationToken);
    }
}
