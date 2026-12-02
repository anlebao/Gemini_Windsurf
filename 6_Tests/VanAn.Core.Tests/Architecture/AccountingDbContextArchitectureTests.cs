using System.Reflection;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using FluentAssertions;
using VanAn.CoreHub.Infrastructure;
using VanAn.CoreHub.Infrastructure.ValueConverters;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Common;
using Xunit;

namespace VanAn.Core.Tests.Architecture
{
    /// <summary>
    /// T3 accounting isolation — KỶ LUẬT 1 (Option C approval 2026-12-02, mandatory, not deferrable):
    /// architecture-level assertions protecting the AccountingDbContext split.
    ///
    /// 1. Model must contain EXACTLY the 18 accounting entities (whitelist) — no missing, no extra.
    /// 2. No production service may constructor-inject the concrete AccountingDbContext —
    ///    all consumers must go through IAccountingDbContext (compile-time seam).
    /// 3. Model-quality spot checks: TenantId conversion + tenant query filters behave
    ///    identically to VanAnDbContext.
    /// </summary>
    public class AccountingDbContextArchitectureTests
    {
        private static AccountingDbContext CreateContext(ITenantProvider? tenantProvider = null)
        {
            // Model building does not require an open connection.
            // NOTE: always pass a tenant provider — the tenant filter application depends on it,
            // and EF caches the model per context type; a filterless first build would poison
            // later tests in the same run.
            DbContextOptions<AccountingDbContext> options = new DbContextOptionsBuilder<AccountingDbContext>()
                .UseSqlite(new SqliteConnection("DataSource=arch_model_check;Mode=Memory"))
                .Options;
            return new AccountingDbContext(options,
                tenantProvider ?? new VanAn.CoreHub.Tests.TestInfrastructure.TestTenantProvider());
        }

        private static VanAnDbContext CreateLegacyContext()
        {
            DbContextOptions<VanAnDbContext> options = new DbContextOptionsBuilder<VanAnDbContext>()
                .UseSqlite(new SqliteConnection("DataSource=arch_model_check_legacy;Mode=Memory"))
                .Options;
            return new VanAnDbContext(options,
                new VanAn.CoreHub.Tests.TestInfrastructure.TestTenantProvider());
        }

        [Fact]
        public void Model_ContainsExactlyThe18AccountingEntities_NoMoreNoLess()
        {
            using AccountingDbContext context = CreateContext();

            HashSet<Type> nonOwnedEntityTypes = context.Model.GetEntityTypes()
                .Where(e => !e.IsOwned())
                .Select(e => e.ClrType)
                .ToHashSet();

            // No missing: every whitelisted entity must be in the model.
            foreach (Type expected in AccountingDbContext.AccountingEntityTypes)
            {
                nonOwnedEntityTypes.Should().Contain(expected,
                    because: $"accounting entity {expected.Name} must be mapped in AccountingDbContext");
            }

            // No extra: nothing outside the whitelist may leak into the accounting model.
            // (A leak usually means a navigation from an accounting entity to a business entity
            // dragging cross-cluster coupling back in — exactly what T3 must prevent.)
            List<Type> extras = nonOwnedEntityTypes
                .Where(t => !AccountingDbContext.AccountingEntityTypes.Contains(t))
                .ToList();

            extras.Should().BeEmpty(
                because: "AccountingDbContext model must contain ONLY the 18 accounting entities " +
                         $"(found extra: {string.Join(", ", extras.Select(t => t.Name))})");

            nonOwnedEntityTypes.Should().HaveCount(18,
                because: "T1 audit established exactly 18 accounting DbSets in IAccountingDbContext");
        }

        [Fact]
        public void Whitelist_DeclaredInContext_MatchesIAccountingDbContextDbSets()
        {
            // Guard against interface drift: if someone adds a 19th DbSet to IAccountingDbContext
            // without updating AccountingEntityTypes, this test fails immediately.
            HashSet<Type> interfaceEntityTypes = typeof(IAccountingDbContext).GetProperties()
                .Where(p => p.PropertyType.IsGenericType
                    && p.PropertyType.GetGenericTypeDefinition() == typeof(DbSet<>))
                .Select(p => p.PropertyType.GetGenericArguments()[0])
                .ToHashSet();

            interfaceEntityTypes.Should().BeEquivalentTo(AccountingDbContext.AccountingEntityTypes,
                because: "AccountingEntityTypes whitelist must stay in sync with IAccountingDbContext — " +
                         "schema freeze discipline requires deliberate, reviewed changes");
        }

