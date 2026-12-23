using System.Net;
using System.Reflection;
using System.Security.Claims;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using RichardSzalay.MockHttp;
using VanAn.CoreHub.Services;
using VanAn.CoreHub.Services.Booking;
using VanAn.Gateway.Controllers;
using VanAn.Gateway.Services.Priority;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Common;
using Tenant = VanAn.Shared.Domain.Aggregates.TenantAggregate.Tenant;
using BookingEntity = VanAn.Shared.Domain.Booking;

namespace VanAn.Integration.Tests;

/// <summary>
/// PR2A §4.3/§4.5 (T21, T25, T26, T32): NATS subject literal, booking check-in hook
/// (degraded + method Booking + idempotency booking-checkin:{id}) y routing multi-VPS
/// hacia ShopInstance.BaseUrl — sin claim de token portability (OQ-5).
/// </summary>
public class PriorityCheckInGatewayTests
{
    private static readonly Guid TenantA = Guid.Parse("00000000-0000-0000-0000-0000000000a1");
    private static readonly Guid CustomerX = Guid.Parse("11111111-1111-1111-1111-111111111111");

    // ── T21: NATS subject convention literal ─────────────────────────────────

    [Fact(DisplayName = "T21: BuildSubject camel-split → vanan.shoperp.priority.*")]
    public void T21_Nats_Subject_Literal()
    {
        var method = typeof(VanAn.CoreHub.Services.NatsSyncWorker)
            .GetMethod("BuildSubject", BindingFlags.NonPublic | BindingFlags.Static)
            ?? throw new InvalidOperationException("BuildSubject not found");

        var checkIn = (string)method.Invoke(null, new object?[] { "PriorityCheckInCompleted", "shoperp", null })!;
        var ended = (string)method.Invoke(null, new object?[] { "PrioritySessionEnded", "shoperp", null })!;

        checkIn.Should().Be("vanan.shoperp.priority.check.in.completed");
        ended.Should().Be("vanan.shoperp.priority.session.ended");
    }

    // ── T25/T26: booking check-in hook ───────────────────────────────────────

