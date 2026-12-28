using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using VanAn.CoreHub.Infrastructure.Messaging;
using VanAn.CoreHub.Services;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Aggregates.PriorityConsentAggregate;
using VanAn.Shared.Domain.Aggregates.PriorityConsentAggregate;
using VanAn.ShopERP.Infrastructure;
using VanAn.ShopERP.Services;
using Xunit;

namespace VanAn.Core.Tests.Priority;

/// <summary>
/// PR6E T11 / AC-2.1.10 (audit gap S3): revoke consent → session đóng ngay — regression
/// guard cho các mechanism MỚI (booking-auto, staff-initiated, geofence-prompt).
/// PrioritySessionEndSubscriber đóng mọi open session bất kể CheckInMethod/CheckInSource
/// khi nhận vanan.cloud.consent.revoked (purpose=Presence) hoặc priority.mode.off.
/// </summary>
public class PrioritySessionEndSubscriberTests : IDisposable
{
    private static readonly Guid TenantA = Guid.Parse("85000000-0000-0000-0000-0000000000a1");
    private static readonly Guid TenantB = Guid.Parse("85000000-0000-0000-0000-0000000000b2");
    private static readonly Guid CustomerA = Guid.Parse("85000000-0000-0000-0000-0000000000c1");

    private readonly ServiceProvider _provider;
    private readonly ShopERPDbContext _db;
    private readonly PrioritySessionEndSubscriber _subscriber;

    public PrioritySessionEndSubscriberTests()
    {
        var dbName = $"sess-end-{Guid.NewGuid():N}";
        var services = new ServiceCollection();
        services.AddDbContext<ShopERPDbContext>(o => o.UseInMemoryDatabase(dbName));
        services.AddScoped<IOutboxRepository>(sp =>
        {
            var ctx = sp.GetRequiredService<ShopERPDbContext>();
            return new OutboxRepository(ctx);
        });
        _provider = services.BuildServiceProvider();

        _db = _provider.GetRequiredService<ShopERPDbContext>();
        _db.Database.EnsureCreated();

        var toggle = new Mock<IBackgroundServiceToggleService>();
        toggle.Setup(t => t.IsEnabledAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);

        _subscriber = new PrioritySessionEndSubscriber(
            _provider,
            new ConfigurationBuilder().Build(),
            NullLogger<PrioritySessionEndSubscriber>.Instance,
            toggle.Object);
    }

    public void Dispose()
    {
        _db.Dispose();
        _provider.Dispose();
    }

    private PriorityVisitSession SeedOpenSession(
        Guid tenantId, Guid customerId, PriorityCheckInMethod method, string? source)
    {
        var session = PriorityVisitSession.Create(
            new TenantId(tenantId), customerId, method,
            DateTime.UtcNow.AddMinutes(-5), TimeSpan.FromHours(2),
            openSessionKey: PriorityVisitSession.BuildOpenSessionKey(tenantId, customerId),
            checkInSource: source);
        _db.PriorityVisitSessions.Add(session);
        _db.SaveChanges();
        return session;
    }

