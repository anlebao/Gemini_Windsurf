using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using VanAn.Shared.Domain;
using VanAn.Shared.Domain.Aggregates.WalletAggregate;

namespace VanAn.CoreHub.Infrastructure.Configurations
{
    /// <summary>
    /// EF Core configuration for TncnWithholding — A1 (TT 111/2013 sửa TT 92/2015).
    /// Sổ khấu trừ TNCN tại nguồn — append-only, UX unique per WithdrawalRequestId (idempotent).
    /// </summary>
    public class TncnWithholdingConfiguration : IEntityTypeConfiguration<TncnWithholding>, IEntityConfiguration
    {
        public void Configure(EntityTypeBuilder<TncnWithholding> builder)
        {
            builder.HasKey(e => e.Id);
            builder.Property(e => e.WithdrawalRequestId).IsRequired();
            builder.Property(e => e.PayeeCustomerId).IsRequired();
            builder.Property(e => e.GrossAmount).HasPrecision(18, 2).IsRequired();
            builder.Property(e => e.WithheldAmount).HasPrecision(18, 2).IsRequired();
            builder.Property(e => e.NetAmount).HasPrecision(18, 2).IsRequired();
            builder.Property(e => e.Rate).HasPrecision(9, 4).IsRequired();
            builder.Property(e => e.TenantId)
                .HasConversion(id => id.Value, value => new TenantId(value));
            builder.HasIndex(e => e.WithdrawalRequestId).IsUnique()
                .HasDatabaseName("UX_TncnWithholdings_WithdrawalRequestId");
            builder.HasIndex(e => new { e.TenantId, e.CreatedAt })
                .HasDatabaseName("IX_TncnWithholdings_Tenant_CreatedAt");
            builder.HasIndex(e => e.PayeeCustomerId)
                .HasDatabaseName("IX_TncnWithholdings_PayeeCustomerId");
        }
    }
}