    private TenantBookingController BuildController(
        Mock<IBookingService> booking,
        Mock<IPrioritySessionGatewayService> priority,
        Guid tenantClaim)
    {
        var db = new VanAnDbContext(
            new DbContextOptionsBuilder<VanAnDbContext>().UseSqlite("Data Source=:memory:").Options);
        var config = new ConfigurationBuilder().Build();
        var controller = new TenantBookingController(
            booking.Object,
            new Mock<IStaffService>().Object,
            new Mock<IOfferingService>().Object,
            new Mock<IAvailabilityService>().Object,
            new Mock<IBookingFinancialService>().Object,
            new Mock<IQRAttributionService>().Object,
            new Mock<ICommissionService>().Object,
            priority.Object,
            db,
            config,
            NullLogger<TenantBookingController>.Instance);

        var user = new ClaimsPrincipal(new ClaimsIdentity(
            new[] { new Claim("tenant_id", tenantClaim.ToString()) }, "test"));
        controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext { User = user }
        };
        return controller;
    }

    private static BookingEntity BookingWithCustomer(TenantId tenantId, Guid customerId)
        => new(tenantId, "BK-TEST", Guid.NewGuid(), "Corte", 60, 150_000m,
            DateTime.UtcNow.AddHours(1), DateTime.UtcNow.AddHours(2), 150_000m,
            customerId: customerId);

    [Fact(DisplayName = "T25: priority downstream falla → booking check-in sigue OK (degraded)")]
    public async Task T25_BookingHook_Degraded()
    {
        var tenant = new TenantId(TenantA);
        var booking = BookingWithCustomer(tenant, CustomerX);
        var bookingSvc = new Mock<IBookingService>();
        bookingSvc.Setup(b => b.CheckInAsync(tenant, booking.Id, null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(booking);
        var priority = new Mock<IPrioritySessionGatewayService>();
        priority.Setup(p => p.CheckInFromBookingAsync(It.IsAny<TenantId>(), It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>(), It.IsAny<string?>()))
            .ThrowsAsync(new HttpRequestException("shoperp down"));

        var ctrl = BuildController(bookingSvc, priority, TenantA);
        var result = await ctrl.CheckIn(booking.Id);

        result.Result.Should().BeOfType<OkObjectResult>(); // booking NO falla
        var dto = Assert.IsType<BookingQueueItemDto>(((OkObjectResult)result.Result!).Value);
        dto.Status.Should().Be(booking.Status);
    }

    [Fact(DisplayName = "T26: hook llama orchestrator con bookingId+customerId (method Booking, idempotency interna)")]
    public async Task T26_BookingHook_CallsOrchestrator()
    {
        var tenant = new TenantId(TenantA);
        var booking = BookingWithCustomer(tenant, CustomerX);
        var bookingSvc = new Mock<IBookingService>();
        bookingSvc.Setup(b => b.CheckInAsync(tenant, booking.Id, null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(booking);
        var priority = new Mock<IPrioritySessionGatewayService>();

        var ctrl = BuildController(bookingSvc, priority, TenantA);
        var result = await ctrl.CheckIn(booking.Id);

        result.Result.Should().BeOfType<OkObjectResult>();
        priority.Verify(p => p.CheckInFromBookingAsync(
            tenant, booking.Id, CustomerX, It.IsAny<CancellationToken>(), null), Times.Once);
    }

    [Fact(DisplayName = "T26b: booking SIN CustomerId → no llama orchestrator")]
    public async Task T26b_BookingHook_NoCustomer_Skips()
    {
        var tenant = new TenantId(TenantA);
        var booking = new BookingEntity(tenant, "BK-NC", Guid.NewGuid(), "Corte", 60, 150_000m,
            DateTime.UtcNow.AddHours(1), DateTime.UtcNow.AddHours(2), 150_000m);
        var bookingSvc = new Mock<IBookingService>();
        bookingSvc.Setup(b => b.CheckInAsync(tenant, booking.Id, null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(booking);
        var priority = new Mock<IPrioritySessionGatewayService>();

        var ctrl = BuildController(bookingSvc, priority, TenantA);
        await ctrl.CheckIn(booking.Id);

        priority.Verify(p => p.CheckInFromBookingAsync(
            It.IsAny<TenantId>(), It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>(), It.IsAny<string?>()), Times.Never);
    }

    // ── T32: multi-VPS routing ────────────────────────────────────────────────

    private sealed class StubHttpClientFactory(HttpClient client) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => client;
    }

    [Fact(DisplayName = "T32: internal check-in forward hacia ShopInstance.BaseUrl B (no named client default)")]
    public async Task T32_MultiVps_Routing()
    {
        await using var connection = new Microsoft.Data.Sqlite.SqliteConnection(
            $"DataSource=test_{Guid.NewGuid()};Mode=Memory;Cache=Shared");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<VanAnDbContext>().UseSqlite(connection).Options;
        await using var db = new VanAnDbContext(options);
        await db.Database.EnsureCreatedAsync();

        var instance = new ShopInstance("http://shoperp-b.internal/", "VPS-B");
        db.ShopInstances.Add(instance);
        var tenant = Tenant.CreateHouseholdBusiness(new TenantId(TenantA), "Shop A", HKDGroup.Group1);
        tenant.AssignToShopInstance(instance.Id);
        db.Tenants.Add(tenant);
        await db.SaveChangesAsync();

        var shopInstances = new Mock<IShopInstanceService>();
        shopInstances.Setup(s => s.GetByIdAsync(instance.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(instance);

        var mockHttp = new MockHttpMessageHandler();
        string? capturedUrl = null;
        string? capturedBody = null;
        mockHttp.When(HttpMethod.Post, "http://shoperp-b.internal/api/internal/priority/check-in")
            .Respond(async req =>
            {
                capturedUrl = req.RequestUri!.ToString();
                capturedBody = await req.Content!.ReadAsStringAsync();
                return new HttpResponseMessage(HttpStatusCode.Created)
                {
                    Content = new StringContent("{\"sessionId\":\"" + Guid.NewGuid() + "\",\"status\":\"Active\"}")
                };
            });
        var factory = new StubHttpClientFactory(mockHttp.ToHttpClient());

        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["InternalLoyalty:ApiKey"] = "k" })
            .Build();

        var sut = new PrioritySessionGatewayService(
            factory, shopInstances.Object, db, config, NullLogger<PrioritySessionGatewayService>.Instance);

        var resp = await sut.ForwardCheckInAsync(TenantA, new InternalCheckInForward(
            TenantA, CustomerX, "Booking", BookingId: Guid.NewGuid(),
            IdempotencyKey: $"booking-checkin:{Guid.NewGuid()}", DeviceId: null), CancellationToken.None);

        resp.StatusCode.Should().Be(HttpStatusCode.Created);
        capturedUrl.Should().Be("http://shoperp-b.internal/api/internal/priority/check-in");
        capturedBody.Should().Contain("\"method\":\"Booking\"");
        capturedBody.Should().Contain("\"customerId\":\"" + CustomerX.ToString().ToLowerInvariant() + "\"");
    }
}
