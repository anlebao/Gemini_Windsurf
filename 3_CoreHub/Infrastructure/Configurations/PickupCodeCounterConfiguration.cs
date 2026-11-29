using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using VanAn.CoreHub.Infrastructure.Entities;

namespace VanAn.CoreHub.Infrastructure.Configurations;

/// <summary>
/// CAFE TAKE-AWAY W3-1 (D1): counter mã lấy đồ per (tenant, ngày).
/// Unique index (TenantId, Day) + Counter là concurrency token → increment race-safe.
/// </summary>
public class PickupCodeCounterConfiguration : IEntityTypeConfiguration<PickupCodeCounterEntity>
{
    public void Configure(EntityTypeBuilder<PickupCodeCounterEntity> builder)
    {
        builder.ToTable("PickupCodeCounters");

        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).ValueGeneratedOnAdd();
        builder.Property("TenantId").IsRequired();

        builder.Property(e => e.Day).IsRequired().HasMaxLength(10);
        builder.Property(e => e.Counter).IsRequired().IsConcurrencyToken();
        builder.HasIndex("TenantId", nameof(PickupCodeCounterEntity.Day)).IsUnique();
    }
}