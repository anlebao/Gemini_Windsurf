using System.Collections.Concurrent;

namespace VanAn.ParkingEdge;

/// <summary>
/// D2: ffmpeg ring-buffer recorder — 1 process/camera có Record=true &amp; RtspUrl.
/// `ffmpeg -c copy -f segment` cắt stream RTSP thành file {SegmentSeconds}s, ghi
/// local {Root}/{cameraId}/%Y%m%d-%H%M%S.mp4. Chạy SONG SONG với snapshot capture
/// (không đụng EdgeCameraExecutor). Watchdog respawn process chết với backoff.
/// </summary>
public sealed class SegmentRecorder
{
    private sealed record Managed(IRecorderProcess Proc, DateTime LastSpawnUtc);

    private readonly CameraMap _map;
    private readonly ISegmentStore _store;
    private readonly IRecorderProcessRunner _runner;
    private readonly ILogger<SegmentRecorder> _logger;
    private readonly RecorderOptions _options;
    private readonly ConcurrentDictionary<Guid, Managed> _procs = new();

    public SegmentRecorder(
        CameraMap map, ISegmentStore store, IRecorderProcessRunner runner,
        ILogger<SegmentRecorder> logger, RecorderOptions options)
    {
        _map = map;
        _store = store;
        _runner = runner;
        _logger = logger;
        _options = options;
    }

    private static bool ShouldRecord(EdgeCameraConfig c) =>
        c.Record && !string.IsNullOrWhiteSpace(c.RtspUrl);

    /// <summary>Spawn ffmpeg cho mọi camera Record=true &amp; RtspUrl set.</summary>
    public void StartAll()
    {
        foreach (var cam in _map.Cameras)
        {
            if (!ShouldRecord(cam))
            {
                if (cam.Record && string.IsNullOrWhiteSpace(cam.RtspUrl))
                    _logger.LogWarning("Camera {CameraId} record=true nhưng thiếu rtspUrl — bỏ qua", cam.CameraId);
                continue;
            }
            Spawn(cam);
        }
    }

    /// <summary>Watchdog tick: respawn process đã exit (tôn trọng RestartDelay backoff).</summary>
    public void WatchdogTick(DateTime now)
    {
        foreach (var cam in _map.Cameras)
        {
            if (!ShouldRecord(cam)) continue;
            if (_procs.TryGetValue(cam.CameraId, out var m))
            {
                if (!m.Proc.HasExited) continue;
                if (m.LastSpawnUtc.AddSeconds(_options.RestartDelaySeconds) > now) continue;
                _logger.LogWarning("ffmpeg recorder camera {CameraId} exited (code {Code}) — respawn",
                    cam.CameraId, m.Proc.ExitCode);
                m.Proc.Dispose();
            }
            Spawn(cam, now);
        }
    }

    /// <summary>Kill tất cả — gọi khi host stop.</summary>
    public void StopAll()
    {
        foreach (var kv in _procs)
        {
            try { kv.Value.Proc.Kill(); } catch { /* best-effort */ }
            kv.Value.Proc.Dispose();
        }
        _procs.Clear();
    }

    private void Spawn(EdgeCameraConfig cam, DateTime? now = null)
    {
        _store.EnsureCameraDir(cam.CameraId);
        var outPattern = Path.Combine(
            _store.Root, cam.CameraId.ToString(), "%Y%m%d-%H%M%S.mp4");
        var args = string.Join(' ',
            "-nostdin -hide_banner -loglevel warning",
            "-rtsp_transport tcp",
            $"-i \"{cam.RtspUrl}\"",
            "-c copy -an",
            $"-f segment -segment_time {_options.SegmentSeconds}",
            "-strftime 1 -reset_timestamps 1",
            $"\"{outPattern}\"");

        try
        {
            var proc = _runner.Start(_options.FfmpegPath, args);
            _procs[cam.CameraId] = new Managed(proc, now ?? DateTime.UtcNow);
            _logger.LogInformation("ffmpeg recorder started camera {CameraId} → {Pattern}",
                cam.CameraId, outPattern);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "ffmpeg recorder spawn failed camera {CameraId}", cam.CameraId);
        }
    }
}
