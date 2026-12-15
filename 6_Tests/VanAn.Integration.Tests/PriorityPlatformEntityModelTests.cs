using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using VanAn.CoreHub.Infrastructure;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Aggregates.PriorityConsentAggregate;
using VanAn.Shared.Domain.Common;
using VanAn.ShopERP.Infrastructure;
using Xunit;

namespace VanAn.Integration.Tests;

/// <summary>
/// PR1A regression guards T25-T28: PG-only schema isolation, shared-schema parity,
/// customer behavior smoke, and outbox compatibility.
/// </summary>
[Trait("Category", "Integration")]
public class PriorityPlatformEntityModelTests
{
    [Fact(DisplayName = "T25: ShopERPDbContext ignores all three PG-only priority consent entities")]
    public void T25_ShopErpModel_IgnoresPriorityEntities()
    {
        using var shop = new ShopERPDbContext(
            new DbContextOptionsBuilder<ShopERPDbContext>().UseSqlite("Data Source=:memory:").Options);

        shop.Model.FindEntityType(typeof(ConsentPurpose)).Should().BeNull();
        shop.Model.FindEntityType(typeof(CustomerConsent)).Should().BeNull();
        shop.Model.FindEntityType(typeof(SharingGrant)).Should().BeNull();
    }

    [Fact(DisplayName = "T26: priority entities are outside shared schema parity because SQLite ignores them")]
    public void T26_PriorityEntities_DoNotCreateSharedSchemaParityDrift()
    {
        using var core = new VanAnDbContext(
            new DbContextOptionsBuilder<VanAnDbContext>().UseSqlite("Data Source=:memory:").Options);
        using var shop = new ShopERPDbContext(
            new DbContextOptionsBuilder<ShopERPDbContext>().UseSqlite("Data Source=:memory:").Options);

        core.Model.FindEntityType(typeof(ConsentPurpose)).Should().NotBeNull();
        core.Model.FindEntityType(typeof(CustomerConsent)).Should().NotBeNull();
        core.Model.FindEntityType(typeof(SharingGrant)).Should().NotBeNull();

        // SharedSchemaParityTests iterates entities present in the ShopERP model. Because all
        // three are Ignored there, they cannot create a false shared-column drift failure.
        shop.Model.GetEntityTypes().Select(e => e.ClrType).Should().NotContain(typeof(ConsentPurpose));
        shop.Model.GetEntityTypes().Select(e => e.ClrType).Should().NotContain(typeof(CustomerConsent));
        shop.Model.GetEntityTypes().Select(e => e.ClrType).Should().NotContain(typeof(SharingGrant));
    }

    [Fact(DisplayName = "T27: existing Customer encrypted phone/email round-trip behavior is unchanged")]
    public async Task T27_CustomerPiiRoundTrip_StillWorks()
    {
        var options = new DbContextOptionsBuilder<VanAnDbContext>()
            .UseSqlite($"DataSource=priority_regression_{Guid.NewGuid()};Mode=Memory;Cache=Shared")
            .Options;
        await using var keepAlive = new Microsoft.Data.Sqlite.SqliteConnection(options.FindExtension<Microsoft.EntityFrameworkCore.Sqlite.Infrastructure.Internal.SqliteOptionsExtension>()!.ConnectionString);
        // Use a normal context with an explicitly opened connection — SQLite in-memory schema
        // survives because this context itself keeps the connection open for the test lifetime.
        await using var db = new VanAnDbContext(options);
        await db.Database.OpenConnectionAsync();
        await db.Database.EnsureCreatedAsync();

        var tenantId = new TenantId(Guid.NewGuid());
        var customer = new Customer(tenantId, "Priority Regression", "0900000999", "priority-regression@example.com");
        db.Customers.Add(customer);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var loaded = await db.Customers.IgnoreQueryFilters().FirstOrDefaultAsync(c => c.Id == customer.Id);
        loaded.Should().NotBeNull();
        loaded!.PhoneNumber.Should().Be("0900000999");
        loaded.Email.Should().Be("priority-regression@example.com");
    }

    [Fact(DisplayName = "T28: existing outbox event constants remain stable while priority constants are additive")]
    public void T28_OutboxEventConstants_AreAdditiveAndStable()
    {
        EventTypes.OrderCompleted.Should().Be("OrderCompleted");
        EventTypes.AccountingEntryCreated.Should().Be("AccountingEntryCreated");
        EventTypes.HKDBooksGenerated.Should().Be("HKDBooksGenerated");
        EventTypes.LoyaltyPointsChanged.Should().Be("LoyaltyPointsChanged");
        EventTypes.LoyaltyChanged.Should().Be("LoyaltyChanged");
        EventTypes.ShopFeatureSettingsChanged.Should().Be("ShopFeatureSettingsChanged");

        EventTypes.ConsentGranted.Should().Be("ConsentGranted");
        EventTypes.ConsentRevoked.Should().Be("ConsentRevoked");
        EventTypes.SharingGrantCreated.Should().Be("SharingGrantCreated");
        EventTypes.SharingGrantRevoked.Should().Be("SharingGrantRevoked");
    }
}
