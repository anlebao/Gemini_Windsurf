using Microsoft.Data.Sqlite;
using VanAn.CoreHub.Infrastructure;

namespace VanAn.CoreHub.Tests.TestInfrastructure
{
    /// <summary>
    /// Wrapper class to bind SQLite connection lifespan to DbContext lifespan.
    /// Ensures proper disposal of both context and connection.
    /// NO DI - direct instantiation only.
    /// </summary>
    public sealed class TestContextScope(VanAnDbContext context, SqliteConnection? connection = null, TestTenantProvider? tenantProvider = null, AccountingDbContext? accountingContext = null) : IDisposable
    {
        private readonly SqliteConnection? _connection = connection;
        public VanAnDbContext Context { get; } = context;

        /// <summary>
        /// T3 harness migration: the dedicated accounting context sharing the same SQLite
        /// database. Accounting services under test should receive THIS context where their
        /// constructor expects IAccountingDbContext — it exercises the new 18-entity model
        /// instead of the legacy full model. Schema is created once by the legacy context
        /// (its model is a superset), so no separate EnsureCreated is needed.
        /// </summary>
        public AccountingDbContext? AccountingContext { get; } = accountingContext;

        /// <summary>
        /// The TestTenantProvider used by this context - allows tests to read
        /// or update the active tenant after seeding data.
        /// </summary>
        public TestTenantProvider? TenantProvider { get; } = tenantProvider;

        /// <summary>
        /// Convenience: the Guid used by the global query filter for this context.
        /// </summary>
        public Guid ActiveTenantId => TenantProvider?.TenantId ?? context.CurrentTenantId;

        public void Dispose()
        {
            AccountingContext?.Dispose();
            Context?.Dispose();
            _connection?.Dispose();
        }
    }
}
