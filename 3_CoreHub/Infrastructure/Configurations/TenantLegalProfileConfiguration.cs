using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using VanAn.Shared.Domain.Aggregates.TenantAggregate;

namespace VanAn.CoreHub.Infrastructure.Configurations
{
    /// <summary>PG-only (Gateway). Cố ý không implement IEntityConfiguration để ShopERPDbContext (SQLite) không quét.</summary>
    public class TenantLegalProfileConfiguration : IEntityTypeConfiguration<TenantLegalProfile>
    {
        public void Configure(EntityTypeBuilder<TenantLegalProfile> builder)
        {
            builder.ToTable("TenantLegalProfiles");

            _ = builder.HasKey(e => e.Id);
            _ = builder.Ignore(e => e.ProfileId);

            _ = builder.Property(e => e.SellerType).HasConversion<int>().IsRequired();
            _ = builder.Property(e => e.RepresentativeName).IsRequired().HasMaxLength(200);
            _ = builder.Property(e => e.RepresentativeTitle).HasMaxLength(100);
            _ = builder.Property(e => e.Cccd).HasMaxLength(12);
            _ = builder.Property(e => e.BusinessLicenseNo).HasMaxLength(50);
            _ = builder.Property(e => e.BusinessLicenseIssuePlace).HasMaxLength(200);
            _ = builder.Property(e => e.BankName).HasMaxLength(200);
            _ = builder.Property(e => e.BankAccountNumber).HasMaxLength(50);
            _ = builder.Property(e => e.BankAccountHolder).HasMaxLength(200);
            _ = builder.Property(e => e.IspName).IsRequired().HasMaxLength(200);
            _ = builder.Property(e => e.WorkingHours).HasMaxLength(200);
            _ = builder.Property(e => e.DossierStatus).HasConversion<int>().IsRequired();
            _ = builder.Property(e => e.MoitPublicUrl).HasMaxLength(1000);

            builder.HasOne<Tenant>()
                .WithMany()
                .HasForeignKey(e => e.TenantId)
                .OnDelete(DeleteBehavior.Cascade);

            _ = builder.HasIndex(e => e.TenantId).IsUnique().HasDatabaseName("IX_TenantLegalProfiles_TenantId");
        }
    }
}
