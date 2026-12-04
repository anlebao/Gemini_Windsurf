using System.Text;
using VanAn.CoreHub.Services.Providers.Camera;

namespace VanAn.ParkingEdge;

/// <summary>Kết quả cắt clip — metadata nhẹ (clip bytes đã PUT thẳng lên R2).</summary>
public sealed record EdgeClipResult(bool Success, long Bytes, string? ErrorCode);

/// <summary>PUT clip lên presigned R2 URL — video KHÔNG đi qua SignalR hub.</summary>
public interface IR2Uploader
{
    Task<bool> UploadAsync(string url, byte[] data, string contentType, CancellationToken ct);
}

/// <summary>HttpClient impl — presigned PUT, content-type cố định theo request cloud.</summary>
public sealed class HttpR2Uploader(HttpClient http, ILogger<HttpR2Uploader> logger) : IR2Uploader
{
    public async Task<bool> UploadAsync(string url, byte[] data, string contentType, CancellationToken ct)
    {
        try
        {
            using var content = new ByteArrayContent(data);
            content.Headers.ContentType = new(contentType);
            var resp = await http.PutAsync(url, content, ct);
            if (!resp.IsSuccessStatusCode)
                logger.LogWarning("R2 PUT failed status={Status} bytes={Bytes}", (int)resp.StatusCode, data.Length);
            return resp.IsSuccessStatusCode;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            logger.LogWarning(ex, "R2 PUT error bytes={Bytes}", data.Length);
            return false;
        }
    }
}

/// <summary>
/// D2: cắt clip [fromUtc, toUtc] từ segment ring buffer → ffmpeg concat -c copy
/// → PUT thẳng presigned R2. Clip không bao giờ qua hub; -c copy không decode
/// nên trim xấp xỉ theo keyframe (đủ cho bằng chứng giao hàng).
/// </summary>
public sealed class ClipExtractor
{
    private readonly ISegmentStore _store;
    private readonly IRecorderProcessRunner _runner;
    private readonly IR2Uploader _uploader;
    private readonly ILogger<ClipExtractor> _logger;
    private readonly int _segmentSeconds;
    private readonly string _ffmpegPath;

    public ClipExtractor(
        ISegmentStore store, IRecorderProcessRunner runner, IR2Uploader uploader,
        ILogger<ClipExtractor> logger, int segmentSeconds, string ffmpegPath = "ffmpeg")
    {
        _store = store;
        _runner = runner;
        _uploader = uploader;
        _logger = logger;
        _segmentSeconds = segmentSeconds;
        _ffmpegPath = ffmpegPath;
    }

    /// <summary>Segment phủ [from,to): start &lt; to && start+segmentSeconds &gt; from — ordered.</summary>
    public List<SegmentFile> SelectSegments(
        IReadOnlyList<SegmentFile> files, DateTime from, DateTime to) =>
        files.Where(f => f.StartUtc < to && f.StartUtc.AddSeconds(_segmentSeconds) > from)
            .OrderBy(f => f.StartUtc)
            .ToList();

    public async Task<EdgeClipResult> ExtractAsync(
        Guid cameraId, DateTime fromUtc, DateTime toUtc,
        string uploadUrl, CancellationToken ct)
    {
        var segs = SelectSegments(_store.List(cameraId), fromUtc, toUtc);
        if (segs.Count == 0)
        {
            _logger.LogInformation("Clip no footage camera {CameraId} range {From}-{To}",
                cameraId, fromUtc, toUtc);
            return new(false, 0, CameraErrorCodes.ClipNoFootage);
        }

        var workId = Guid.NewGuid().ToString("N");
        var listPath = _store.TempPath($"clip-{workId}.txt");
        var outPath = _store.TempPath($"clip-{workId}.mp4");
        try
        {
            // Concat demuxer list — path escape ' → '\''
            var list = string.Join('\n', segs.Select(s =>
                $"file '{s.Path.Replace('\\', '/').Replace("'", @"'\''")}'"));
            await _store.WriteAllBytesAsync(listPath, Encoding.UTF8.GetBytes(list), ct);

            // Trim offset tính từ start segment đầu (concat -ss/-to với -c copy cắt theo keyframe).
            var baseUtc = segs[0].StartUtc;
            var offStart = Math.Max(0, (fromUtc - baseUtc).TotalSeconds);
            var offEnd = Math.Max(offStart + 1, (toUtc - baseUtc).TotalSeconds);
            var args = string.Join(' ',
                "-nostdin -hide_banner -loglevel warning -y",
                $"-f concat -safe 0 -i \"{listPath}\"",
                $"-ss {offStart:0.###} -to {offEnd:0.###}",
                "-c copy -movflags +faststart",
                $"\"{outPath}\"");

            int exit;
            using (var proc = _runner.Start(_ffmpegPath, args))
                exit = await proc.WaitForExitAsync(ct);
            if (exit != 0)
            {
                _logger.LogWarning("Clip ffmpeg concat exit={Exit} camera {CameraId}", exit, cameraId);
                return new(false, 0, CameraErrorCodes.ClipNoFootage);
            }

            var data = await _store.ReadAllBytesAsync(outPath, ct);

            if (!await _uploader.UploadAsync(uploadUrl, data, "video/mp4", ct))
                return new(false, 0, CameraErrorCodes.ClipUploadFailed);

            _logger.LogInformation("Clip uploaded camera {CameraId} {Bytes}B range {From}-{To}",
                cameraId, data.Length, fromUtc, toUtc);
            return new(true, data.Length, null);
        }
        finally
        {
            // Best-effort cleanup temp files — clip đã lên R2, không giữ local.
            await _store.DeleteAsync(listPath, CancellationToken.None);
            await _store.DeleteAsync(outPath, CancellationToken.None);
        }
    }
}
