using System.Collections.Concurrent;
using Microsoft.AspNetCore.SignalR;
using VanAn.CoreHub.Services.Camera;
using VanAn.CoreHub.Services.Providers.Camera;
using VanAn.Gateway.Hubs;

namespace VanAn.Gateway.Services.Camera;

/// <summary>
/// B1: dispatcher capture request → edge agent qua SignalR.
/// correlationId (GUID) → TaskCompletionSource; xoá sau xong/timeout/cancel.
/// v1: 1 agent/tenant (B1-D5).
/// </summary>
public class EdgeCaptureDispatcher : IEdgeCaptureDispatcher
{
    private const int MaxResponseBytes = 2 * 1024 * 1024;

    private sealed record Pending(TaskCompletionSource<CameraCaptureResult> Tcs);
    private sealed record PendingClip(TaskCompletionSource<EdgeClipResponse> Tcs);

    private readonly IHubContext<ParkingEdgeHub> _hub;
    private readonly ILogger<EdgeCaptureDispatcher> _logger;

    private readonly ConcurrentDictionary<Guid, string> _agentConn = new();
    private readonly ConcurrentDictionary<string, Pending> _pending = new();
    private readonly ConcurrentDictionary<string, PendingClip> _pendingClips = new();

    public EdgeCaptureDispatcher(IHubContext<ParkingEdgeHub> hub, ILogger<EdgeCaptureDispatcher> logger)
    {
        _hub = hub;
        _logger = logger;
    }

    public bool HasAgent(Guid tenantId) => _agentConn.ContainsKey(tenantId);

    public void RegisterAgent(Guid tenantId, string connectionId) =>
        _agentConn[tenantId] = connectionId;

    public void UnregisterAgent(string connectionId)
    {
        foreach (var kv in _agentConn)
            if (kv.Value == connectionId)
                _agentConn.TryRemove(kv.Key, out _);
    }

    public async Task<CameraCaptureResult> RequestCaptureAsync(
        Guid tenantId, Guid cameraId, TimeSpan timeout, CancellationToken ct = default)
    {
        if (!_agentConn.TryGetValue(tenantId, out var connId))
            return CameraCaptureResult.Fail(CameraErrorCodes.AgentOffline, "No edge agent connected", 0, "edge-agent");

        var correlationId = Guid.NewGuid().ToString("N");
        var tcs = new TaskCompletionSource<CameraCaptureResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending[correlationId] = new Pending(tcs);

        try
        {
            await _hub.Clients.Client(connId)
                .SendAsync("CaptureRequest", new EdgeCaptureRequest(correlationId, cameraId), ct);

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(timeout);
            await using var reg = timeoutCts.Token.Register(
                () => tcs.TrySetCanceled(timeoutCts.Token));

            return await tcs.Task;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return CameraCaptureResult.Fail(CameraErrorCodes.AgentTimeout,
                $"Agent did not respond within {timeout.TotalSeconds:0}s", 0, "edge-agent");
        }
        finally
        {
            _pending.TryRemove(correlationId, out _);
        }
    }

    public void CompleteResponse(EdgeCaptureResponse response)
    {
        if (!_pending.TryGetValue(response.CorrelationId, out var pending))
        {
            _logger.LogWarning("Edge response for unknown correlation {Id}", response.CorrelationId);
            return;
        }

        if (!response.Success)
        {
            pending.Tcs.TrySetResult(CameraCaptureResult.Fail(
                response.ErrorCode ?? CameraErrorCodes.Unreachable,
                "Agent capture failed", response.LatencyMs, "edge-agent"));
            return;
        }

        byte[] jpeg;
        try
        {
            jpeg = Convert.FromBase64String(response.JpegBase64 ?? "");
        }
        catch (FormatException)
        {
            pending.Tcs.TrySetResult(CameraCaptureResult.Fail(
                CameraErrorCodes.InvalidResponse, "Agent returned invalid payload", response.LatencyMs, "edge-agent"));
            return;
        }

        if (jpeg.Length > MaxResponseBytes)
        {
            pending.Tcs.TrySetResult(CameraCaptureResult.Fail(
                CameraErrorCodes.TooLarge, "Agent response exceeds 2 MB", response.LatencyMs, "edge-agent"));
            return;
        }

        pending.Tcs.TrySetResult(CameraCaptureResult.Ok(jpeg, response.LatencyMs, "edge-agent"));
    }

    /// <summary>
    /// D2: ClipRequest → agent. Agent cắt clip từ ring buffer + PUT thẳng presigned
    /// R2 URL (video không qua hub) → trả metadata nhẹ. Timeout mặc định 30s ở caller.
    /// </summary>
    public async Task<EdgeClipResponse> RequestClipAsync(
        Guid tenantId, Guid cameraId, DateTime fromUtc, DateTime toUtc,
        string uploadUrl, TimeSpan timeout, CancellationToken ct = default)
    {
        if (!_agentConn.TryGetValue(tenantId, out var connId))
            return new EdgeClipResponse("", false, null, 0, CameraErrorCodes.AgentOffline, 0);

        var correlationId = Guid.NewGuid().ToString("N");
        var tcs = new TaskCompletionSource<EdgeClipResponse>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pendingClips[correlationId] = new PendingClip(tcs);

        try
        {
            await _hub.Clients.Client(connId).SendAsync("ClipRequest",
                new EdgeClipRequest(correlationId, cameraId, fromUtc, toUtc, uploadUrl), ct);

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(timeout);
            await using var reg = timeoutCts.Token.Register(
                () => tcs.TrySetCanceled(timeoutCts.Token));

            return await tcs.Task;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return new EdgeClipResponse(correlationId, false, null, 0,
                CameraErrorCodes.AgentTimeout, 0);
        }
        finally
        {
            _pendingClips.TryRemove(correlationId, out _);
        }
    }

    public void CompleteClipResponse(EdgeClipResponse response)
    {
        if (_pendingClips.TryGetValue(response.CorrelationId, out var pending))
            pending.Tcs.TrySetResult(response);
        else
            _logger.LogWarning("Edge clip response for unknown correlation {Id}", response.CorrelationId);
    }
}
