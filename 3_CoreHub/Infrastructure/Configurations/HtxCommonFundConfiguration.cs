using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using VanAn.Shared.Domain.Aggregates.CooperativeEconomicAggregate;

namespace VanAn.CoreHub.Infrastructure.Configurations
{
    /// <summary>CE-2.2: HtxCommonFund — singleton per HTX (UX TenantId) + FundEntry append-only.</summary>
    public class HtxCommonFundConfiguration : IEntityTypeConfiguration<HtxCommonFund>, IEntityConfiguration
    {
        public void Configure(EntityTypeBuilder<HtxCommonFund> builder)
        {
            _ = builder.ToTable("HtxCommonFunds");
            _ = builder.HasKey(e => e.Id);
            _ = builder.HasIndex(e => e.TenantId).IsUnique().HasDatabaseName("UX_HtxCommonFunds_TenantId");
            _ = builder.Property(e => e.DissolutionDisposition).HasMaxLength(2000);
            _ = builder.HasMany(e => e.Entries)
                .WithOne()
                .HasForeignKey(e => e.FundId)
                .OnDelete(DeleteBehavior.Restrict);
            _ = builder.Ignore(e => e.Balance);
        }
    }

    public class FundEntryConfiguration : IEntityTypeConfiguration<FundEntry>, IEntityConfiguration
    {
        public void Configure(EntityTypeBuilder<FundEntry> builder)
        {
            _ = builder.ToTable("FundEntries");
            _ = builder.HasKey(e => e.Id);
            _ = builder.Property(e => e.Period).HasMaxLength(32).IsRequired();
            _ = builder.Property(e => e.Source).HasConversion<string>().HasMaxLength(32).IsRequired();
            _ = builder.Property(e => e.Amount).HasPrecision(18, 2).IsRequired();
            _ = builder.Property(e => e.Basis).HasMaxLength(500);
            _ = builder.Property(e => e.DocumentRef).HasMaxLength(128);
            _ = builder.HasIndex(e => e.FundId).HasDatabaseName("IX_FundEntries_FundId");
            _ = builder.HasIndex(e => e.TenantId).HasDatabaseName("IX_FundEntries_TenantId");
            _ = builder.HasIndex(e => e.Period).HasDatabaseName("IX_FundEntries_Period");
            _ = builder.ToTable(t => t.HasCheckConstraint("CK_FundEntries_Amount_NotZero", "\"Amount\" <> 0"));
        }
    }
}
