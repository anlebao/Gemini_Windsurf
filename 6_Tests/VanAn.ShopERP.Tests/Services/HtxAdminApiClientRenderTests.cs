using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Moq.Protected;
using VanAn.CoreHub.Services;
using VanAn.ShopERP.Services;
using VanAn.ShopERP.Tests.Components;
using Xunit;

namespace VanAn.ShopERP.Tests.Services;

/// <summary>
/// Regression test — demo bug 2026-12-24: RenderDocumentAsync + CloneTemplateAsync truyền
/// JsonContent.Create(...) làm body cho CreateRequestAsync → bị wrap 2 lần
/// (JsonContent.Create(JsonContent)) → NotSupportedException
/// "Serialization and deserialization of 'System.Type' instances is not supported. Path: $.ObjectType."
/// phía CLIENT trước khi request rời máy — server không hề nhận được request.
/// Test này assert body gửi đi là JSON hợp lệ với đúng fields, không throw.
/// </summary>
public class HtxAdminApiClientRenderTests
{
    private static (HtxAdminApiClient Client, Mock<HttpMessageHandler> Handler) CreateClient()
    {
        var handler = new Mock<HttpMessageHandler>();
        handler.Protected()
            .Setup<Task<HttpResponseMessage>>("SendAsync", ItExpr.IsAny<HttpRequestMessage>(), ItExpr.IsAny<CancellationToken>())
            .ReturnsAsync(() => new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    """
                    {"id":"11111111-1111-1111-1111-111111111111","templateId":"22222222-2222-2222-2222-222222222222",
                     "templateVersion":1,"title":"t","paramsJson":"{}","sourceRef":null,"renderedMarkdown":"x",
                     "renderedHash":"0123456789abcdef0123456789abcdef","generatedByUserId":null,"generatedAt":"2026-01-01T00:00:00Z"}
                    """,
                    System.Text.Encoding.UTF8, "application/json")
            });
        var httpClient = new HttpClient(handler.Object);
        var httpFactory = new Mock<IHttpClientFactory>();
        httpFactory.Setup(f => f.CreateClient("GatewayClient")).Returns(httpClient);
        var jwt = new Mock<IJwtTokenService>();
        jwt.Setup(j => j.GenerateToken(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<Guid>(), It.IsAny<System.Collections.Generic.IEnumerable<System.Security.Claims.Claim>?>(), It.IsAny<int?>(), It.IsAny<TimeSpan?>()))
            .Returns("test-token");
        var client = new HtxAdminApiClient(
            httpFactory.Object, new ConfigurationBuilder().Build(), jwt.Object,
            new TestAuthenticationStateProvider(), NullLogger<HtxAdminApiClient>.Instance);
        return (client, handler);
    }

    [Fact]
    public async Task RenderDocumentAsync_SendsValidJsonBody_DoesNotThrowTypeSerializationError()
    {
        var (client, handler) = CreateClient();
        var templateId = Guid.NewGuid();
        var htxTenantId = Guid.NewGuid();

        // Trước fix: throw NotSupportedException "…'System.Type'…Path: $.ObjectType." ngay tại đây.
        var result = await client.RenderDocumentAsync(
            templateId, htxTenantId, new Dictionary<string, string> { ["ten_htx"] = "HTX Test" });

        Assert.NotNull(result);

        // Assert body thật sự gửi đi là JSON đúng contract (không phải serialization của HttpContent object).
        HttpRequestMessage? captured = null;
        handler.Protected().Verify(
            "SendAsync", Times.Once(),
            ItExpr.Is<HttpRequestMessage>(r => Capture(r, out captured)),
            ItExpr.IsAny<CancellationToken>());
        Assert.NotNull(captured);
        var body = await captured!.Content!.ReadAsStringAsync();
        using var doc = JsonDocument.Parse(body);
        Assert.Equal(htxTenantId, doc.RootElement.GetProperty("htxTenantId").GetGuid());
        Assert.Equal("HTX Test", doc.RootElement.GetProperty("params").GetProperty("ten_htx").GetString());
    }

    [Fact]
    public async Task CloneTemplateAsync_SendsValidJsonBody()
    {
        // Clone có cùng bug double-wrap. Response clone là DocumentTemplateApiDto —
        // ở đây chỉ cần không throw Type-serialization là đã chứng minh request serialize được.
        var handler = new Mock<HttpMessageHandler>();
        handler.Protected()
            .Setup<Task<HttpResponseMessage>>("SendAsync", ItExpr.IsAny<HttpRequestMessage>(), ItExpr.IsAny<CancellationToken>())
            .ReturnsAsync(() => new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    """
                    {"id":"33333333-3333-3333-3333-333333333333","code":"c","name":"n","kind":"DieuLe","version":1,
                     "effectiveFrom":"2026-01-01T00:00:00Z","sector":"Common","parentCode":null,"bodyMarkdown":"x",
                     "paramSchemaJson":"[]","scope":0,"isPlatformDefault":false,"isActive":true}
                    """,
                    System.Text.Encoding.UTF8, "application/json")
            });
        var httpClient = new HttpClient(handler.Object);
        var httpFactory = new Mock<IHttpClientFactory>();
        httpFactory.Setup(f => f.CreateClient("GatewayClient")).Returns(httpClient);
        var jwt = new Mock<IJwtTokenService>();
        jwt.Setup(j => j.GenerateToken(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<Guid>(), It.IsAny<System.Collections.Generic.IEnumerable<System.Security.Claims.Claim>?>(), It.IsAny<int?>(), It.IsAny<TimeSpan?>()))
            .Returns("test-token");
        var client = new HtxAdminApiClient(
            httpFactory.Object, new ConfigurationBuilder().Build(), jwt.Object,
            new TestAuthenticationStateProvider(), NullLogger<HtxAdminApiClient>.Instance);

        var ex = await Record.ExceptionAsync(() =>
            client.CloneTemplateAsync(Guid.NewGuid(), Guid.NewGuid()));
        Assert.Null(ex);
    }

    private static bool Capture(HttpRequestMessage r, out HttpRequestMessage? captured)
    {
        captured = r;
        return true;
    }
}
