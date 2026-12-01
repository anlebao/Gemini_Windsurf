using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using VanAn.CoreHub.Infrastructure.Entities;

namespace VanAn.CoreHub.Infrastructure.Configurations;

/// <summary>
/// LIVESTREAM G3 (FR-C1): phiên live control-plane — key lưu hash unique,
/// index (TenantId, Status) cho badge storefront "đang live".
/// </summary>
public class LivestreamSessionConfiguration : IEntityTypeConfiguration<LivestreamSessionEntity>
{
    public void Configure(EntityTypeBuilder<LivestreamSessionEntity> builder)
    {
        builder.ToTable("LivestreamSessions");

        builder.HasKey(e => e.Id);
        builder.Property("TenantId").IsRequired();

        builder.Property(e => e.StreamKeyHash).IsRequired().HasMaxLength(64);
        builder.HasIndex(e => e.StreamKeyHash).IsUnique();

        builder.Property(e => e.Title).IsRequired().HasMaxLength(200);
        builder.Property(e => e.Status).IsRequired().HasDefaultValue(0);
        builder.Property(e => e.ViewerPeak).IsRequired().HasDefaultValue(0);
        builder.Property(e => e.PinnedItemsJson).HasMaxLength(4000);
        builder.Property(e => e.InterruptedAt);

        // Badge storefront + auth hook path
        builder.HasIndex("TenantId", nameof(LivestreamSessionEntity.Status));
    }
}
