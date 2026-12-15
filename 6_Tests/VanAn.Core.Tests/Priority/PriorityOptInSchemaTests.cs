using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using VanAn.CoreHub.Infrastructure;
using VanAn.CoreHub.Infrastructure.Entities;
using VanAn.Shared.Domain;
using VanAn.ShopERP.Infrastructure;
using Xunit;

namespace VanAn.Core.Tests.Priority;

/// <summary>
/// PR1D TDD — schema/migration guards (T9–T12).
/// PG + SQLite models must map the 4 new nullable columns; migrations must be
/// strictly additive (AddColumn/InsertData only); purpose seed = 9 stable rows.
/// </summary>
public class PriorityOptInSchemaTests
{
    private static readonly string[] CustomerFlagColumns =
        { "PriorityEnabled", "PriorityMode", "MinorRestricted" };

    [Fact(DisplayName = "T9a: PG VanAnDbContext model has 3 nullable Customer columns + nullable Priority_Enabled")]
    public void T9a_PgModel_NullableColumns()
    {
        using var core = new VanAnDbContext(
            new DbContextOptionsBuilder<VanAnDbContext>().UseSqlite("Data Source=:memory:").Options);

        var customer = core.Model.FindEntityType(typeof(Customer));
        customer.Should().NotBeNull();
        foreach (var column in CustomerFlagColumns)
        {
            var prop = customer!.FindProperty(column);
            prop.Should().NotBeNull($"Customer.{column} must be mapped");
            prop!.IsNullable.Should().BeTrue($"Customer.{column} must be nullable (null = false legacy)");
        }

        var settings = core.Model.FindEntityType(typeof(ShopFeatureSettingsEntity));
        settings.Should().NotBeNull();
        var flag = settings!.FindProperty(nameof(ShopFeatureSettingsEntity.Priority_Enabled));
        flag.Should().NotBeNull();
        flag!.IsNullable.Should().BeTrue();
    }

    [Fact(DisplayName = "T9b: SQLite ShopERPDbContext model maps the same 4 nullable columns (shared schema)")]
    public void T9b_SqliteModel_NullableColumns()
    {
        using var shop = new ShopERPDbContext(
            new DbContextOptionsBuilder<ShopERPDbContext>().UseSqlite("Data Source=:memory:").Options);

        var customer = shop.Model.FindEntityType(typeof(Customer));
        customer.Should().NotBeNull();
        foreach (var column in CustomerFlagColumns)
        {
            var prop = customer!.FindProperty(column);
            prop.Should().NotBeNull($"SQLite Customer.{column} must be mapped for shared-schema parity");
            prop!.IsNullable.Should().BeTrue();
        }

        var flag = shop.Model.FindEntityType(typeof(ShopFeatureSettingsEntity))!
            .FindProperty(nameof(ShopFeatureSettingsEntity.Priority_Enabled));
        flag.Should().NotBeNull();
        flag!.IsNullable.Should().BeTrue();
    }

    [Fact(DisplayName = "T10: priority flag columns have identical names/nullability in both contexts")]
    public void T10_SharedParity_FlagColumns()
    {
        using var core = new VanAnDbContext(
            new DbContextOptionsBuilder<VanAnDbContext>().UseSqlite("Data Source=:memory:").Options);
        using var shop = new ShopERPDbContext(
            new DbContextOptionsBuilder<ShopERPDbContext>().UseSqlite("Data Source=:memory:").Options);

        foreach (var column in CustomerFlagColumns)
        {
            var pgProp = core.Model.FindEntityType(typeof(Customer))!.FindProperty(column);
            var liteProp = shop.Model.FindEntityType(typeof(Customer))!.FindProperty(column);
            liteProp.Should().NotBeNull();
            pgProp.Should().NotBeNull();
            liteProp!.IsNullable.Should().Be(pgProp!.IsNullable, $"{column} nullability must match PG/SQLite");
        }
    }

