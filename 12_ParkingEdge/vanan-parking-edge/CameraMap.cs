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
}

/// <summary>B1: map cameraId → config local; lookup theo cameraId từ cloud request.</summary>
public sealed class CameraMap
{
    private readonly IReadOnlyDictionary<Guid, EdgeCameraConfig> _map;
    private readonly Guid _tenantId;

    public CameraMap(Guid tenantId, IEnumerable<EdgeCameraConfig> cameras)
    {
        _tenantId = tenantId;
        _map = cameras.ToDictionary(c => c.CameraId);
    }

    public int Count => _map.Count;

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
