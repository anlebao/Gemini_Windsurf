using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using System.Linq.Expressions;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Audit;
using VanAn.Shared.Domain.Common;
using VanAn.CoreHub.Infrastructure.Entities;
using VanAn.CoreHub.Infrastructure.ValueConverters;

namespace VanAn.CoreHub.Infrastructure
{
    /// <summary>
    /// T3 accounting isolation (Option C — approved 2026-12-02): dedicated accounting-only DbContext.
    /// Model contains EXACTLY the 18 accounting entities declared in <see cref="IAccountingDbContext"/> —
    /// nothing more, nothing less (enforced by AccountingDbContextArchitectureTests).
    ///
    /// Transition notes:
    /// - VanAnDbContext still maps the same tables (legacy, unchanged) until the cleanup task
    ///   scheduled at cutoff + 1 quarter. During the transition, schema changes to accounting
    ///   entities are FORBIDDEN except true emergencies (schema freeze — see task_t3).
    /// - All consumers MUST inject IAccountingDbContext, never this concrete type
    ///   (enforced by architecture test).
    /// </summary>
    public class AccountingDbContext(DbContextOptions<AccountingDbContext> options, ITenantProvider tenantProvider = null!) : DbContext(options), IAccountingDbContext
    {
        private readonly ITenantProvider _tenantProvider = tenantProvider;

        // 🛡️ PUBLIC PROPERTY FOR EF Core Query Filter (same pattern as VanAnDbContext)
        public Guid CurrentTenantId => _tenantProvider?.TenantId ?? Guid.Empty;

        public string CurrentTenantIdString => CurrentTenantId.ToString();

        // TenantId value object — evaluated at QUERY TIME by the tenant filter expression.
        public TenantId CurrentTenantIdValue => new TenantId(CurrentTenantId);

        /// <summary>
        /// The exact 18 accounting entity types — single source of truth shared by
        /// OnModelCreating (config discovery predicate) and the architecture whitelist test.
        /// </summary>
        public static readonly IReadOnlySet<Type> AccountingEntityTypes = new HashSet<Type>
        {
            typeof(AccountingEntry),
            typeof(JournalEntry),
            typeof(AuditLog),
            typeof(PendingInvoiceQueue),
            typeof(AccountChartEntity),
            typeof(PeriodClosingStatusEntity),
            typeof(EntryPostingStatusEntity),
            typeof(TenantAccountChartEntity),
            typeof(AccountMappingRuleEntity),
            typeof(VoucherSequenceEntity),
            typeof(AttachmentEntity),
            typeof(BankAccountEntity),
            typeof(InternalTransferEntity),
            typeof(OrderPaymentEntity),
            typeof(ReconciliationItemEntity),
            typeof(BankStatementLineEntity),
            typeof(PurchaseReceiptEntity),
            typeof(PurchaseReceiptLineEntity),
        };

        public DbSet<AccountingEntry> AccountingEntries { get; set; }
        public DbSet<JournalEntry> JournalEntries { get; set; }
        public DbSet<AuditLog> AuditLogs { get; set; }
        public DbSet<PendingInvoiceQueue> PendingInvoiceQueues { get; set; }
        public DbSet<AccountChartEntity> AccountCharts { get; set; }
        public DbSet<PeriodClosingStatusEntity> PeriodClosingStatuses { get; set; }
        public DbSet<EntryPostingStatusEntity> EntryPostingStatuses { get; set; }
        public DbSet<TenantAccountChartEntity> TenantAccountCharts { get; set; }
        public DbSet<AccountMappingRuleEntity> AccountMappingRules { get; set; }
        public DbSet<VoucherSequenceEntity> VoucherSequences { get; set; }
        public DbSet<AttachmentEntity> Attachments { get; set; }
        public DbSet<BankAccountEntity> BankAccounts { get; set; }
        public DbSet<InternalTransferEntity> InternalTransfers { get; set; }
        public DbSet<OrderPaymentEntity> OrderPayments { get; set; }
        public DbSet<ReconciliationItemEntity> ReconciliationItems { get; set; }
        public DbSet<BankStatementLineEntity> BankStatementLines { get; set; }
        public DbSet<PurchaseReceiptEntity> PurchaseReceipts { get; set; }
        public DbSet<PurchaseReceiptLineEntity> PurchaseReceiptLines { get; set; }

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            // Business-key value objects must never become entities (Single-Identity Pattern).
            modelBuilder.Ignore<OrderId>();
            modelBuilder.Ignore<ElectronicInvoiceId>();
            modelBuilder.Ignore<InvoiceItemId>();
            modelBuilder.Ignore<TenantId>();
            modelBuilder.Ignore<JournalEntryId>();
            modelBuilder.Ignore<CustomerId>();
            modelBuilder.Ignore<ProductId>();

