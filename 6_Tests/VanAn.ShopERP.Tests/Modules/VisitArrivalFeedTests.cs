using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using VanAn.ShopERP.Infrastructure;
using VanAn.ShopERP.Modules.CustomerContext;
using VanAn.ShopERP.Services;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Common;
using Xunit;

namespace VanAn.ShopERP.Tests.CustomerContext;

/// <summary>
/// CC-W4 (2026-12): arrival feed chủ động.
/// - RecordAsync realtime → broadcast CustomerArrived (IVisitNotifier)
/// - RecordAsync với occurredAtUtc quá khứ (backfill/claim replay) → KHÔNG broadcast
/// - VisitClaimHandler assign/created → broadcast
/// - GetRecentArrivalsAsync: cửa sổ thời gian + DisplayName chỉ khi tên được phép hiển thị
/// </summary>
public class VisitArrivalFeedTests : IDisposable
{
    private static readonly Guid TenantA = Guid.Parse("00000000-0000-0000-0000-000000000001");
    private static readonly DateTime FixedTime = new(2026, 12, 5, 7, 30, 0, DateTimeKind.Utc);

    private readonly SqliteConnection _connection;
    private readonly ServiceProvider _sp;
    private readonly SpyVisitNotifier _notifier = new();

    public VisitArrivalFeedTests()
    {
        _connection = new SqliteConnection($"DataSource=test_{Guid.NewGuid()};Mode=Memory;Cache=Shared;Foreign Keys=False");
        _connection.Open();
        var ef = new ServiceCollection().AddEntityFrameworkSqlite().BuildServiceProvider();
        var services = new ServiceCollection();
        services.AddSingleton(typeof(Microsoft.Extensions.Logging.ILogger<>), typeof(NullLogger<>));
        services.AddSingleton<ITenantProvider>(new TestTenantProvider());
        services.AddDbContext<ShopERPDbContext>(o => o.UseInternalServiceProvider(ef).UseSqlite(_connection));
        services.AddScoped<CustomerPreferenceService>();
        services.AddScoped<IPreferenceLabelService, PreferenceLabelService>();
        services.AddScoped<IIncidentService, IncidentService>();
        services.AddScoped<RecommendationService>();
        services.AddScoped<ICustomerContextService, CustomerContextService>();
        services.AddSingleton<IVisitNotifier>(_ => _notifier);
        services.AddScoped<IVisitRecorder, VisitRecorder>();
        services.AddScoped<IVisitClaimHandler, VisitClaimHandler>();
        _sp = services.BuildServiceProvider();
        using var scope = _sp.CreateScope();
        scope.ServiceProvider.GetRequiredService<ShopERPDbContext>().Database.EnsureCreated();
    }

    public void Dispose()
    {
        _sp.Dispose();
        _connection.Dispose();
    }

    private sealed class TestTenantProvider : ITenantProvider
    {
        public Guid TenantId => TenantA;
        public string? CurrentUser => "test";
        public bool HasTenant => true;
        public void SetTenant(Guid tenantId) { }
    }

    private sealed class SpyVisitNotifier : IVisitNotifier
    {
        public List<CustomerArrivedDto> Sent { get; } = new();
        public Task NotifyArrivedAsync(CustomerArrivedDto payload, CancellationToken ct = default)
        {
            Sent.Add(payload);
            return Task.CompletedTask;
        }
    }

    private IVisitRecorder Recorder()
        => _sp.CreateScope().ServiceProvider.GetRequiredService<IVisitRecorder>();

    private IVisitClaimHandler ClaimHandler()
        => _sp.CreateScope().ServiceProvider.GetRequiredService<IVisitClaimHandler>();

    private ICustomerContextService ContextService()
        => _sp.CreateScope().ServiceProvider.GetRequiredService<ICustomerContextService>();

    [Fact(DisplayName = "CC-W4: realtime visit → broadcast CustomerArrived")]
    public async Task Record_Realtime_Broadcasts()
    {
        var ok = await Recorder().RecordAsync(
            TenantA, VisitSource.Plate, VisitConfidence.Pseudonymous, plate: "59X112345");

        Assert.True(ok);
        var msg = Assert.Single(_notifier.Sent);
        Assert.Equal("59X112345", msg.PlateNormalized);
        Assert.Equal("Plate", msg.Source);
        Assert.Equal("Pseudonymous", msg.Confidence);
        Assert.NotEqual(Guid.Empty, msg.VisitId);
    }

