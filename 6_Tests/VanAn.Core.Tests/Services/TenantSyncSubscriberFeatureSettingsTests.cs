using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using System.Text;
using System.Text.Json;
using VanAn.CoreHub.Services;
using VanAn.Shared.Domain;
using VanAn.Shared.Services;
using VanAn.ShopERP.Infrastructure;
using VanAn.ShopERP.Services;
using Xunit;

namespace VanAn.Core.Tests.Services;

/// <summary>
/// PA-11: down-sync tenant feature settings central→cell. SystemAdmin toggle trên Gateway
/// ghi PG + enqueue "vanan.cloud.shop.feature.settings.changed" → TenantSyncSubscriber
/// áp payload vào ShopFeatureSettings trên cell SQLite (UpsertSyncedSettingsAsync —
/// KHÔNG re-publish, tránh vòng lặp). Đây là mảnh còn thiếu của comment trong
/// ShopFeatureSettingsService.UpdateSettingsAsync ("on Gateway ... no subscriber — harmless").
/// </summary>
public class TenantSyncSubscriberFeatureSettingsTests
{
    private static readonly Guid TestTenantGuid = Guid.Parse("00000000-0000-0000-0000-0000000000a1");

    private static (TenantSyncSubscriber subscriber, ServiceProvider sp) BuildSubscriber()
    {
        var connection = new SqliteConnection($"DataSource=test_{Guid.NewGuid()};Mode=Memory;Cache=Shared");
        connection.Open();

        var services = new ServiceCollection();
        var efServiceProvider = new ServiceCollection().AddEntityFrameworkSqlite().BuildServiceProvider();
        services.AddDbContext<ShopERPDbContext>(options => options.UseInternalServiceProvider(efServiceProvider).UseSqlite(connection));
        services.AddLogging(b => b.AddConsole().SetMinimumLevel(LogLevel.Warning));
        services.AddScoped<VanAn.CoreHub.Infrastructure.IVanAnDbContext>(
            sp => sp.GetRequiredService<ShopERPDbContext>());
        services.AddScoped<IShopFeatureSettingsService, ShopFeatureSettingsService>();

        ServiceProvider sp = services.BuildServiceProvider();
        ShopERPDbContext db = sp.GetRequiredService<ShopERPDbContext>();
        _ = db.Database.EnsureCreated();

        var config = new ConfigurationBuilder().Build();
        var subscriber = new TenantSyncSubscriber(sp, config, NullLogger<TenantSyncSubscriber>.Instance);
        return (subscriber, sp);
    }

    private static byte[] BuildPayload(bool accountingSyncEnabled)
    {
        var dto = new ShopFeatureSettingsDto { Accounting_Sync_Enabled = accountingSyncEnabled };
        var payload = new { tenantId = TestTenantGuid, settings = dto };
        return Encoding.UTF8.GetBytes(JsonSerializer.Serialize(payload,
            new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase }));
    }

    private static async Task<ShopFeatureSettingsDto> ReadSettingsAsync(ServiceProvider sp, CancellationToken ct = default)
    {
        using IServiceScope scope = sp.CreateScope();
        var svc = scope.ServiceProvider.GetRequiredService<IShopFeatureSettingsService>();
        return await svc.GetSettingsAsync(TestTenantGuid, ct);
    }

    [Fact(DisplayName = "PA-11: cloud feature.settings.changed (OFF) → cell SQLite flag=false")]
    public async Task FeatureSettingsChanged_FlagOff_UpsertsSqlite()
    {
        (TenantSyncSubscriber subscriber, ServiceProvider sp) = BuildSubscriber();

        await subscriber.SyncFeatureSettingsAsync(BuildPayload(accountingSyncEnabled: false), CancellationToken.None);

        ShopFeatureSettingsDto settings = await ReadSettingsAsync(sp);
        Assert.False(settings.Accounting_Sync_Enabled);
    }

    [Fact(DisplayName = "PA-11: flag OFF rồi event ON (admin bật lại) → flag=true")]
    public async Task FeatureSettingsChanged_ToggleBackOn_Upserts()
    {
        (TenantSyncSubscriber subscriber, ServiceProvider sp) = BuildSubscriber();

        await subscriber.SyncFeatureSettingsAsync(BuildPayload(accountingSyncEnabled: false), CancellationToken.None);
        await subscriber.SyncFeatureSettingsAsync(BuildPayload(accountingSyncEnabled: true), CancellationToken.None);

        ShopFeatureSettingsDto settings = await ReadSettingsAsync(sp);
        Assert.True(settings.Accounting_Sync_Enabled);
    }

    [Fact(DisplayName = "PA-11: event lặp lại (re-delivery) → idempotent, vẫn 1 row")]
    public async Task FeatureSettingsChanged_Duplicate_Idempotent()
    {
        (TenantSyncSubscriber subscriber, ServiceProvider sp) = BuildSubscriber();

        byte[] payload = BuildPayload(accountingSyncEnabled: false);
        await subscriber.SyncFeatureSettingsAsync(payload, CancellationToken.None);
        await subscriber.SyncFeatureSettingsAsync(payload, CancellationToken.None);

        using IServiceScope scope = sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ShopERPDbContext>();
        Assert.Equal(1, await db.ShopFeatureSettings.IgnoreQueryFilters()
            .CountAsync(s => s.TenantId == new TenantId(TestTenantGuid)));
    }

    // ── PR1D T17: Priority_Enabled down-sync parity ─────────────────────────

    private static byte[] BuildPriorityPayload(bool priorityEnabled)
    {
        var dto = new ShopFeatureSettingsDto { Priority_Enabled = priorityEnabled };
        var payload = new { tenantId = TestTenantGuid, settings = dto };
        return Encoding.UTF8.GetBytes(JsonSerializer.Serialize(payload,
            new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase }));
    }

    [Fact(DisplayName = "PR1D T17: cloud feature.settings.changed với Priority_Enabled=true → SQLite flag=true")]
    public async Task PriorityFlag_DownSync_AppliesToSqlite()
    {
        (TenantSyncSubscriber subscriber, ServiceProvider sp) = BuildSubscriber();

        await subscriber.SyncFeatureSettingsAsync(BuildPriorityPayload(priorityEnabled: true), CancellationToken.None);

        ShopFeatureSettingsDto settings = await ReadSettingsAsync(sp);
        Assert.True(settings.Priority_Enabled);

        // OFF event đảo lại — flag round-trip cả hai chiều.
        await subscriber.SyncFeatureSettingsAsync(BuildPriorityPayload(priorityEnabled: false), CancellationToken.None);
        Assert.False((await ReadSettingsAsync(sp)).Priority_Enabled);
    }

    [Fact(DisplayName = "PA-11: payload thiếu tenantId → skip an toàn, không tạo row")]
    public async Task FeatureSettingsChanged_MissingTenantId_Skips()
    {
        (TenantSyncSubscriber subscriber, ServiceProvider sp) = BuildSubscriber();

        var payload = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(
            new { settings = new ShopFeatureSettingsDto { Accounting_Sync_Enabled = false } },
            new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase }));
        await subscriber.SyncFeatureSettingsAsync(payload, CancellationToken.None);

        using IServiceScope scope = sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ShopERPDbContext>();
        Assert.Equal(0, await db.ShopFeatureSettings.IgnoreQueryFilters().CountAsync());
    }
}
