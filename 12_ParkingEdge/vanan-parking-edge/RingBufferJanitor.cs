namespace VanAn.ParkingEdge;

/// <summary>
/// D2: dọn ring buffer — xoá segment quá retention, rồi nếu vẫn vượt cap MB thì
/// xoá oldest-first. Stateless: host tạo instance mới mỗi sweep với now=UtcNow.
/// </summary>
public sealed class RingBufferJanitor
{
    private readonly ISegmentStore _store;
    private readonly ILogger<RingBufferJanitor> _logger;
    private readonly int _retentionHours;
    private readonly int _maxStorageMb;
    private readonly DateTime _now;

    public RingBufferJanitor(
        ISegmentStore store, ILogger<RingBufferJanitor> logger,
        int retentionHours, int maxStorageMb, DateTime now)
    {
        _store = store;
        _logger = logger;
        _retentionHours = retentionHours;
        _maxStorageMb = maxStorageMb;
        _now = now;
    }

    public async Task SweepAsync(IEnumerable<Guid> cameraIds, CancellationToken ct)
    {
        var cutoff = _now.AddHours(-_retentionHours);
        foreach (var camId in cameraIds)
        {
            // 1) Retention: xoá segment cũ hơn cutoff.
            var segs = _store.List(camId);
            foreach (var s in segs.Where(s => s.StartUtc < cutoff))
            {
                _logger.LogDebug("Janitor delete old segment {Path}", s.Path);
                await _store.DeleteAsync(s.Path, ct);
            }

            // 2) Cap MB: vẫn vượt → xoá oldest-first tới khi đủ chỗ.
            if (_maxStorageMb <= 0) continue;
            var cap = (long)_maxStorageMb * 1024 * 1024;
            var total = await _store.TotalBytesAsync(camId, ct);
            foreach (var s in _store.List(camId))
            {
                if (total <= cap) break;
                _logger.LogWarning("Janitor over-cap ({Total}>{Cap}B) delete {Path}",
                    total, cap, s.Path);
                await _store.DeleteAsync(s.Path, ct);
                total = await _store.TotalBytesAsync(camId, ct);
            }
        }
    }
}
