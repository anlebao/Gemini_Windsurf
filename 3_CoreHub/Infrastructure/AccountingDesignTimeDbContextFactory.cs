using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace VanAn.CoreHub.Infrastructure
{
    /// <summary>
    /// Design-time factory for AccountingDbContext (T3 Option C) — EF Core CLI tools only.
    /// Reads ConnectionStrings__AccountingConnection env var, falls back to PostgreSQL localhost.
    /// Migrations for this context live in Infrastructure/Migrations/Accounting (separate
    /// snapshot from VanAnDbContext — the two migration chains are independent).
    /// </summary>
    public class AccountingDesignTimeDbContextFactory : IDesignTimeDbContextFactory<AccountingDbContext>
    {
        public AccountingDbContext CreateDbContext(string[] args)
        {
            // Same rationale as DesignTimeDbContextFactory: legacy timestamp behavior must be
            // enabled at design time, otherwise scaffolded column types drift from runtime model.
            AppContext.SetSwitch("Npgsql.EnableLegacyTimestampBehavior", true);

            var optionsBuilder = new DbContextOptionsBuilder<AccountingDbContext>();

            string connectionString = Environment.GetEnvironmentVariable("ConnectionStrings__AccountingConnection")
                ?? "Host=localhost;Port=5432;Database=vanan_accounting;Username=vanan_dev;Password=VanAnLocal@2026";

            if (connectionString.StartsWith("Data Source=", StringComparison.OrdinalIgnoreCase))
                optionsBuilder.UseSqlite(connectionString);
            else
                optionsBuilder.UseNpgsql(connectionString);

            return new AccountingDbContext(optionsBuilder.Options);
        }
    }
}
