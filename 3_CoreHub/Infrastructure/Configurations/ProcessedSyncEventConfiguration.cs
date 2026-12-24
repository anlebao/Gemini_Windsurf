using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace VanAn.CoreHub.Infrastructure.Configurations
{
    /// <summary>PA-7: ingest dedup ledger — EventId is the unique guard.</summary>
    public class ProcessedSyncEventConfiguration : IEntityTypeConfiguration<ProcessedSyncEvent>, IEntityConfiguration
    {
        public void Configure(EntityTypeBuilder<ProcessedSyncEvent> builder)
        {
            _ = builder.ToTable("ProcessedSyncEvents");
            _ = builder.HasKey(e => new { e.EventId, e.Subscriber });
            _ = builder.Property(e => e.Subscriber).HasMaxLength(100).IsRequired().HasDefaultValue("");
            _ = builder.Property(e => e.Subject).HasMaxLength(300).IsRequired();
            _ = builder.Property(e => e.EventType).HasMaxLength(200).IsRequired();
            _ = builder.Property(e => e.RoutingKey).HasMaxLength(100).IsRequired(false);
            _ = builder.Property(e => e.ProcessedAt).HasDefaultValueSql("CURRENT_TIMESTAMP");
            _ = builder.HasIndex(e => e.ProcessedAt);
        }
    }
}
