using System.Net;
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
/// Regression — demo bug 2026-12-23: generate-pack trả 422 `{error:"Hồ sơ chưa hợp lệ…"}`
/// (singular) nhưng client chỉ parse `{errors:[...]}` (plural) → message thật bị nuốt,
/// user chỉ thấy "generate-pack failed" vô nghĩa. Assert cả 2 shape đều lộ message gốc.
/// </summary>
public class BizRegApiClientErrorTests
{
    private static BizRegApiClient CreateClient(HttpStatusCode status, string body)
    {
        var handler = new Mock<HttpMessageHandler>();
        handler.Protected()
            .Setup<Task<HttpResponseMessage>>("SendAsync", ItExpr.IsAny<HttpRequestMessage>(), ItExpr.IsAny<CancellationToken>())
            .ReturnsAsync(() => new HttpResponseMessage(status)
            {
                Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json")
            });
        var httpFactory = new Mock<IHttpClientFactory>();
        httpFactory.Setup(f => f.CreateClient("GatewayClient")).Returns(new HttpClient(handler.Object));
        var jwt = new Mock<IJwtTokenService>();
        jwt.Setup(j => j.GenerateToken(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<Guid>(),
                It.IsAny<System.Collections.Generic.IEnumerable<System.Security.Claims.Claim>?>(), It.IsAny<int?>(), It.IsAny<TimeSpan?>()))
            .Returns("test-token");
        return new BizRegApiClient(httpFactory.Object, new ConfigurationBuilder().Build(), jwt.Object,
            new TestAuthenticationStateProvider(), NullLogger<BizRegApiClient>.Instance);
    }

    [Fact]
    public async Task GeneratePack_SingularErrorShape_MessageSurfaced()
    {
        var client = CreateClient(HttpStatusCode.UnprocessableEntity,
            """{"error":"Hồ sơ chưa hợp lệ — không thể sinh pack: [G10] cần ≥5 thành viên"}""");

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(
            () => client.GeneratePackAsync(Guid.NewGuid()));

        Assert.Contains("Hồ sơ chưa hợp lệ", ex.Message);
        Assert.Contains("G10", ex.Message);
        Assert.DoesNotContain("generate-pack failed", ex.Message);
    }

    [Fact]
    public async Task GeneratePack_PluralErrorsShape_MessageSurfaced()
    {
        var client = CreateClient(HttpStatusCode.UnprocessableEntity,
            """{"errors":["lỗi một","lỗi hai"]}""");

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(
            () => client.GeneratePackAsync(Guid.NewGuid()));

        Assert.Contains("lỗi một", ex.Message);
        Assert.Contains("lỗi hai", ex.Message);
    }

    [Fact]
    public async Task GeneratePack_UnparseableBody_FallbackHasStatusCode()
    {
        var client = CreateClient(HttpStatusCode.InternalServerError, "not-json");

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(
            () => client.GeneratePackAsync(Guid.NewGuid()));

        Assert.Contains("500", ex.Message);
    }

    [Fact]
    public async Task UpdateProfile_SingularErrorShape_MessageSurfaced()
    {
        var client = CreateClient(HttpStatusCode.UnprocessableEntity,
            """{"error":"profile json không hợp lệ"}""");

        var errs = await client.UpdateProfileAsync(Guid.NewGuid(), "{}");

        Assert.Contains("profile json không hợp lệ", string.Join("; ", errs));
    }
}