    [Fact(DisplayName = "CC-W4-F8: dedupe hit → KHÔNG tạo visit mới NHƯNG vẫn broadcast lại")]
    public async Task Record_DedupeHit_StillBroadcasts()
    {
        await Recorder().RecordAsync(TenantA, VisitSource.Plate, VisitConfidence.Pseudonymous, plate: "59X122222");
        _notifier.Sent.Clear();

        var dup = await Recorder().RecordAsync(TenantA, VisitSource.Plate, VisitConfidence.Pseudonymous, plate: "59X1-22222");

        Assert.False(dup);
        var msg = Assert.Single(_notifier.Sent);
        Assert.Equal("59X122222", msg.PlateNormalized);
    }

    [Fact(DisplayName = "CC-W4: backfill (occurredAtUtc quá khứ) → KHÔNG broadcast")]
    public async Task Record_Historical_NoBroadcast()
    {
        var ok = await Recorder().RecordAsync(
            TenantA, VisitSource.Plate, VisitConfidence.Pseudonymous,
            plate: "59X133333", occurredAtUtc: FixedTime.AddDays(-1));

        Assert.True(ok);
        Assert.Empty(_notifier.Sent);
    }

    [Fact(DisplayName = "CC-W4: claim gán visit → broadcast")]
    public async Task Claim_Assign_Broadcasts()
    {
        var sessionId = Guid.NewGuid();
        var customerId = Guid.NewGuid();
        await Recorder().RecordAsync(
            TenantA, VisitSource.Plate, VisitConfidence.Pseudonymous,
            vehicleSessionId: sessionId, plate: "59X144444");
        _notifier.Sent.Clear();

        var ok = await ClaimHandler().HandleAsync(new VehicleClaimedEvent(
            TenantA, sessionId, customerId, "59X1-44444", FixedTime, FixedTime.AddMinutes(5)));

        Assert.True(ok);
        var msg = Assert.Single(_notifier.Sent);
        Assert.Equal(customerId, msg.CustomerId);
    }

    [Fact(DisplayName = "CC-W4: recent arrivals — đúng cửa sổ + DisplayName chỉ khi được phép")]
    public async Task RecentArrivals_Window_And_NameGate()
    {
        // visit cũ ngoài cửa sổ — không xuất hiện
        await Recorder().RecordAsync(
            TenantA, VisitSource.Plate, VisitConfidence.Pseudonymous,
            plate: "OLDPLATE1", occurredAtUtc: DateTime.UtcNow.AddHours(-2));
        // visit mới trong cửa sổ
        await Recorder().RecordAsync(
            TenantA, VisitSource.Plate, VisitConfidence.Pseudonymous,
            plate: "NEWPLATE1", occurredAtUtc: DateTime.UtcNow.AddMinutes(-5));

        var arrivals = await ContextService().GetRecentArrivalsAsync(TenantA, TimeSpan.FromMinutes(30));

        var a = Assert.Single(arrivals);
        Assert.Equal("NEWPLATE1", a.PlateNormalized);
        Assert.Null(a.DisplayName); // chưa xác định khách → không tên
        Assert.Equal(1, a.VisitCount);
    }

    [Fact(DisplayName = "CC-W4: check-in Geofence/Inferred hiện trong feed nhưng không tính 'lần thứ N'")]
    public async Task CheckIn_Inferred_InFeed_NotCounted()
    {
        var customerId = Guid.NewGuid();
        await Recorder().RecordAsync(
            TenantA, VisitSource.Geofence, VisitConfidence.Inferred,
            customerId: customerId);

        var arrivals = await ContextService().GetRecentArrivalsAsync(TenantA, TimeSpan.FromMinutes(30));

        var a = Assert.Single(arrivals);
        Assert.Equal("Geofence", a.Source);
        Assert.Equal("Inferred", a.Confidence);
        Assert.Equal(0, a.VisitCount); // Inferred không đếm
    }
}
