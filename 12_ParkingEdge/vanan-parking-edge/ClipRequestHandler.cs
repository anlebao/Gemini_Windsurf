using System.Diagnostics;
using VanAn.CoreHub.Services.Camera;
using VanAn.CoreHub.Services.Providers.Camera;

namespace VanAn.ParkingEdge;

/// <summary>
/// D2: xử lý ClipRequest từ cloud — cameraId tra trong map local, extractor cắt
/// từ ring buffer + PUT presigned. Request chỉ chứa cameraId — không credential.
/// </summary>
public sealed class ClipRequestHandler(
    CameraMap map, ClipExtractor extractor, ILogger<ClipRequestHandler> logger)
{
    public async Task<EdgeClipResponse> HandleAsync(EdgeClipRequest req, CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        var cam = map.GetConfig(req.CameraId);
        if (cam is null)
        {
            logger.LogWarning("ClipRequest unknown camera {CameraId}", req.CameraId);
            return Done(req, new(false, 0, CameraErrorCodes.NotFound), sw);
        }
        if (!cam.Record || string.IsNullOrWhiteSpace(cam.RtspUrl))
        {
            // Recorder chưa bật cho camera này → ring buffer trống.
            return Done(req, new(false, 0, CameraErrorCodes.ClipNoFootage), sw);
        }

        var result = await extractor.ExtractAsync(
            req.CameraId, req.FromUtc, req.ToUtc, req.UploadUrl, ct);
        return Done(req, result, sw);
    }

    private static EdgeClipResponse Done(EdgeClipRequest req, EdgeClipResult r, Stopwatch sw) =>
        new(req.CorrelationId, r.Success,
            r.Success ? MediaKeyFromUrl(req.UploadUrl) : null,
            r.Bytes, r.ErrorCode, (int)sw.ElapsedMilliseconds);

    /// <summary>MediaKey = path của presigned URL (echo cho cloud đối chiếu, best-effort).</summary>
    private static string? MediaKeyFromUrl(string uploadUrl)
    {
        try { return new Uri(uploadUrl).AbsolutePath.TrimStart('/'); }
        catch { return null; }
    }
}