    [Fact(DisplayName = "T11a: PG AddPriorityOptInFlags migration is strictly additive (4 nullable AddColumn only)")]
    public void T11a_PgMigration_StrictlyAdditive()
    {
        var migration = (Migration)Activator.CreateInstance(
            typeof(VanAn.CoreHub.Infrastructure.Migrations.AddPriorityOptInFlags))!;

        migration.UpOperations.Should().HaveCount(4)
            .And.OnlyContain(op => op is AddColumnOperation);

        var columns = migration.UpOperations.Cast<AddColumnOperation>().ToList();
        columns.Should().OnlyContain(c => c.IsNullable, "all new columns must be nullable (null = false)");
        columns.Select(c => (c.Table, c.Name)).Should().BeEquivalentTo(new[]
        {
            ("Customers", "PriorityEnabled"),
            ("Customers", "PriorityMode"),
            ("Customers", "MinorRestricted"),
            ("ShopFeatureSettings", "Priority_Enabled"),
        });

        migration.DownOperations.Should().OnlyContain(op => op is DropColumnOperation,
            "rollback drops only the new columns — no alter/drop/rename on existing schema");
    }

    [Fact(DisplayName = "T11b: SQLite AddPriorityOptInFlags migration is strictly additive (same 4 columns)")]
    public void T11b_SqliteMigration_StrictlyAdditive()
    {
        var migration = (Migration)Activator.CreateInstance(
            typeof(VanAn.ShopERP.Migrations.AddPriorityOptInFlags))!;

        migration.UpOperations.Should().HaveCount(4)
            .And.OnlyContain(op => op is AddColumnOperation);

        migration.UpOperations.Cast<AddColumnOperation>()
            .Select(c => (c.Table, c.Name)).Should().BeEquivalentTo(new[]
            {
                ("Customers", "PriorityEnabled"),
                ("Customers", "PriorityMode"),
                ("Customers", "MinorRestricted"),
                ("ShopFeatureSettings", "Priority_Enabled"),
            });
    }

    [Fact(DisplayName = "T12: SeedPriorityConsentPurposes inserts exactly 9 purposes v1 with stable IDs c101-c109")]
    public void T12_SeedMigration_NinePurposes()
    {
        var migration = (Migration)Activator.CreateInstance(
            typeof(VanAn.CoreHub.Infrastructure.Migrations.SeedPriorityConsentPurposes))!;

        var inserts = migration.UpOperations.OfType<InsertDataOperation>().ToList();
        inserts.Should().NotBeEmpty();
        inserts.Should().OnlyContain(i => i.Table == "ConsentPurposes");
        migration.UpOperations.Should().OnlyContain(op => op is InsertDataOperation,
            "seed migration must be InsertData only");

        var rows = inserts.SelectMany(i =>
        {
            var cols = i.Columns;
            return Enumerable.Range(0, i.Values!.GetLength(0)).Select(r =>
                cols.Select((c, idx) => (c, v: i.Values[r, idx])).ToDictionary(x => x.c, x => x.v));
        }).ToList();

        rows.Should().HaveCount(9);

        var expected = new (int Purpose, string IdSuffix, bool Required, bool Sensitive)[]
        {
            (1, "c101", true, false),   // IdentityProcessing
            (2, "c102", true, true),    // Presence
            (3, "c103", true, false),   // ProfileSharing
            (4, "c104", false, true),   // PreferenceSharing
            (5, "c105", false, true),   // CredentialSharing
            (6, "c106", false, false),  // Personalization
            (7, "c107", false, false),  // ProactiveCommunications
            (8, "c108", false, false),  // Marketing
            (9, "c109", false, true),   // Recording
        };

        foreach (var (purpose, suffix, required, sensitive) in expected)
        {
            var row = rows.SingleOrDefault(r => (int)r["Purpose"]! == purpose);
            row.Should().NotBeNull($"purpose {purpose} must be seeded");
            row!["Id"].Should().Be(Guid.Parse($"00000000-0000-0000-0000-00000000{suffix}"));
            row["Version"].Should().Be(1);
            row["IsRequiredForPriority"].Should().Be(required, $"purpose {purpose} required flag");
            row["IsSensitive"].Should().Be(sensitive, $"purpose {purpose} sensitive flag");
            row["IsActive"].Should().Be(true);
            row["TitleVi"]!.ToString().Should().NotBeNullOrWhiteSpace();
            row["DescriptionVi"]!.ToString().Should().NotBeNullOrWhiteSpace();
            row["LegalBasis"]!.ToString().Should().NotBeNullOrWhiteSpace();
        }
    }
}
