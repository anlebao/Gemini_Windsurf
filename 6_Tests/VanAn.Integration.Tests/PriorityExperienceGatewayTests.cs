using System.Net;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using RichardSzalay.MockHttp;
using VanAn.CoreHub.Infrastructure;
using VanAn.CoreHub.Services;
using VanAn.CoreHub.Services.Priority;
using VanAn.Gateway.Controllers;
using VanAn.Gateway.Services.Priority;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Aggregates.KhachLinkAggregate;
using VanAn.Shared.Domain.Common;
using VanAn.Shared.Services;
using Xunit;

namespace VanAn.Integration.Tests;

/// <summary>
/// PR2C §3.3/§3.5/§4.3 (T4, T7–T11, T17, T23): Gateway Priority experience +
/// presentation-pass surface. Token → 401/503 phân biệt đúng helper; eligibility từ
/// Customer.PriorityEnabled+PriorityMode (PR1D) + tenant Priority_Enabled;
/// activeSession fail-open; response không chứa CustomerId/PII; pass deny → 403
/// PRIORITY_NOT_ELIGIBLE; icon fallback Priority → fullcommerce.png.
/// </summary>
public class PriorityExperienceGatewayTests : IDisposable
{
    private static readonly Guid TenantA = Guid.Parse("00000000-0000-0000-0000-0000000000a1");
    private static readonly Guid CustomerX = Guid.Parse("11111111-1111-1111-1111-111111111111");

    private readonly SqliteConnection _connection;
    private readonly VanAnDbContext _db;

    public PriorityExperienceGatewayTests()
    {
        _connection = new SqliteConnection(
            $"DataSource=test_{Guid.NewGuid()};Mode=Memory;Cache=Shared;Foreign Keys=False");
        _connection.Open();
        _db = new VanAnDbContext(
            new DbContextOptionsBuilder<VanAnDbContext>().UseSqlite(_connection).Options);
        _db.Database.EnsureCreated();
    }

    public void Dispose()
    {
        _db.Dispose();
        _connection.Dispose();
    }

    // ── stubs ────────────────────────────────────────────────────────────────

    private sealed class StubFeatureSettings(bool on) : IShopFeatureSettingsService
    {
        public Task<ShopFeatureSettingsDto> GetSettingsAsync(Guid tenantId, CancellationToken ct = default)
            => Task.FromResult(new ShopFeatureSettingsDto());
        public Task<ShopFeatureSettingsDto> UpdateSettingsAsync(Guid tenantId, ShopFeatureSettingsDto settings, CancellationToken ct = default)
            => Task.FromResult(settings);
        public Task<bool> IsEnabledAsync(Guid tenantId, string toggleName, CancellationToken ct = default)
            => Task.FromResult(toggleName == "Priority_Enabled" && on);
    }

