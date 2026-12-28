using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using VanAn.Shared.Domain;

namespace VanAn.CoreHub.Infrastructure.Configurations
{
    /// <summary>
    /// PR6C (SRS v2.2): prepaid credit wallet — 3 global entities PG-only (TenantId.Empty).
    /// Single-identity pattern. Ledger append-only: không có update/delete path nào.
    /// </summary>
    public class PriorityCreditAccountConfiguration : IEntityTypeConfiguration<PriorityCreditAccount>
    {
        public void Configure(EntityTypeBuilder<PriorityCreditAccount> builder)
        {
            _ = builder.HasKey(e => e.Id);
            _ = builder.Ignore(e => e.PriorityCreditAccountId);
            _ = builder.Property(e => e.BalanceVnd).HasPrecision(18, 2).IsRequired();
            _ = builder.HasIndex(e => e.CustomerId).IsUnique();
        }
    }

    public class PriorityCreditLedgerConfiguration : IEntityTypeConfiguration<PriorityCreditLedger>
    {
        public void Configure(EntityTypeBuilder<PriorityCreditLedger> builder)
        {
            _ = builder.HasKey(e => e.Id);
            _ = builder.Ignore(e => e.PriorityCreditLedgerId);
            _ = builder.Property(e => e.AmountVnd).HasPrecision(18, 2).IsRequired();
            _ = builder.Property(e => e.BalanceAfterVnd).HasPrecision(18, 2).IsRequired();
            _ = builder.Property(e => e.ReferenceType).HasMaxLength(40).IsRequired();
            _ = builder.Property(e => e.IdempotencyKey).HasMaxLength(120).IsRequired();
            _ = builder.Property(e => e.Note).HasMaxLength(500);
            _ = builder.HasIndex(e => e.IdempotencyKey).IsUnique();
            _ = builder.HasIndex(e => e.AccountId);
            _ = builder.HasIndex(e => new { e.AttributedTenantId, e.Kind }); // settlement report query
        }
    }

    public class PriorityCreditLotConfiguration : IEntityTypeConfiguration<PriorityCreditLot>
    {
        public void Configure(EntityTypeBuilder<PriorityCreditLot> builder)
        {
            _ = builder.HasKey(e => e.Id);
            _ = builder.Ignore(e => e.PriorityCreditLotId);
            _ = builder.Property(e => e.PlanCode).HasMaxLength(50).IsRequired();
            _ = builder.Property(e => e.GrantedVnd).HasPrecision(18, 2).IsRequired();
            _ = builder.Property(e => e.RemainingVnd).HasPrecision(18, 2).IsRequired();
            // PR7A (SRS v2.3 §4.5): tenant phát hành silo lot — null = platform.
            _ = builder.Property(e => e.AttributedTenantId);
            _ = builder.HasIndex(e => new { e.AccountId, e.Status });
            _ = builder.HasIndex(e => new { e.Status, e.ExpiresAt }); // expiry worker scan
            _ = builder.HasIndex(e => e.AttributedTenantId); // settlement per-tenant query
        }
    }

    /// <summary>PR6F (ONB-4): gift claim code — unique index Code, lookup theo purchaser/status.</summary>
    public class PriorityGiftCodeConfiguration : IEntityTypeConfiguration<PriorityGiftCode>
    {
        public void Configure(EntityTypeBuilder<PriorityGiftCode> builder)
        {
            _ = builder.HasKey(e => e.Id);
            _ = builder.Ignore(e => e.PriorityGiftCodeId);
            _ = builder.Property(e => e.Code).IsRequired().HasMaxLength(20);
            _ = builder.HasIndex(e => e.Code).IsUnique();
            _ = builder.Property(e => e.PlanCode).IsRequired().HasMaxLength(50);
            _ = builder.HasIndex(e => new { e.PurchaserCustomerId, e.Status });
            _ = builder.HasIndex(e => new { e.Status, e.ClaimExpiresAtUtc }); // expiry scan
        }
    }

    /// <summary>PR6E (CI-D): staff check-in audit — append-only, index theo tenant/staff cho audit query.</summary>
    public class PriorityStaffCheckinAuditConfiguration : IEntityTypeConfiguration<PriorityStaffCheckinAudit>
    {
        public void Configure(EntityTypeBuilder<PriorityStaffCheckinAudit> builder)
        {
            _ = builder.HasKey(e => e.Id);
            _ = builder.Ignore(e => e.PriorityStaffCheckinAuditId);
            _ = builder.HasIndex(e => new { e.TenantRef, e.CreatedAtUtc });
            _ = builder.HasIndex(e => e.StaffUserId);
            _ = builder.HasIndex(e => e.SessionId);
        }
    }
}
