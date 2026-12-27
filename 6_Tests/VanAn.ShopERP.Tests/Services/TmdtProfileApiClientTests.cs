using System.Net;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using VanAn.CoreHub.Services;
using VanAn.CoreHub.Services.Compliance;
using VanAn.ShopERP.Services;
using Xunit;

namespace VanAn.ShopERP.Tests.Services;

public sealed class TmdtProfileApiClientTests
{
    private static readonly Guid TestUserId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid TestTenantId = Guid.Parse("22222222-2222-2222-2222-222222222222");

    private sealed class StubAuthStateProvider(string role) : AuthenticationStateProvider
    {
        public override Task<AuthenticationState> GetAuthenticationStateAsync()
        {
            Claim[] claims =
            [
                new("sub", TestUserId.ToString()),
                new("email", "shop@vanan.vn"),
                new(ClaimTypes.Role, role),
                new("tenant_id", TestTenantId.ToString())
            ];
            return Task.FromResult(new AuthenticationState(new ClaimsPrincipal(new ClaimsIdentity(claims, "test"))));
        }
    }

    private sealed class CapturingHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        public HttpRequestMessage? LastRequest { get; private set; }
        public string? LastBody { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            LastRequest = request;
            if (request.Content is not null)
                LastBody = await request.Content.ReadAsStringAsync(cancellationToken);
            return responder(request);
        }
    }

    private static TmdtProfileApiClient CreateClient(
        CapturingHandler handler,
        string role,
        Mock<IJwtTokenService>? jwtMock = null)
    {
        jwtMock ??= new Mock<IJwtTokenService>();
        jwtMock.Setup(j => j.GenerateToken(TestUserId, "shop@vanan.vn", role, TestTenantId, null, null, null))
            .Returns("test-jwt-token");

        HttpClient httpClient = new(handler);
        Mock<IHttpClientFactory> factory = new();
        factory.Setup(f => f.CreateClient("GatewayClient")).Returns(httpClient);

        IConfiguration config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Gateway:BaseUrl"] = "http://gateway.local" })
            .Build();

        return new TmdtProfileApiClient(
            factory.Object,
            config,
            jwtMock.Object,
            new StubAuthStateProvider(role),
            NullLogger<TmdtProfileApiClient>.Instance);
    }

    [Fact]
    public async Task GetProfileAsync_WhenNotFound_ReturnsSuccessWithNullProfile()
    {
        CapturingHandler handler = new(_ => new HttpResponseMessage(HttpStatusCode.NotFound));
        TmdtProfileApiClient client = CreateClient(handler, "Owner");

        TmdtProfileLoadResult result = await client.GetProfileAsync();

        result.Success.Should().BeTrue();
        result.Profile.Should().BeNull();
        handler.LastRequest!.Method.Should().Be(HttpMethod.Get);
        handler.LastRequest.RequestUri!.PathAndQuery.Should().Be("/api/v1/tenants/me/legal-profile");
        handler.LastRequest.Headers.Authorization!.Parameter.Should().Be("test-jwt-token");
    }

    [Fact]
    public async Task GetProfileAsync_PreservesUserRoleWhenMintingJwt()
    {
        Mock<IJwtTokenService> jwtMock = new();
        CapturingHandler handler = new(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(JsonSerializer.Serialize(new
            {
                sellerType = "ca-nhan",
                representativeName = "Nguyễn Văn A",
                cccd = "********1234",
                ispName = "Viettel IDC",
                launchDate = "01/06/2026",
                dossierStatus = "IntakeDone",
                updatedAt = DateTime.UtcNow
            }), Encoding.UTF8, "application/json")
        });

        TmdtProfileApiClient client = CreateClient(handler, "Staff", jwtMock);

        TmdtProfileLoadResult result = await client.GetProfileAsync();

        result.Success.Should().BeTrue();
        result.Profile.Should().NotBeNull();
        result.Profile!.Cccd.Should().Be("********1234");
        jwtMock.Verify(j => j.GenerateToken(TestUserId, "shop@vanan.vn", "Staff", TestTenantId, null, null, null), Times.Once);
    }

    [Fact]
    public async Task SaveProfileAsync_WhenBadRequest_ParsesValidationErrorsDictionary()
    {
        string errorPayload = JsonSerializer.Serialize(new
        {
            error = "Dữ liệu hồ sơ pháp lý không hợp lệ.",
            errors = new Dictionary<string, string>
            {
                ["cccd"] = "cccd phải gồm đúng 12 chữ số khi sellerType là ca-nhan.",
                ["taxCode"] = "Mã số thuế phải là 10 số. Cập nhật trong cài đặt cửa hàng."
            }
        });
        CapturingHandler handler = new(_ => new HttpResponseMessage(HttpStatusCode.BadRequest)
        {
            Content = new StringContent(errorPayload, Encoding.UTF8, "application/json")
        });

        TmdtProfileApiClient client = CreateClient(handler, "Owner");

        TmdtProfileSaveResult result = await client.SaveProfileAsync(new SaveLegalProfileRequest
        {
            SellerType = "ca-nhan",
            Cccd = "123"
        });

        result.Success.Should().BeFalse();
        result.ErrorMessage.Should().Be("Dữ liệu hồ sơ pháp lý không hợp lệ.");
        result.ValidationErrors.Should().NotBeNull();
        result.ValidationErrors!["cccd"].Should().Contain("12 chữ số");
        result.ValidationErrors["taxCode"].Should().Contain("Cập nhật trong cài đặt cửa hàng");
    }
}