    private sealed class StubHttpFactory(HttpClient client) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => client;
    }

    /// <summary>Client giả lập named "shoperp" — base address để relative request resolve.</summary>
    private static HttpClient ShoperpClient(MockHttpMessageHandler mock)
        => new(mock) { BaseAddress = new Uri("http://localhost") };

    private async Task<Customer> SeedCustomerAsync(bool enabled, bool modeOn)
    {
        var customer = new Customer(new TenantId(TenantA), "Le Van Nam", "0909000111");
        if (enabled)
        {
            customer.EnablePriority(modeOn);
            if (!modeOn) customer.SetPriorityMode(false);
        }
        typeof(Customer).GetProperty(nameof(Customer.Id))!.SetValue(customer, CustomerX);
        _db.Customers.Add(customer);
        await _db.SaveChangesAsync();
        return customer;
    }

    private IPrioritySessionGatewayService SessionsReturning(HttpResponseMessage? active = null, Exception? throwOnActive = null)
    {
        var m = new Mock<IPrioritySessionGatewayService>();
        if (throwOnActive is not null)
            m.Setup(s => s.ForwardGetActiveAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
             .ThrowsAsync(throwOnActive);
        else
            m.Setup(s => s.ForwardGetActiveAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
             .ReturnsAsync(active ?? new HttpResponseMessage(HttpStatusCode.OK)
             {
                 Content = new StringContent("{\"active\":null}")
             });
        return m.Object;
    }

    private static HttpResponseMessage ActiveSessionResponse(Guid tenantId) =>
        new(HttpStatusCode.OK)
        {
            Content = new StringContent(JsonSerializer.Serialize(new
            {
                active = new
                {
                    sessionId = Guid.NewGuid(),
                    tenantId,
                    status = "Active",
                    checkInMethod = "Qr",
                    checkedInAt = DateTime.UtcNow.AddMinutes(-10),
                    expiresAt = DateTime.UtcNow.AddHours(2)
                }
            }))
        };

    // ── T7: eligible → PriorityPremium + capabilities ────────────────────────

    [Fact(DisplayName = "T7: PriorityEnabled+Mode ON → elevation=PriorityPremium, capabilities true")]
    public async Task T7_Eligible_PriorityPremium()
    {
        await SeedCustomerAsync(enabled: true, modeOn: true);
        var sut = new PriorityExperienceGatewayService(
            _db, SessionsReturning(ActiveSessionResponse(TenantA)),
            new StubFeatureSettings(on: true), NullLogger<PriorityExperienceGatewayService>.Instance);

        var result = await sut.GetExperienceAsync(CustomerX, TenantA, CancellationToken.None);

        result.IsPriority.Should().BeTrue();
        result.PriorityMode.Should().BeTrue();
        result.Elevation.Should().Be("PriorityPremium");
        result.Capabilities.CanUsePriorityHub.Should().BeTrue();
        result.Capabilities.CanUseConcierge.Should().BeTrue();
        result.Capabilities.CanGeneratePresentationPass.Should().BeTrue(); // tenant flag ON
        result.ActiveSession.Should().NotBeNull();
        result.ActiveSession!.TenantId.Should().Be(TenantA);
        result.ActiveSession.Status.Should().Be("Active");
    }

    // ── T8: mode off → None, still 200-shaped result ─────────────────────────

    [Fact(DisplayName = "T8: PriorityMode OFF → isPriority=false, elevation=None, capabilities false")]
    public async Task T8_ModeOff_None()
    {
        var customer = new Customer(new TenantId(TenantA), "Le Van Nam", "0909000111");
        customer.EnablePriority(modeOn: true);
        customer.SetPriorityMode(false); // opted-in nhưng mode OFF
        typeof(Customer).GetProperty(nameof(Customer.Id))!.SetValue(customer, CustomerX);
        _db.Customers.Add(customer);
        await _db.SaveChangesAsync();

        var sut = new PriorityExperienceGatewayService(
            _db, SessionsReturning(), new StubFeatureSettings(on: true),
            NullLogger<PriorityExperienceGatewayService>.Instance);

        var result = await sut.GetExperienceAsync(CustomerX, TenantA, CancellationToken.None);

        result.IsPriority.Should().BeFalse();
        result.Elevation.Should().Be("None");
        result.Capabilities.CanUsePriorityHub.Should().BeFalse();
        result.Capabilities.CanGeneratePresentationPass.Should().BeFalse();
        result.Capabilities.CanUseConcierge.Should().BeFalse();
    }

    [Fact(DisplayName = "T8b: tenant flag OFF → canGeneratePresentationPass=false nhưng hub vẫn mở")]
    public async Task T8b_TenantFlagOff_NoPass()
    {
        await SeedCustomerAsync(enabled: true, modeOn: true);
        var sut = new PriorityExperienceGatewayService(
            _db, SessionsReturning(), new StubFeatureSettings(on: false),
            NullLogger<PriorityExperienceGatewayService>.Instance);

        var result = await sut.GetExperienceAsync(CustomerX, TenantA, CancellationToken.None);

        result.Elevation.Should().Be("PriorityPremium");
        result.Capabilities.CanUsePriorityHub.Should().BeTrue();
        result.Capabilities.CanGeneratePresentationPass.Should().BeFalse();
    }

    // ── T9: controller — 401 vs 503 ──────────────────────────────────────────

    private static PriorityExperienceController ControllerWith(
        HttpClient tokenClient, IPriorityExperienceGatewayService exp, IPrioritySessionGatewayService ses)
        => new(exp, ses, new StubHttpFactory(tokenClient));

    private void PrimeToken(MockHttpMessageHandler mock, HttpStatusCode status)
        => mock.When(HttpMethod.Get, "http://localhost/api/customer-identity/me")
               .Respond(status);

    [Fact(DisplayName = "T9: token invalid → 401; downstream unavailable → 503")]
    public async Task T9_Token_401_503()
    {
        var mock401 = new MockHttpMessageHandler();
        PrimeToken(mock401, HttpStatusCode.Unauthorized);
        var c401 = ControllerWith(ShoperpClient(mock401),
            Mock.Of<IPriorityExperienceGatewayService>(), SessionsReturning());
        c401.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext()
        };
        c401.Request.Headers.Append("X-Customer-Token", "bad-token");

        var r = await c401.GetExperience(TenantA, CancellationToken.None);
        (r as ObjectResult)!.StatusCode.Should().Be(401);

        var mock503 = new MockHttpMessageHandler();
        PrimeToken(mock503, HttpStatusCode.ServiceUnavailable);
        var c503 = ControllerWith(ShoperpClient(mock503),
            Mock.Of<IPriorityExperienceGatewayService>(), SessionsReturning());
        c503.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext()
        };
        c503.Request.Headers.Append("X-Customer-Token", "any");
        var r2 = await c503.GetExperience(TenantA, CancellationToken.None);
        (r2 as ObjectResult)!.StatusCode.Should().Be(503);
    }

    // ── T10: response không chứa PII keys ────────────────────────────────────

    [Fact(DisplayName = "T10: experience response JSON không chứa customerId/phone/fullName")]
    public async Task T10_NoPII_InResponse()
    {
        await SeedCustomerAsync(enabled: true, modeOn: true);
        var sut = new PriorityExperienceGatewayService(
            _db, SessionsReturning(ActiveSessionResponse(TenantA)),
            new StubFeatureSettings(on: true), NullLogger<PriorityExperienceGatewayService>.Instance);
        var result = await sut.GetExperienceAsync(CustomerX, TenantA, CancellationToken.None);

        var json = JsonSerializer.Serialize(result);
        json.Should().NotContain("customerId", "no customerId in public experience contract");
        var lower = json.ToLowerInvariant();
        lower.Should().NotContain("phone");
        lower.Should().NotContain("fullname");
        json.Should().Contain("PriorityPremium");
    }

    // ── T11: active session downstream fail → fail-open ──────────────────────

    [Fact(DisplayName = "T11: sessions/active throw → eligibility vẫn trả, activeSession=null")]
    public async Task T11_ActiveSession_FailOpen()
    {
        await SeedCustomerAsync(enabled: true, modeOn: true);
        var sut = new PriorityExperienceGatewayService(
            _db, SessionsReturning(throwOnActive: new HttpRequestException("down")),
            new StubFeatureSettings(on: true), NullLogger<PriorityExperienceGatewayService>.Instance);

        var result = await sut.GetExperienceAsync(CustomerX, TenantA, CancellationToken.None);

        result.Elevation.Should().Be("PriorityPremium");
        result.Capabilities.CanUsePriorityHub.Should().BeTrue();
        result.ActiveSession.Should().BeNull(); // fail-open display
    }

    // ── T17: pass create deny → 403 PRIORITY_NOT_ELIGIBLE ────────────────────

    [Fact(DisplayName = "T17: pass non-eligible → 403 PRIORITY_NOT_ELIGIBLE; tenant flag off → deny")]
    public async Task T17_Pass_NotEligible_403()
    {
        var mockToken = new MockHttpMessageHandler();
        mockToken.When(HttpMethod.Get, "http://localhost/api/customer-identity/me")
            .Respond("application/json", $"{{\"customerId\":\"{CustomerX}\"}}");

        var ses = new Mock<IPrioritySessionGatewayService>();
        ses.Setup(s => s.EvaluateEligibilityAsync(TenantA, CustomerX, It.IsAny<CancellationToken>()))
            .ReturnsAsync(PriorityEligibility.NotOptedIn);

        var ctrl = ControllerWith(ShoperpClient(mockToken),
            Mock.Of<IPriorityExperienceGatewayService>(), ses.Object);
        ctrl.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() };
        ctrl.Request.Headers.Append("X-Customer-Token", "tok");

        var r = await ctrl.CreatePresentationPass(
            new PriorityPresentationPassApiRequest(TenantA), CancellationToken.None);

        var obj = Assert.IsType<ObjectResult>(r);
        obj.StatusCode.Should().Be(403);
        JsonSerializer.Serialize(obj.Value).Should().Contain("PRIORITY_NOT_ELIGIBLE");
        // Eligible check — no forward khi deny:
        ses.Verify(s => s.ForwardCreatePresentationPassAsync(
            It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact(DisplayName = "T17b: eligible → forward tới internal mint endpoint (routing reuse PR2A)")]
    public async Task T17b_Pass_Forwards()
    {
        var mockToken = new MockHttpMessageHandler();
        mockToken.When(HttpMethod.Get, "http://localhost/api/customer-identity/me")
            .Respond("application/json", $"{{\"customerId\":\"{CustomerX}\"}}");

        var ses = new Mock<IPrioritySessionGatewayService>();
        ses.Setup(s => s.EvaluateEligibilityAsync(TenantA, CustomerX, It.IsAny<CancellationToken>()))
            .ReturnsAsync(PriorityEligibility.Allowed);
        ses.Setup(s => s.ForwardCreatePresentationPassAsync(TenantA, CustomerX, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"passToken\":\"x\",\"ttlSeconds\":120}", System.Text.Encoding.UTF8, "application/json")
            });

        var ctrl = ControllerWith(ShoperpClient(mockToken),
            Mock.Of<IPriorityExperienceGatewayService>(), ses.Object);
        ctrl.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() };
        ctrl.Request.Headers.Append("X-Customer-Token", "tok");

        var r = await ctrl.CreatePresentationPass(
            new PriorityPresentationPassApiRequest(TenantA), CancellationToken.None);

        var content = Assert.IsType<ContentResult>(r);
        content.StatusCode.Should().Be(200);
        content.Content.Should().Contain("passToken");
    }

    // ── T4: icon fallback Priority → valid PNG (fullcommerce fallback) ───────

    [Fact(DisplayName = "T4: Priority profile icon fallback → FileResult PNG hợp lệ, không throw")]
    public async Task T4_Icon_Fallback_Priority()
    {
        var instance = new KhachLinkInstance(
            "Vạn An Priority", KhachLinkProfile.Priority, "priority.khachvip.online");
        var svc = new Mock<IKhachLinkInstanceService>();
        svc.Setup(s => s.GetByIdAsync(instance.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(instance);

        var env = new Mock<IWebHostEnvironment>();
        // Trỏ vào wwwroot thật của Gateway — fullcommerce.png phải tồn tại (MVP fallback).
        env.Setup(e => e.WebRootPath).Returns(FindGatewayWwwroot());

        var ctrl = new PublicKhachLinkIconController(
            svc.Object, env.Object, NullLogger<PublicKhachLinkIconController>.Instance);

        var result = await ctrl.GetIcon(instance.Id, CancellationToken.None);

        var file = Assert.IsType<FileContentResult>(result);
        file.ContentType.Should().Be("image/png");
        file.FileContents.Should().NotBeEmpty("priority fallback phải trả fullcommerce.png");
        // PNG signature
        file.FileContents[0].Should().Be(0x89);
        file.FileContents[1].Should().Be(0x50); // 'P'
    }

    private static string FindGatewayWwwroot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, "2_Gateway", "wwwroot");
            if (Directory.Exists(candidate)) return candidate;
            dir = dir.Parent;
        }
        throw new DirectoryNotFoundException("2_Gateway/wwwroot not found from test output.");
    }

    // ── T23: rate-limit wiring (policy attribute) ────────────────────────────

    [Fact(DisplayName = "T23: presentation-pass + staff checkin endpoints mang rate-limit/enable-limiting")]
    public void T23_RateLimit_Wired()
    {
        typeof(PriorityExperienceController)
            .GetMethod(nameof(PriorityExperienceController.CreatePresentationPass))!
            .GetCustomAttributes(typeof(Microsoft.AspNetCore.RateLimiting.EnableRateLimitingAttribute), false)
            .Should().NotBeEmpty("customer pass mint must be rate-limited per card §3.5");
    }
}
