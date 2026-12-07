using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace VanAn.CoreHub.Infrastructure.Configurations
{
    /// <summary>
    /// PA-10: CellReceipt — central PG mirror of cell-issued local receipts.
    /// LocalReceiptNumber is unique per cell; composite unique (CellCode, LocalReceiptNumber)
    /// guards dedup on event redelivery. PG-only on central — Ignored in ShopERP SQLite model.
    /// </summary>
    public class CellReceiptConfiguration : IEntityTypeConfiguration<CellReceipt>, IEntityConfiguration
    {
        public void Configure(EntityTypeBuilder<CellReceipt> builder)
        {
            _ = builder.ToTable("CellReceipts");
            _ = builder.HasKey(e => e.Id);
            _ = builder.Property(e => e.CellCode).HasMaxLength(100).IsRequired();
            _ = builder.Property(e => e.LocalReceiptNumber).HasMaxLength(200).IsRequired();
            _ = builder.Property(e => e.VoucherNumber).HasMaxLength(100).IsRequired(false);
            _ = builder.HasIndex(e => new { e.CellCode, e.LocalReceiptNumber }).IsUnique();
            _ = builder.HasIndex(e => e.OrderId);
            _ = builder.HasIndex(e => e.TenantId);
        }
    }
}