    private static byte[] ConsentRevokedPayload(Guid customerId, Guid? scopeTenantId = null)
        => Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new
        {
            eventId = Guid.NewGuid(),
            customerId,
            purpose = ConsentPurposeKind.Presence.ToString(),
            purposeVersion = 1,
            scopeTenantId,
            occurredAtUtc = DateTime.UtcNow
        }));

    private async Task<PriorityVisitSession> ReloadAsync(Guid sessionId)
    {
        using var scope = _provider.CreateScope();
        var fresh = scope.ServiceProvider.GetRequiredService<ShopERPDbContext>();
        return await fresh.PriorityVisitSessions.IgnoreQueryFilters()
            .FirstAsync(s => s.Id == sessionId);
    }

    // T11a: booking-auto session (method Booking) đóng khi revoke Presence
    [Fact]
    public async Task RevokePresence_ClosesBookingAutoSession()
    {
        var s = SeedOpenSession(TenantA, CustomerA, PriorityCheckInMethod.Booking, "booking-auto");

        await _subscriber.HandleConsentRevokedAsync(ConsentRevokedPayload(CustomerA), CancellationToken.None);

        var reloaded = await ReloadAsync(s.Id);
        reloaded.IsOpen().Should().BeFalse();
        reloaded.EndReason.Should().Be(PrioritySessionEndReason.ConsentRevoked);
    }

    // T11b: staff-initiated session (method Manual, source staff) đóng khi revoke
    [Fact]
    public async Task RevokePresence_ClosesStaffInitiatedSession()
    {
        var s = SeedOpenSession(TenantA, CustomerA, PriorityCheckInMethod.Manual, "staff");

        await _subscriber.HandleConsentRevokedAsync(ConsentRevokedPayload(CustomerA), CancellationToken.None);

        var reloaded = await ReloadAsync(s.Id);
        reloaded.IsOpen().Should().BeFalse();
        reloaded.EndReason.Should().Be(PrioritySessionEndReason.ConsentRevoked);
    }

    // T11c: geofence-prompt session đóng khi revoke
    [Fact]
    public async Task RevokePresence_ClosesGeofencePromptSession()
    {
        var s = SeedOpenSession(TenantA, CustomerA, PriorityCheckInMethod.Geofence, "geofence-prompt");

        await _subscriber.HandleConsentRevokedAsync(ConsentRevokedPayload(CustomerA), CancellationToken.None);

        var reloaded = await ReloadAsync(s.Id);
        reloaded.IsOpen().Should().BeFalse();
    }

    // T11d: QR session (mechanism gốc) vẫn đóng — regression baseline
    [Fact]
    public async Task RevokePresence_ClosesQrSession_Baseline()
    {
        var s = SeedOpenSession(TenantA, CustomerA, PriorityCheckInMethod.Qr, "qr");

        await _subscriber.HandleConsentRevokedAsync(ConsentRevokedPayload(CustomerA), CancellationToken.None);

        var reloaded = await ReloadAsync(s.Id);
        reloaded.IsOpen().Should().BeFalse();
    }

    // T11e: revoke scoped tenant A → session tenant B (customer khác tenant) KHÔNG đóng
    [Fact]
    public async Task RevokePresence_ScopedTenant_LeavesOtherTenantSessionsOpen()
    {
        // Customer A có session ở cả 2 tenant — revoke scoped chỉ đóng tenant A.
        var sA = SeedOpenSession(TenantA, CustomerA, PriorityCheckInMethod.Booking, "booking-auto");
        var other = PriorityVisitSession.Create(
            new TenantId(TenantB), CustomerA, PriorityCheckInMethod.Geofence,
            DateTime.UtcNow.AddMinutes(-5), TimeSpan.FromHours(2),
            openSessionKey: PriorityVisitSession.BuildOpenSessionKey(TenantB, CustomerA),
            checkInSource: "geofence-prompt");
        _db.PriorityVisitSessions.Add(other);
        _db.SaveChanges();

        await _subscriber.HandleConsentRevokedAsync(
            ConsentRevokedPayload(CustomerA, scopeTenantId: TenantA), CancellationToken.None);

        (await ReloadAsync(sA.Id)).IsOpen().Should().BeFalse();
        (await ReloadAsync(other.Id)).IsOpen().Should().BeTrue();
    }

    // T11f: purpose khác Presence (vd CredentialSharing) KHÔNG đóng session
    [Fact]
    public async Task RevokeNonPresencePurpose_LeavesSessionOpen()
    {
        var s = SeedOpenSession(TenantA, CustomerA, PriorityCheckInMethod.Booking, "booking-auto");
        var payload = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new
        {
            eventId = Guid.NewGuid(),
            customerId = CustomerA,
            purpose = ConsentPurposeKind.CredentialSharing.ToString(),
            purposeVersion = 1,
            scopeTenantId = (Guid?)null,
            occurredAtUtc = DateTime.UtcNow
        }));

        await _subscriber.HandleConsentRevokedAsync(payload, CancellationToken.None);

        (await ReloadAsync(s.Id)).IsOpen().Should().BeTrue();
    }

    // T11g: mode-off đóng mọi session bất kể tenant/method
    [Fact]
    public async Task ModeOff_ClosesAllSessionsRegardlessOfMethod()
    {
        var s1 = SeedOpenSession(TenantA, CustomerA, PriorityCheckInMethod.Manual, "staff");
        var payload = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new
        {
            eventId = Guid.NewGuid(),
            customerId = CustomerA,
            tenantId = TenantA,
            occurredAtUtc = DateTime.UtcNow
        }));

        await _subscriber.HandleModeOffAsync(payload, CancellationToken.None);

        var reloaded = await ReloadAsync(s1.Id);
        reloaded.IsOpen().Should().BeFalse();
        reloaded.EndReason.Should().Be(PrioritySessionEndReason.PriorityModeOff);
    }

    // T11h: idempotent — delivery lặp không throw, không double-close
    [Fact]
    public async Task RevokePresence_DuplicateDelivery_IsNoOp()
    {
        var s = SeedOpenSession(TenantA, CustomerA, PriorityCheckInMethod.Geofence, "geofence-prompt");
        var payload = ConsentRevokedPayload(CustomerA);

        await _subscriber.HandleConsentRevokedAsync(payload, CancellationToken.None);
        var first = await ReloadAsync(s.Id);
        var firstEnd = first.EndedAt;

        // Lần 2 — không exception, không đổi trạng thái.
        await _subscriber.HandleConsentRevokedAsync(payload, CancellationToken.None);
        var second = await ReloadAsync(s.Id);
        second.IsOpen().Should().BeFalse();
        second.EndedAt.Should().Be(firstEnd);
    }

    // T11i: malformed payload → ACK skip, không throw
    [Fact]
    public async Task MalformedPayload_NoThrowNoClose()
    {
        var s = SeedOpenSession(TenantA, CustomerA, PriorityCheckInMethod.Booking, "booking-auto");

        await _subscriber.HandleConsentRevokedAsync(
            Encoding.UTF8.GetBytes("{invalid json"), CancellationToken.None);

        (await ReloadAsync(s.Id)).IsOpen().Should().BeTrue();
    }

    // T11j: customer khác không bị ảnh hưởng
    [Fact]
    public async Task RevokePresence_OtherCustomerSessionsUnaffected()
    {
        var other = Guid.Parse("85000000-0000-0000-0000-0000000000d9");
        var s = SeedOpenSession(TenantA, other, PriorityCheckInMethod.Manual, "staff");

        await _subscriber.HandleConsentRevokedAsync(ConsentRevokedPayload(CustomerA), CancellationToken.None);

        (await ReloadAsync(s.Id)).IsOpen().Should().BeTrue();
    }
}
