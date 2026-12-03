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
/// Customer Context CC-W3 (SRS §7.4–7.6, §11):
/// - INV-09: AI/rule không bao giờ ghi Confirmed
/// - INV-04: gợi ý phải có Reason; chỉ dùng nhãn Confirmed
/// - INV-03/FR-RC-3: Constraint không bị dùng làm gợi ý
/// - FR-PF-6: nhãn bị Reject không đề xuất lại trong 6 tháng
/// - FR-IN-1..3: sự cố nội bộ, tenant-scoped
/// </summary>
public class CustomerContextW3Tests : IDisposable
{
    private static readonly Guid TenantA = Guid.Parse("00000000-0000-0000-0000-000000000001");
    private static readonly Guid TenantB = Guid.Parse("00000000-0000-0000-0000-000000000002");
    private static readonly Guid Product1 = Guid.Parse("11111111-1111-1111-1111-111111111111");

    private readonly SqliteConnection _connection;
    private readonly ServiceProvider _sp;

    public CustomerContextW3Tests()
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
        services.AddScoped<IVisitRecorder, VisitRecorder>();
        services.AddScoped<IVisitNotifier, NullVisitNotifier>();
        services.AddScoped<ICustomerContextService, CustomerContextService>();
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

    private async Task<Guid> SeedCustomerAsync(Guid tenantId, string fullName)
    {
        using var scope = _sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ShopERPDbContext>();
        var customer = new Customer(new TenantId(tenantId), fullName, "0900000000");
        db.Customers.Add(customer);
        await db.SaveChangesAsync();
        return customer.Id;
    }

    private async Task SeedOrderAsync(Guid tenantId, Guid customerId, string note, DateTime createdAt)
    {
        using var scope = _sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ShopERPDbContext>();
        var order = Order.Create(Guid.NewGuid(), new TenantId(tenantId), customerId, new List<OrderItem>());
        var item = OrderItem.Create(Guid.NewGuid(), new TenantId(tenantId), order.Id, Product1, 1, 25000m, "Bạc xỉu", 0.1m);
        item.UpdateItemNotes(note, null);
        db.Orders.Add(order);
        db.OrderItems.Add(item);
        await db.SaveChangesAsync();

        var tracked = await db.Orders.FirstAsync(o => o.Id == order.Id);
        typeof(Order).GetProperty("CreatedAt")?.SetValue(tracked, createdAt);
        await db.SaveChangesAsync();
    }

    // === Rule engine (pure) ===

    [Fact(DisplayName = "CC-W3 (FR-PF-1): rule chỉ đề xuất khi ≥3 lần cùng pattern")]
    public void Rule_ProposesOnlyAtThreshold()
    {
        var two = PreferenceRuleEngine.Propose(new[] { "ít đá", "ít đá" }, 5);
        Assert.Empty(two);

        var three = PreferenceRuleEngine.Propose(new[] { "ít đá", "ít đá", "ít đá" }, 5);
        var p = Assert.Single(three);
        Assert.Equal(PreferenceKind.Like, p.Kind);
        Assert.Equal("ít đá", p.Label);
        Assert.Contains("3/5", p.Evidence);
    }

    [Fact(DisplayName = "CC-W3: 'không đường' là Constraint (ràng buộc), không phải Like")]
    public void Rule_ClassifiesConstraint()
    {
        var proposals = PreferenceRuleEngine.Propose(new[] { "không đường", "không đường", "không đường" }, 3);
        var p = Assert.Single(proposals);
        Assert.Equal(PreferenceKind.Constraint, p.Kind);
    }

    // === Nhãn gu ===

    [Fact(DisplayName = "CC-W3 (INV-09): rule tạo Proposed, KHÔNG tự Confirmed")]
    public async Task Propose_CreatesProposed_NotConfirmed()
    {
        var customerId = await SeedCustomerAsync(TenantA, "Lê Hùng");
        await SeedOrderAsync(TenantA, customerId, "ít đá", DateTime.UtcNow.AddDays(-3));
        await SeedOrderAsync(TenantA, customerId, "ít đá", DateTime.UtcNow.AddDays(-2));
        await SeedOrderAsync(TenantA, customerId, "ít đá", DateTime.UtcNow.AddDays(-1));

        using var scope = _sp.CreateScope();
        var svc = scope.ServiceProvider.GetRequiredService<IPreferenceLabelService>();

        var created = await svc.ProposeFromOrdersAsync(TenantA, customerId);
        Assert.Equal(1, created);

        var labels = await svc.GetAsync(TenantA, customerId);
        var label = Assert.Single(labels);
        Assert.Equal("Proposed", label.Status);
        Assert.Equal("Rule", label.ProposedBy);
    }

    [Fact(DisplayName = "CC-W3 (FR-PF-6): nhãn bị Reject không được đề xuất lại")]
    public async Task Rejected_NotReproposed()
    {
        var customerId = await SeedCustomerAsync(TenantA, "Lê Hùng");
        for (var i = 3; i >= 1; i--)
            await SeedOrderAsync(TenantA, customerId, "ít đá", DateTime.UtcNow.AddDays(-i));

        using var scope = _sp.CreateScope();
        var svc = scope.ServiceProvider.GetRequiredService<IPreferenceLabelService>();

        await svc.ProposeFromOrdersAsync(TenantA, customerId);
        var label = (await svc.GetAsync(TenantA, customerId)).Single();
        await svc.RejectAsync(TenantA, label.Id, Guid.NewGuid());

        var again = await svc.ProposeFromOrdersAsync(TenantA, customerId);
        Assert.Equal(0, again);
        Assert.Empty(await svc.GetAsync(TenantA, customerId));
    }

