using FluentAssertions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using VanAn.CoreHub.Infrastructure;
using VanAn.CoreHub.Services;
using VanAn.CoreHub.Services.Booking;
using VanAn.Gateway.Controllers;
using VanAn.Gateway.Services;
using Xunit;

namespace VanAn.Core.Tests.TenantAi;

/// <summary>
/// Task I5-P0 — concierge runtime kill-switch: gate "AiConcierge" (SystemSettings
/// toggle, missing row = ON) AND "Concierge:Enabled" config (deploy hard-off).
/// OFF phải trả aiEnabled:false và KHÔNG chạm search/forwarder.
/// </summary>
public class ConciergeControllerTests
{
    private static readonly Guid Platform = ConciergeController.PlatformTenantId;

    private static (VanAnDbContext Ctx, SqliteConnection Conn) NewDb()
    {
        var conn = new SqliteConnection($"DataSource=test_{Guid.NewGuid()};Mode=Memory;Cache=Shared");
        conn.Open();
        var efProvider = new ServiceCollection().AddEntityFrameworkSqlite().BuildServiceProvider();
        var options = new DbContextOptionsBuilder<VanAnDbContext>()
            .UseInternalServiceProvider(efProvider).UseSqlite(conn)
            .ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        var ctx = new VanAnDbContext(options);
        ctx.Database.EnsureCreated();
        return (ctx, conn);
    }