            base.OnModelCreating(modelBuilder);

            // AccountingPeriod is a computed value object, never mapped.
            _ = modelBuilder.Ignore<AccountingPeriod>();

            // Apply ONLY configurations targeting the 18 accounting entities.
            // Vanilla ApplyConfigurationsFromAssembly would drag every business entity
            // into this model (applying a config registers its entity).
            _ = modelBuilder.ApplyConfigurationsFromAssembly(
                typeof(AccountingDbContext).Assembly,
                configType => IsAccountingEntityConfig(configType));

            ApplyMultiTenancyFilters(modelBuilder);
        }

        private static bool IsAccountingEntityConfig(Type configType)
        {
            return configType.GetInterfaces()
                .Where(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IEntityTypeConfiguration<>))
                .Select(i => i.GetGenericArguments()[0])
                .Any(entityType => AccountingEntityTypes.Contains(entityType));
        }

        private void ApplyMultiTenancyFilters(ModelBuilder modelBuilder)
        {
            // Skip if tenant provider is null (design-time / migrations).
            if (_tenantProvider == null)
            {
                return;
            }

            // Same rules as VanAnDbContext, scoped to what exists in this model:
            // AccountingEntry excluded (cross-tenant audit/reconciliation queries).
            IEnumerable<Microsoft.EntityFrameworkCore.Metadata.IMutableEntityType> entityTypes = modelBuilder.Model.GetEntityTypes()
                .Where(e => typeof(IMustHaveTenant).IsAssignableFrom(e.ClrType)
                    && e.ClrType != typeof(AccountingEntry));

            AccountingDbContext capturedContext = this;

            System.Reflection.PropertyInfo tenantIdProp =
                typeof(IMustHaveTenant).GetProperty(nameof(IMustHaveTenant.TenantId))
                ?? throw new InvalidOperationException("IMustHaveTenant.TenantId property not found");

            System.Reflection.PropertyInfo currentTenantIdProp =
                typeof(AccountingDbContext).GetProperty(nameof(CurrentTenantIdValue))
                ?? throw new InvalidOperationException("AccountingDbContext.CurrentTenantIdValue not found");

            MemberExpression currentTenantIdExpr =
                Expression.Property(
                    Expression.Constant(capturedContext),
                    currentTenantIdProp);

            foreach (Microsoft.EntityFrameworkCore.Metadata.IMutableEntityType entityType in entityTypes)
            {
                Type clrType = entityType.ClrType;

                ParameterExpression parameter = Expression.Parameter(clrType, "e");

                MemberExpression entityTenantId =
                    Expression.Property(
                        Expression.Convert(parameter, typeof(IMustHaveTenant)),
                        tenantIdProp);

                BinaryExpression comparison =
                    Expression.Equal(entityTenantId, currentTenantIdExpr);

                LambdaExpression filterExpression =
                    Expression.Lambda(comparison, parameter);

                modelBuilder.Entity(clrType).HasQueryFilter(filterExpression);
            }
        }

        /// <summary>
        /// TenantId global type converter — same convention as VanAnDbContext so
        /// accounting entities behave identically on both SQLite (tests) and Npgsql.
        /// </summary>
        protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
        {
            _ = configurationBuilder.Properties<TenantId>()
                .HaveConversion<TenantIdConverter>();
        }

        public Task<IDbContextTransaction> BeginTransactionAsync(CancellationToken cancellationToken = default)
        {
            return Database.BeginTransactionAsync(cancellationToken);
        }

        /// <summary>EF Core provider name — used for provider-specific query logic (e.g. FOR UPDATE on PG).</summary>
        public string ProviderName => Database.ProviderName ?? string.Empty;
    }
}
