using VanAn.CoreHub.Services.Providers.Camera;

namespace VanAn.ParkingEdge;

/// <summary>
/// B1: 1 camera trong local config của agent. Credential chỉ sống ở đây —
/// không bao giờ đi qua hub/cloud (B1-D4).
/// </summary>
public sealed record EdgeCameraConfig
{
    public required Guid CameraId { get; init; }
    public required string ProviderId { get; init; }
    public required string Endpoint { get; init; }
    public string? SnapshotUrlTemplate { get; init; }
    public int? ChannelId { get; init; }
    public string? Username { get; init; }
    public string? Password { get; init; }

    /// <summary>D2: RTSP URL cho ffmpeg segment recorder. Bắt buộc khi Record=true.</summary>
    public string? RtspUrl { get; init; }

    /// <summary>D2: bật ring-buffer ghi liên tục (ffmpeg -f segment). Default false.</summary>
    public bool Record { get; init; }
}

/// <summary>B1: map cameraId → config local; lookup theo cameraId từ cloud request.</summary>
public sealed class CameraMap
{
    private readonly Dictionary<Guid, EdgeCameraConfig> _map;
    private readonly Guid _tenantId;

    public CameraMap(Guid tenantId, IEnumerable<EdgeCameraConfig> cameras)
    {
        _tenantId = tenantId;
        _map = cameras.ToDictionary(c => c.CameraId);
    }

    public int Count => _map.Count;

    /// <summary>D2: toàn bộ camera config — recorder/janitor duyệt qua đây.</summary>
    public IReadOnlyCollection<EdgeCameraConfig> Cameras => _map.Values;

    /// <summary>D2: tra config thô theo cameraId (rtspUrl/record) — không lộ credential ra hub.</summary>
    public EdgeCameraConfig? GetConfig(Guid cameraId) =>
        _map.TryGetValue(cameraId, out var c) ? c : null;

    public CameraTarget? GetTarget(Guid cameraId)
    {
        if (!_map.TryGetValue(cameraId, out var c)) return null;
        return new CameraTarget(
            _tenantId, cameraId, c.Endpoint,
            c.SnapshotUrlTemplate, c.ChannelId,
            c.Username, c.Password);
    }

    public string? GetProviderId(Guid cameraId) =>
        _map.TryGetValue(cameraId, out var c) ? c.ProviderId : null;
}