    private static ConciergeController NewController(
        Mock<ITenantSearchService> tenantSearch,
        Mock<IFeaturedProductSearchService> productSearch,
        Mock<IBackgroundServiceToggleService> toggle,
        VanAnDbContext ctx,
        bool configEnabled = true,
        bool forwarderEnabled = false,
        HttpMessageHandler? handler = null)
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Concierge:Enabled"] = configEnabled ? "true" : "false",
                // Forwarder enabled cần cả BaseUrl + secret — off để assert path degrade.
                ["TenantAi:BaseUrl"] = forwarderEnabled ? "http://vanan-ai.test/" : null,
                ["TenantAi:CtxSigningSecret"] = forwarderEnabled ? "test-secret-0123456789" : null,
            })
            .Build();

        var http = handler is null ? new HttpClient() : new HttpClient(handler);
        if (forwarderEnabled) http.BaseAddress = new Uri("http://vanan-ai.test/");
        var forwarder = new TenantAiForwarder(http, config, NullLogger<TenantAiForwarder>.Instance);

        return new ConciergeController(
            tenantSearch.Object,
            productSearch.Object,
            forwarder,
            new MemoryCache(new MemoryCacheOptions()),
            config,
            NullLogger<ConciergeController>.Instance,
            ctx,
            Mock.Of<IQRAttributionService>(),
            toggle.Object,
            metering: null);
    }

    private static bool GetBoolProp(IActionResult result, string name)
        => (bool)(result as OkObjectResult)!.Value!.GetType().GetProperty(name)!.GetValue(((OkObjectResult)result).Value)!;

    private static ConciergeChatRequest Req(string text = "tìm trà sữa")
        => new() { SessionId = "sess-1", MessageId = Guid.NewGuid().ToString("N"), Text = text };

    // ── Toggle OFF ──────────────────────────────────────────────────────────

    [Fact]
    public async Task Chat_ToggleOff_ReturnsAiDisabled_AndSkipsSearchAndForwarder()
    {
        var (ctx, conn) = NewDb();
        using var _ = conn;
        var tenantSearch = new Mock<ITenantSearchService>();
        var productSearch = new Mock<IFeaturedProductSearchService>();
        var toggle = new Mock<IBackgroundServiceToggleService>();
        toggle.Setup(t => t.IsEnabledAsync("AiConcierge", It.IsAny<CancellationToken>())).ReturnsAsync(false);
        var sut = NewController(tenantSearch, productSearch, toggle, ctx, forwarderEnabled: true);

        var result = await sut.Chat(Req());

        GetBoolProp(result, "aiEnabled").Should().BeFalse();
        tenantSearch.Verify(t => t.SearchAsync(It.IsAny<string?>(), It.IsAny<double?>(), It.IsAny<double?>(), It.IsAny<CancellationToken>()), Times.Never);
        productSearch.Verify(p => p.SearchAsync(It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Chat_ConfigOff_EvenWhenToggleOn_ReturnsAiDisabled()
    {
        var (ctx, conn) = NewDb();
        using var _ = conn;
        var toggle = new Mock<IBackgroundServiceToggleService>();
        toggle.Setup(t => t.IsEnabledAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);
        var sut = NewController(new Mock<ITenantSearchService>(), new Mock<IFeaturedProductSearchService>(),
            toggle, ctx, configEnabled: false);

        var result = await sut.Chat(Req());

        GetBoolProp(result, "aiEnabled").Should().BeFalse();
    }

    [Fact]
    public async Task WidgetConfig_ToggleOff_ReturnsAiDisabled()
    {
        var (ctx, conn) = NewDb();
        using var _ = conn;
        var toggle = new Mock<IBackgroundServiceToggleService>();
        toggle.Setup(t => t.IsEnabledAsync("AiConcierge", It.IsAny<CancellationToken>())).ReturnsAsync(false);
        var sut = NewController(new Mock<ITenantSearchService>(), new Mock<IFeaturedProductSearchService>(), toggle, ctx);

        var result = await sut.GetWidgetConfig();

        GetBoolProp(result, "aiEnabled").Should().BeFalse();
    }

    // ── Toggle ON — pipeline giữ nguyên ──────────────────────────────────────

    [Fact]
    public async Task WidgetConfig_ToggleOn_ReturnsEnabled()
    {
        var (ctx, conn) = NewDb();
        using var _ = conn;
        var toggle = new Mock<IBackgroundServiceToggleService>();
        toggle.Setup(t => t.IsEnabledAsync("AiConcierge", It.IsAny<CancellationToken>())).ReturnsAsync(true);
        var sut = NewController(new Mock<ITenantSearchService>(), new Mock<IFeaturedProductSearchService>(), toggle, ctx);

        var result = await sut.GetWidgetConfig();

        GetBoolProp(result, "aiEnabled").Should().BeTrue();
    }

    [Fact]
    public async Task Chat_ToggleOn_ForwarderDown_ReturnsDegradedFallback_NotError()
    {
        var (ctx, conn) = NewDb();
        using var _ = conn;
        var tenantSearch = new Mock<ITenantSearchService>();
        tenantSearch.Setup(t => t.SearchAsync(It.IsAny<string?>(), It.IsAny<double?>(), It.IsAny<double?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new TenantSearchResultDto());
        tenantSearch.Setup(t => t.SearchOfferingsAsync(It.IsAny<string?>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<PublicOfferingHitDto>());
        var productSearch = new Mock<IFeaturedProductSearchService>();
        productSearch.Setup(p => p.SearchAsync(It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new FeaturedProductSearchResult([], "none", null));
        var toggle = new Mock<IBackgroundServiceToggleService>();
        toggle.Setup(t => t.IsEnabledAsync("AiConcierge", It.IsAny<CancellationToken>())).ReturnsAsync(true);
        var sut = NewController(tenantSearch, productSearch, toggle, ctx, forwarderEnabled: false);

        var result = await sut.Chat(Req());

        GetBoolProp(result, "degraded").Should().BeTrue();
        var answer = ((OkObjectResult)result).Value!.GetType().GetProperty("answer")!.GetValue(((OkObjectResult)result).Value) as string;
        answer.Should().NotBeNullOrEmpty();
        tenantSearch.Verify(t => t.SearchAsync(It.IsAny<string?>(), It.IsAny<double?>(), It.IsAny<double?>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    // ── I5-P4 — Concierge:UsePlatformPipeline switch ────────────────────────

    private sealed class RecordingHandler(string responseBody) : HttpMessageHandler
    {
        public string? LastPath { get; private set; }
        public string? LastBody { get; private set; }
        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken ct)
        {
            LastPath = request.RequestUri?.AbsolutePath;
            LastBody = request.Content is null ? null : await request.Content.ReadAsStringAsync(ct);
            return new HttpResponseMessage(System.Net.HttpStatusCode.OK)
            {
                Content = new StringContent(responseBody, System.Text.Encoding.UTF8, "application/json")
            };
        }
    }

    private static (Mock<ITenantSearchService>, Mock<IFeaturedProductSearchService>, Mock<IBackgroundServiceToggleService>) EnabledDeps()
    {
        var tenantSearch = new Mock<ITenantSearchService>();
        tenantSearch.Setup(t => t.SearchAsync(It.IsAny<string?>(), It.IsAny<double?>(), It.IsAny<double?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new TenantSearchResultDto());
        tenantSearch.Setup(t => t.SearchOfferingsAsync(It.IsAny<string?>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<PublicOfferingHitDto>());
        var productSearch = new Mock<IFeaturedProductSearchService>();
        productSearch.Setup(p => p.SearchAsync(It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new FeaturedProductSearchResult([], "none", null));
        var toggle = new Mock<IBackgroundServiceToggleService>();
        toggle.Setup(t => t.IsEnabledAsync("AiConcierge", It.IsAny<CancellationToken>())).ReturnsAsync(true);
        return (tenantSearch, productSearch, toggle);
    }

    [Fact]
    public async Task Chat_PlatformTenant_PostsToV1Chat()
    {
        var (ctx, conn) = NewDb();
        using var _ = conn;
        var (tenantSearch, productSearch, toggle) = EnabledDeps();
        var handler = new RecordingHandler("{\"answer\":\"OK\",\"degraded\":false}");
        var sut = NewController(tenantSearch, productSearch, toggle, ctx,
            forwarderEnabled: true, handler: handler);

        var result = await sut.Chat(Req());

        GetBoolProp(result, "degraded").Should().BeFalse();
        handler.LastPath.Should().Be("/v1/chat");
    }
}
