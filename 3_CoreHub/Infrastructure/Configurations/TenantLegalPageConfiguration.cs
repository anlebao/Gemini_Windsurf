using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using VanAn.Shared.Domain.Aggregates.TenantAggregate;

namespace VanAn.CoreHub.Infrastructure.Configurations
{
    /// <summary>PG-only (Gateway). Cố ý không implement IEntityConfiguration để ShopERPDbContext (SQLite) không quét.</summary>
    public class TenantLegalPageConfiguration : IEntityTypeConfiguration<TenantLegalPage>
    {
        public void Configure(EntityTypeBuilder<TenantLegalPage> builder)
        {
            builder.ToTable("TenantLegalPages");

            _ = builder.HasKey(e => e.Id);
            _ = builder.Ignore(e => e.PageId);

            _ = builder.Property(e => e.Key).IsRequired().HasMaxLength(50);
            _ = builder.Property(e => e.RenderedHtml).IsRequired();
            _ = builder.Property(e => e.IsPublished).IsRequired();

            builder.HasOne<Tenant>()
                .WithMany()
                .HasForeignKey(e => e.TenantId)
                .OnDelete(DeleteBehavior.Cascade);

            _ = builder.HasIndex(e => new { e.TenantId, e.Key }).IsUnique().HasDatabaseName("IX_TenantLegalPages_TenantId_Key");
        }
    }
}
