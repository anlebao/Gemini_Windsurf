using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using VanAn.Shared.Domain.Aggregates.PriorityPrivacyAggregate;

namespace VanAn.CoreHub.Infrastructure.Configurations
{
    /// <summary>
    /// PR1C: DataAccessAudit — append-only PG-only compliance log (platform-level TenantId).
    /// High-volume table: retention worker purges past PrivacyAuditRetentionDays (730d default).
    /// Metadata only — FieldsAccessed/Endpoint/ReasonCode carry field/category NAMES, never PII values.
    /// </summary>
    public class DataAccessAuditConfiguration : IEntityTypeConfiguration<DataAccessAudit>, IEntityConfiguration
    {
        public void Configure(EntityTypeBuilder<DataAccessAudit> builder)
        {
            _ = builder.ToTable("DataAccessAudits");
            _ = builder.HasKey(e => e.Id);

            // SINGLE-IDENTITY: factory syncs Id = DataAccessAuditId.Value; business key is never a DB column.
            _ = builder.Ignore(e => e.DataAccessAuditId);

            _ = builder.Property(e => e.TenantId).IsRequired();
            _ = builder.Property(e => e.CustomerId).IsRequired();
            _ = builder.Property(e => e.ActorType).HasConversion<int>().IsRequired();
            _ = builder.Property(e => e.ActorUserId);
            _ = builder.Property(e => e.AccessorTenantId);
            _ = builder.Property(e => e.Action).HasConversion<int>().IsRequired();
            _ = builder.Property(e => e.Purpose).HasConversion<int?>();
            _ = builder.Property(e => e.DataCategory).HasConversion<int?>();
            _ = builder.Property(e => e.FieldsAccessed).HasMaxLength(1000);
            _ = builder.Property(e => e.Endpoint).IsRequired().HasMaxLength(200);
            _ = builder.Property(e => e.Outcome).HasConversion<int>().IsRequired();
            _ = builder.Property(e => e.ReasonCode).HasMaxLength(100);
            _ = builder.Property(e => e.AccessedAt).IsRequired();
            _ = builder.Property(e => e.CorrelationId);
            _ = builder.Property(e => e.CreatedAt);
            _ = builder.Property(e => e.UpdatedAt);

            _ = builder.HasIndex(e => new { e.CustomerId, e.AccessedAt })
                .IsDescending(false, true)
                .HasDatabaseName("IX_DataAccessAudits_Customer_AccessedAt");
            _ = builder.HasIndex(e => new { e.AccessorTenantId, e.AccessedAt })
                .IsDescending(false, true)
                .HasDatabaseName("IX_DataAccessAudits_AccessorTenant_AccessedAt");
            _ = builder.HasIndex(e => new { e.ActorType, e.AccessedAt })
                .IsDescending(false, true)
                .HasDatabaseName("IX_DataAccessAudits_ActorType_AccessedAt");
        }
    }
}
