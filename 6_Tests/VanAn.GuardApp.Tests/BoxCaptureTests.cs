using System.Net;
using System.Net.Http.Json;
using VanAn.GuardApp.Services;
using VanAn.GuardApp.Services.Capture;
using Xunit;

namespace VanAn.GuardApp.Tests;

/// <summary>
/// T3 client-side: BoxCaptureSource — gọi POST /api/parking/cameras/{id}/capture qua Gateway,
/// trả PhotoKey (R2), box/agent offline → error → caller map evidenceMissing (không throw).
/// </summary>
public class BoxCaptureTests
{
    private sealed class StubHandler : HttpMessageHandler
    {
        public HttpResponseMessage? Response;
        public Exception? Throw;
        public HttpRequestMessage? LastRequest;
        public int Calls;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Calls++;
            LastRequest = request;
            if (Throw is not null) throw Throw;
            return Task.FromResult(Response!);
        }
    }

    private static (BoxCaptureSource src, StubHandler handler, DeviceSession device) Setup(bool unlocked = true)
    {
        var handler = new StubHandler();
        var http = new HttpClient(handler) { BaseAddress = new Uri("https://gw.test") };
        var device = new DeviceSession();
        if (unlocked)
            device.Set("tok", Guid.NewGuid(), Guid.NewGuid());
        return (new BoxCaptureSource(http, device, Guid.NewGuid()), handler, device);
    }

    private static HttpResponseMessage JsonOk(object body) =>
        new(HttpStatusCode.OK) { Content = JsonContent.Create(body) };

    [Fact]
    public async Task Capture_Success_ReturnsPhotoKey()
    {
        var (src, handler, _) = Setup();
        handler.Response = JsonOk(new { success = true, photoKey = "parking/t/c/x.jpg", errorCode = (string?)null, latencyMs = 12 });

        var r = await src.CaptureAsync();

        Assert.True(r.Ok);
        Assert.Equal("parking/t/c/x.jpg", r.PhotoKey);
        Assert.Null(r.Jpeg); // ảnh không qua thiết bị — chỉ nhận key
        Assert.Equal(1, handler.Calls);
        Assert.Equal("Bearer", handler.LastRequest!.Headers.Authorization!.Scheme);
    }

    [Fact]
    public async Task Capture_ServerFail_MapsErrorCode_NoThrow()
    {
        var (src, handler, _) = Setup();
        handler.Response = JsonOk(new { success = false, photoKey = (string?)null, errorCode = "CAM_AGENT_OFFLINE", latencyMs = 0 });

        var r = await src.CaptureAsync();

        Assert.False(r.Ok);
        Assert.Equal(CameraProbeCode.Unreachable, r.Error);
        Assert.Contains("CAM_AGENT_OFFLINE", r.Detail);
    }

    [Fact]
    public async Task Capture_NetworkDown_ReturnsUnreachable_StillIssuable()
    {
        var (src, handler, _) = Setup();
        handler.Throw = new HttpRequestException("box offline");

        var r = await src.CaptureAsync();

        Assert.False(r.Ok);
        Assert.Equal(CameraProbeCode.Unreachable, r.Error); // caller → evidenceMissing, issue vẫn thành công
    }

    [Fact]
    public async Task Capture_NotUnlocked_NoHttpCall()
    {
        var (src, handler, _) = Setup(unlocked: false);

        var r = await src.CaptureAsync();

        Assert.False(r.Ok);
        Assert.Equal(CameraProbeCode.AuthFailed, r.Error);
        Assert.Equal(0, handler.Calls);
    }
}
