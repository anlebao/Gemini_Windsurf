using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace VanAn.ShopERP.Services;

/// <summary>
/// PA-9 (FR-8): read-only view of WAN health for UI — banner + login notice read
/// this so staff SEE the degraded mode instead of wondering why sync lags.
/// </summary>
public interface ICellConnectivity
{
    bool IsOnline { get; }
    DateTimeOffset? LastCheckUtc { get; }
    /// <summary>Fires (thread-pool) whenever IsOnline flips. Components must InvokeAsync(StateHasChanged).</summary>
    event Action? Changed;
}

/// <summary>
/// PA-9 (FR-8): probes {Gateway:BaseUrl}/health on an interval and flips IsOnline.
/// Semantics: "the control plane is reachable" — NOT "the cell is broken".
/// Cell keeps selling offline; the flag only drives UI signalling.
/// Disabled (always-online) when Gateway:BaseUrl is not configured.
/// </summary>
public sealed class CellConnectivityService : BackgroundService, ICellConnectivity
{
    private readonly IHttpClientFactory _httpFactory;
    private readonly ILogger<CellConnectivityService> _logger;
    private readonly string? _probeUrl;
    private readonly TimeSpan _interval;
    private readonly TimeSpan _probeTimeout;
    private bool _isOnline = true;

    public CellConnectivityService(
        IHttpClientFactory httpFactory,
        IConfiguration configuration,
        ILogger<CellConnectivityService> logger)
    {
        _httpFactory = httpFactory;
        _logger = logger;
        var baseUrl = configuration["Gateway:BaseUrl"];
        _probeUrl = string.IsNullOrWhiteSpace(baseUrl)
            ? null
            : baseUrl.TrimEnd('/') + "/health";
        _interval = TimeSpan.FromSeconds(
            configuration.GetValue("Connectivity:ProbeIntervalSeconds", 30));
        _probeTimeout = TimeSpan.FromSeconds(
            configuration.GetValue("Connectivity:ProbeTimeoutSeconds", 3));
    }

    public bool IsOnline => _isOnline;
    public DateTimeOffset? LastCheckUtc { get; private set; }
    public event Action? Changed;

    /// <summary>One probe cycle — internal for unit tests (deterministic, no timer).</summary>
    internal async Task RefreshAsync(CancellationToken ct = default)
    {
        if (_probeUrl is null)
        {
            return;
        }

        bool online;
        try
        {
            var client = _httpFactory.CreateClient("CellConnectivityProbe");
            client.Timeout = _probeTimeout;
            using var response = await client.GetAsync(_probeUrl, ct);
            online = response.IsSuccessStatusCode;
        }
        catch (Exception)
        {
            online = false;
        }

        LastCheckUtc = DateTimeOffset.UtcNow;
        if (online != _isOnline)
        {
            _isOnline = online;
            _logger.LogWarning("CellConnectivity: WAN {State} (probe {Url})", online ? "restored" : "LOST", _probeUrl);
            try { Changed?.Invoke(); }
            catch (Exception ex) { _logger.LogWarning(ex, "CellConnectivity: Changed handler threw"); }
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (_probeUrl is null)
        {
            _logger.LogInformation("CellConnectivity: no Gateway:BaseUrl — probe disabled (always-online mode)");
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            await RefreshAsync(stoppingToken);
            try
            {
                await Task.Delay(_interval, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }
}
