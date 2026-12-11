using FluentAssertions;
using VanAn.ShopERP.Infrastructure;

namespace VanAn.Integration.Tests;

/// <summary>
/// Integration fixtures share ONE physical SQLite file whose schema is created by
/// VanAnDbContext.EnsureCreated() (PG superset model). If a property is mapped in
/// ShopERPDbContext but Ignored in VanAnDbContext (or vice versa), the column is
/// missing at runtime and every INSERT on that table fails — e.g.
/// "table Orders has no column named PaidByComboId" (CI run 48812262799).
///
/// Rule: Ignore-in-PG only applies to WHOLE entities that exist solely in ShopERP
/// (e.g. CustomerCombos). A column on a SHARED entity (Orders, Customers, ...)
/// must be mapped in every context that maps the entity.
/// </summary>
[Trait("Category", "Integration")]
public class SharedSchemaParityTests
{
    [Fact]
    public void SharedEntities_MustMapSameProperties_InBothContexts()
    {
        using var core = new VanAnDbContext(
            new DbContextOptionsBuilder<VanAnDbContext>().UseSqlite("Data Source=:memory:").Options);
        using var shop = new ShopERPDbContext(
            new DbContextOptionsBuilder<ShopERPDbContext>().UseSqlite("Data Source=:memory:").Options);

        var failures = new List<string>();

        foreach (var shopEntity in shop.Model.GetEntityTypes())
        {
            if (shopEntity.ClrType == null) continue;
            var coreEntity = core.Model.FindEntityType(shopEntity.ClrType);
            if (coreEntity == null) continue; // ShopERP-only table — legitimately absent in PG model

            var shopProps = MappedPropertyNames(shopEntity);
            var coreProps = MappedPropertyNames(coreEntity);

            foreach (var missing in shopProps.Except(coreProps))
                failures.Add($"{shopEntity.ClrType.Name}.{missing} mapped in ShopERPDbContext but NOT in VanAnDbContext");
            foreach (var missing in coreProps.Except(shopProps))
                failures.Add($"{shopEntity.ClrType.Name}.{missing} mapped in VanAnDbContext but NOT in ShopERPDbContext");
        }

        failures.Should().BeEmpty(
            "shared entities must map identical columns in both contexts — " +
            "the shared SQLite schema is built by whichever context runs EnsureCreated first");
    }

    private static HashSet<string> MappedPropertyNames(Microsoft.EntityFrameworkCore.Metadata.IEntityType entity) =>
        entity.GetProperties()
            .Where(p => !p.IsShadowProperty())
            .Select(p => p.Name)
            .ToHashSet();
}
