using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Audit;

namespace VanAn.CoreHub.Infrastructure
{
    /// <summary>
    /// Accounting-only DbContext abstraction — always PostgreSQL (online).
    /// Enforces ADR-001: "accounting always online" + ADR-003 immutability compliance.
    /// Implemented by VanAnDbContext (PostgreSQL). NOT implemented by ShopERPDbContext (SQLite — business only).
    /// </summary>
    public interface IAccountingDbContext : IDisposable
    {
        DbSet<AccountingEntry> AccountingEntries { get; }
        DbSet<JournalEntry> JournalEntries { get; }
        DbSet<AuditLog> AuditLogs { get; }
        DbSet<PendingInvoiceQueue> PendingInvoiceQueues { get; }
        DbSet<VanAn.CoreHub.Infrastructure.Entities.AccountChartEntity> AccountCharts { get; }
        DbSet<VanAn.CoreHub.Infrastructure.Entities.PeriodClosingStatusEntity> PeriodClosingStatuses { get; }
        DbSet<VanAn.CoreHub.Infrastructure.Entities.EntryPostingStatusEntity> EntryPostingStatuses { get; }
        DbSet<VanAn.CoreHub.Infrastructure.Entities.TenantAccountChartEntity> TenantAccountCharts { get; }
        DbSet<VanAn.CoreHub.Infrastructure.Entities.AccountMappingRuleEntity> AccountMappingRules { get; }
        DbSet<VanAn.CoreHub.Infrastructure.Entities.VoucherSequenceEntity> VoucherSequences { get; }
        DbSet<VanAn.CoreHub.Infrastructure.Entities.AttachmentEntity> Attachments { get; }
        DbSet<VanAn.CoreHub.Infrastructure.Entities.BankAccountEntity> BankAccounts { get; }
        DbSet<VanAn.CoreHub.Infrastructure.Entities.InternalTransferEntity> InternalTransfers { get; }
        DbSet<VanAn.CoreHub.Infrastructure.Entities.OrderPaymentEntity> OrderPayments { get; }
        DbSet<VanAn.CoreHub.Infrastructure.Entities.ReconciliationItemEntity> ReconciliationItems { get; }
        DbSet<VanAn.CoreHub.Infrastructure.Entities.BankStatementLineEntity> BankStatementLines { get; }
        DbSet<VanAn.CoreHub.Infrastructure.Entities.PurchaseReceiptEntity> PurchaseReceipts { get; }
        DbSet<VanAn.CoreHub.Infrastructure.Entities.PurchaseReceiptLineEntity> PurchaseReceiptLines { get; }

        Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
        Task<IDbContextTransaction> BeginTransactionAsync(CancellationToken cancellationToken = default);

        /// <summary>EF Core provider name — used for provider-specific query logic (e.g. server-side decimal SUM on PostgreSQL vs client fallback on SQLite, mirroring IVanAnDbContext.ProviderName).</summary>
        string ProviderName { get; }
    }
}