    [Fact(DisplayName = "CC-W3 (INV-09): confirm → Confirmed, có ConfirmedAt + hạn 6 tháng")]
    public async Task Confirm_SetsConfirmedAndExpiry()
    {
        var customerId = await SeedCustomerAsync(TenantA, "Lê Hùng");
        for (var i = 3; i >= 1; i--)
            await SeedOrderAsync(TenantA, customerId, "ít ngọt", DateTime.UtcNow.AddDays(-i));

        using var scope = _sp.CreateScope();
        var svc = scope.ServiceProvider.GetRequiredService<IPreferenceLabelService>();

        await svc.ProposeFromOrdersAsync(TenantA, customerId);
        var label = (await svc.GetAsync(TenantA, customerId)).Single();

        Assert.True(await svc.ConfirmAsync(TenantA, label.Id, Guid.NewGuid()));

        var confirmed = (await svc.GetAsync(TenantA, customerId)).Single();
        Assert.Equal("Confirmed", confirmed.Status);
        Assert.NotNull(confirmed.ConfirmedAt);
        Assert.NotNull(confirmed.ExpiresAt);
        Assert.True(confirmed.ExpiresAt > DateTime.UtcNow.AddMonths(5));
    }

    // === Gợi ý ===

    [Fact(DisplayName = "CC-W3 (INV-04): gợi ý chỉ dùng nhãn Confirmed và phải có Reason")]
    public void Recommendation_UsesConfirmedOnly_WithReason()
    {
        var svc = new RecommendationService();
        var latest = new CustomerContextOrderDto
        {
            CreatedAt = new DateTime(2026, 12, 1, 8, 0, 0),
            ItemSummaries = { "Bạc xỉu ×1" }
        };
        var labels = new List<CustomerContextLabelDto>
        {
            new() { Kind = "Like", Label = "ít đá", Value = "ít đá", Status = "Confirmed",
                    Evidence = "3/5 đơn", ConfirmedAt = new DateTime(2026, 12, 1) },
            new() { Kind = "Like", Label = "nhiều đường", Value = "nhiều đường", Status = "Proposed",
                    Evidence = "3/5 đơn" }
        };

        var recs = svc.Build(latest, labels);

        Assert.Equal("repeat", recs[0].Type);
        Assert.Contains(recs, r => r.Type == "preference" && r.Text.Contains("ít đá"));
        Assert.DoesNotContain(recs, r => r.Text.Contains("nhiều đường"));
        Assert.All(recs, r => Assert.False(string.IsNullOrWhiteSpace(r.Reason)));
    }

    [Fact(DisplayName = "CC-W3 (FR-RC-3): Constraint không bao giờ thành gợi ý")]
    public void Recommendation_ExcludesConstraint()
    {
        var svc = new RecommendationService();
        var labels = new List<CustomerContextLabelDto>
        {
            new() { Kind = "Constraint", Label = "không sữa", Value = "không sữa", Status = "Confirmed",
                    Evidence = "4/5 đơn", ConfirmedAt = DateTime.UtcNow }
        };

        var recs = svc.Build(null, labels);

        Assert.DoesNotContain(recs, r => r.Text.Contains("không sữa"));
    }

    // === Sự cố ===

    [Fact(DisplayName = "CC-W3 (FR-IN-1..3): ghi nhận + liệt kê + xử lý sự cố, tenant-scoped")]
    public async Task Incident_Record_List_Resolve()
    {
        var customerId = await SeedCustomerAsync(TenantA, "Lê Hùng");

        using var scope = _sp.CreateScope();
        var svc = scope.ServiceProvider.GetRequiredService<IIncidentService>();

        Assert.True(await svc.RecordAsync(TenantA, customerId, IncidentCategory.WaitTime,
            IncidentSeverity.Medium, "Đợi 20 phút"));

        var list = await svc.GetAsync(TenantA, customerId);
        var incident = Assert.Single(list);
        Assert.Null(incident.ResolvedAt);

        Assert.True(await svc.ResolveAsync(TenantA, incident.Id, "Tặng voucher", Guid.NewGuid()));
        var after = Assert.Single(await svc.GetAsync(TenantA, customerId));
        Assert.NotNull(after.ResolvedAt);

        // Tenant B không thấy sự cố của tenant A
        Assert.Empty(await svc.GetAsync(TenantB, customerId));
    }

    // === Backfill ===

    [Fact(DisplayName = "CC-W2: backfill lịch sử xe — dedupe 4h, idempotent")]
    public async Task Backfill_DedupesWithinWindow()
    {
        using var scope = _sp.CreateScope();
        var recorder = scope.ServiceProvider.GetRequiredService<IVisitRecorder>();

        var seed = new VehicleVisitSeed("59X1-12345", new DateTime(2026, 11, 1, 8, 0, 0, DateTimeKind.Utc));
        var created = await recorder.BackfillAsync(TenantA, new[] { seed, seed });

        Assert.Equal(1, created);
    }
}
