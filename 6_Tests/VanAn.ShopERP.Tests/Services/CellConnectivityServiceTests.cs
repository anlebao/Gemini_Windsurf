using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using VanAn.ShopERP.Services;
using Xunit;

namespace VanAn.ShopERP.Tests.Services;

/// <summary>PA-9 (FR-8): WAN probe semantics — offline detection + flip event.</summary>
public class CellConnectivityServiceTests
{
    private sealed class FailingHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
            => throw new HttpRequestException("WAN down");
    }

    private sealed class OkHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
            => Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK));
    }

    private static CellConnectivityService Build(HttpMessageHandler handler, string? baseUrl = "http://gateway:5001")
    {
        var factory = new Mock<IHttpClientFactory>();
        factory.Setup(f => f.CreateClient(It.IsAny<string>()))
            .Returns(() => new HttpClient(handler));
        var cfg = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Gateway:BaseUrl"] = baseUrl,
                ["Connectivity:ProbeIntervalSeconds"] = "1"
            })
            .Build();
        return new CellConnectivityService(factory.Object, cfg, NullLogger<CellConnectivityService>.Instance);
    }

    [Fact(DisplayName = "PA-9: probe unreachable → IsOnline=false + Changed fires")]
    public async Task ProbeDown_FlipsOffline_AndFires()
    {
        var svc = Build(new FailingHandler());
        var fired = 0;
        svc.Changed += () => fired++;

        await svc.RefreshAsync();

        svc.IsOnline.Should().BeFalse();
        fired.Should().Be(1);
        svc.LastCheckUtc.Should().NotBeNull();
    }

    [Fact(DisplayName = "PA-9: probe recovers → IsOnline=true + second flip event")]
    public async Task ProbeRecovers_FlipsOnline()
    {
        var svc = Build(new FailingHandler());
        await svc.RefreshAsync();
        svc.IsOnline.Should().BeFalse();

        // Swap to healthy handler — simulate WAN heal via a fresh service-level refresh
        var healthy = Build(new OkHandler());
        var fired = 0;
        healthy.Changed += () => fired++;
        await healthy.RefreshAsync();   // was online by default → still online → no flip

        healthy.IsOnline.Should().BeTrue();
        fired.Should().Be(0, "online→online không flip");

        // same-instance heal: build failing→ok via a toggling handler
        var toggle = new ToggleHandler();
        var svc2 = Build(toggle);
        await svc2.RefreshAsync();
        svc2.IsOnline.Should().BeTrue();
        toggle.Fail = true;
        await svc2.RefreshAsync();
        svc2.IsOnline.Should().BeFalse();
        toggle.Fail = false;
        await svc2.RefreshAsync();
        svc2.IsOnline.Should().BeTrue("heal → online lại");
    }

    [Fact(DisplayName = "PA-9: no Gateway:BaseUrl → probe disabled, stays online")]
    public async Task NoGateway_AlwaysOnline()
    {
        var svc = Build(new FailingHandler(), baseUrl: null);

        await svc.RefreshAsync();

        svc.IsOnline.Should().BeTrue("không cấu hình gateway → không bao giờ báo offline");
        svc.LastCheckUtc.Should().BeNull();
    }

    private sealed class ToggleHandler : HttpMessageHandler
    {
        public bool Fail;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
            => Fail
                ? throw new HttpRequestException("WAN down")
                : Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK));
    }
}
