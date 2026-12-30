using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using VanAn.Gateway.Services.Priority;
using Xunit;

namespace VanAn.Core.Tests.Priority;

/// <summary>
/// PR-C: server-side auto-resolution active session khi tạo order.
/// Contract: server authoritative — null khi không session / downstream lỗi / session
/// hết hạn / tenant mismatch. KHÔNG bao giờ propagate exception (fail-open).
/// </summary>
public class PriorityOrderSessionResolverTests
{
    private static readonly Guid TenantId = Guid.NewGuid();
    private static readonly Guid CustomerId = Guid.NewGuid();
    private static readonly Guid SessionId = Guid.NewGuid();

    private static Mock<IPrioritySessionGatewayService> SessionsReturning(HttpResponseMessage resp)
    {
        var m = new Mock<IPrioritySessionGatewayService>();
        m.Setup(x => x.ForwardGetActiveAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(resp);
        return m;
    }

    private static HttpResponseMessage ActiveJson(Guid sessionId, Guid tenantId, DateTime expiresAt)
    {
        var payload = new
        {
            active = new
            {
                sessionId,
                tenantId,
                status = "Active",
                checkInMethod = "Geofence",
                checkedInAt = DateTime.UtcNow.AddHours(-1),
                expiresAt
            }
        };
        var resp = new HttpResponseMessage(HttpStatusCode.OK);
        resp.Content = JsonContent.Create(payload);
        return resp;
    }

    private static PriorityOrderSessionResolver Sut(Mock<IPrioritySessionGatewayService> sessions)
        => new(sessions.Object, NullLogger<PriorityOrderSessionResolver>.Instance);

    [Fact(DisplayName = "PR-C T1: active session hợp lệ → resolve đúng sessionId")]
    public async Task ActiveSession_ReturnsSessionId()
    {
        var sessions = SessionsReturning(ActiveJson(SessionId, TenantId, DateTime.UtcNow.AddHours(3)));
        var result = await Sut(sessions).ResolveActiveSessionIdAsync(TenantId, CustomerId, CancellationToken.None);
        result.Should().Be(SessionId);
    }

    [Fact(DisplayName = "PR-C T2: không có active session (active=null) → null")]
    public async Task NoActiveSession_ReturnsNull()
    {
        var resp = new HttpResponseMessage(HttpStatusCode.OK);
        resp.Content = JsonContent.Create(new { active = (object?)null });
        var sessions = SessionsReturning(resp);
        var result = await Sut(sessions).ResolveActiveSessionIdAsync(TenantId, CustomerId, CancellationToken.None);
        result.Should().BeNull();
    }

    [Fact(DisplayName = "PR-C T3: downstream 500 → null, không throw (fail-open)")]
    public async Task DownstreamError_ReturnsNull()
    {
        var sessions = SessionsReturning(new HttpResponseMessage(HttpStatusCode.InternalServerError));
        var result = await Sut(sessions).ResolveActiveSessionIdAsync(TenantId, CustomerId, CancellationToken.None);
        result.Should().BeNull();
    }

    [Fact(DisplayName = "PR-C T4: downstream throw HttpRequestException → null, không propagate")]
    public async Task DownstreamThrows_ReturnsNull()
    {
        var m = new Mock<IPrioritySessionGatewayService>();
        m.Setup(x => x.ForwardGetActiveAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new HttpRequestException("connection refused"));
        var result = await Sut(m).ResolveActiveSessionIdAsync(TenantId, CustomerId, CancellationToken.None);
        result.Should().BeNull();
    }

    [Fact(DisplayName = "PR-C T5: session tenant mismatch (response tenant khác request) → null")]
    public async Task TenantMismatch_ReturnsNull()
    {
        var sessions = SessionsReturning(ActiveJson(SessionId, Guid.NewGuid(), DateTime.UtcNow.AddHours(3)));
        var result = await Sut(sessions).ResolveActiveSessionIdAsync(TenantId, CustomerId, CancellationToken.None);
        result.Should().BeNull();
    }

    [Fact(DisplayName = "PR-C T6: session đã hết hạn (expiresAt trong quá khứ) → null — defence-in-depth")]
    public async Task ExpiredSession_ReturnsNull()
    {
        var sessions = SessionsReturning(ActiveJson(SessionId, TenantId, DateTime.UtcNow.AddMinutes(-5)));
        var result = await Sut(sessions).ResolveActiveSessionIdAsync(TenantId, CustomerId, CancellationToken.None);
        result.Should().BeNull();
    }
}