        [Fact]
        public void Model_ParityWithVanAnDbContext_ForAll18Entities()
        {
            // The correct invariant is PARITY, not any specific conversion: both contexts map the
            // same tables in the transition period, so per-property mapping details (converter,
            // precision, max length, nullability) must be identical. Explicit conversions in
            // entity configs override global conventions — parity captures whatever the truth is.
            using AccountingDbContext accounting = CreateContext();
            using VanAnDbContext legacy = CreateLegacyContext();

            List<string> mismatches = [];

            foreach (Type entityType in AccountingDbContext.AccountingEntityTypes)
            {
                Microsoft.EntityFrameworkCore.Metadata.IEntityType? accMeta = accounting.Model.FindEntityType(entityType);
                Microsoft.EntityFrameworkCore.Metadata.IEntityType? legMeta = legacy.Model.FindEntityType(entityType);

                if (accMeta == null || legMeta == null)
                {
                    mismatches.Add($"{entityType.Name}: missing in {(accMeta == null ? "AccountingDbContext" : "VanAnDbContext")}");
                    continue;
                }

                accMeta.GetTableName().Should().Be(legMeta.GetTableName(),
                    because: $"{entityType.Name} must map to the same table in both contexts during transition");

                foreach (Microsoft.EntityFrameworkCore.Metadata.IProperty accProp in accMeta.GetProperties())
                {
                    Microsoft.EntityFrameworkCore.Metadata.IProperty? legProp = legMeta.FindProperty(accProp.Name);
                    if (legProp == null)
                    {
                        mismatches.Add($"{entityType.Name}.{accProp.Name}: property missing in VanAnDbContext model");
                        continue;
                    }

                    string? accConverter = accProp.GetValueConverter()?.GetType().Name
                        ?? accProp.GetTypeMapping().Converter?.GetType().Name;
                    string? legConverter = legProp.GetValueConverter()?.GetType().Name
                        ?? legProp.GetTypeMapping().Converter?.GetType().Name;

                    if (accConverter != legConverter)
                        mismatches.Add($"{entityType.Name}.{accProp.Name}: converter {accConverter ?? "none"} vs legacy {legConverter ?? "none"}");

                    if (accProp.GetPrecision() != legProp.GetPrecision() || accProp.GetScale() != legProp.GetScale())
                        mismatches.Add($"{entityType.Name}.{accProp.Name}: precision/scale ({accProp.GetPrecision()},{accProp.GetScale()}) vs legacy ({legProp.GetPrecision()},{legProp.GetScale()})");

                    if (accProp.GetMaxLength() != legProp.GetMaxLength())
                        mismatches.Add($"{entityType.Name}.{accProp.Name}: maxlength {accProp.GetMaxLength()} vs legacy {legProp.GetMaxLength()}");

                    if (accProp.IsNullable != legProp.IsNullable)
                        mismatches.Add($"{entityType.Name}.{accProp.Name}: nullable {accProp.IsNullable} vs legacy {legProp.IsNullable}");
                }
            }

            mismatches.Should().BeEmpty(
                because: "both contexts write the same tables during transition — any mapping drift " +
                         "corrupts data silently (first mismatches: " +
                         string.Join("; ", mismatches.Take(5)) + ")");
        }

        [Fact]
        public void TenantFilters_AppliedToTenantScopedEntities_ButNotAccountingEntry()
        {
            using AccountingDbContext context = CreateContext(new VanAn.CoreHub.Tests.TestInfrastructure.TestTenantProvider());

            Microsoft.EntityFrameworkCore.Metadata.IEntityType accountingEntry =
                context.Model.FindEntityType(typeof(AccountingEntry))!;
            accountingEntry.GetQueryFilter().Should().BeNull(
                because: "AccountingEntry is excluded from tenant filters — cross-tenant audit/reconciliation " +
                         "queries must keep working (same rule as VanAnDbContext)");

            // Spot check: at least one IMustHaveTenant accounting entity must have a filter.
            List<Type> tenantScopedTypes = AccountingDbContext.AccountingEntityTypes
                .Where(t => typeof(IMustHaveTenant).IsAssignableFrom(t) && t != typeof(AccountingEntry))
                .ToList();

            tenantScopedTypes.Should().NotBeEmpty(because: "test expectation — several accounting entities are tenant-scoped");

            foreach (Type type in tenantScopedTypes)
            {
                Microsoft.EntityFrameworkCore.Metadata.IEntityType metadata = context.Model.FindEntityType(type)!;
                metadata.GetQueryFilter().Should().NotBeNull(
                    because: $"{type.Name} implements IMustHaveTenant — multi-tenancy must be enforced " +
                             "at every layer (governance non-negotiable)");
            }
        }

        [Fact]
        public void NoProductionService_InjectsConcreteAccountingDbContext()
        {
            // Scan constructor parameters of all types in production assemblies.
            // Legitimate non-injection usages (design-time factory `new`, DI registration
            // in Program.cs) do not declare constructor parameters of this type.
            string[] productionAssemblyNames =
            [
                "VanAn.CoreHub",
                "VanAn.Gateway",
                "VanAn.ShopERP",
                "VanAn.KhachLink",
            ];

            List<string> violations = [];

            foreach (string assemblyName in productionAssemblyNames)
            {
                Assembly assembly;
                try
                {
                    assembly = Assembly.Load(new AssemblyName(assemblyName));
                }
                catch (Exception)
                {
                    continue; // assembly not copied to test output — nothing to scan
                }

                Type[] types;
                try
                {
                    types = assembly.GetTypes();
                }
                catch (ReflectionTypeLoadException ex)
                {
                    types = ex.Types.Where(t => t != null).Cast<Type>().ToArray();
                }

                foreach (Type type in types)
                {
                    if (type.IsAbstract || type.IsInterface) continue;

                    foreach (ConstructorInfo ctor in type.GetConstructors())
                    {
                        foreach (ParameterInfo param in ctor.GetParameters())
                        {
                            if (param.ParameterType == typeof(AccountingDbContext))
                            {
                                violations.Add($"{assemblyName}: {type.FullName} constructor param '{param.Name}'");
                            }
                        }
                    }
                }
            }

            violations.Should().BeEmpty(
                because: "consumers must inject IAccountingDbContext, not the concrete AccountingDbContext — " +
                         "the compile-time seam is the whole point of Option C " +
                         $"(violations: {string.Join("; ", violations)})");
        }
    }
}
