using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using VanAn.CoreHub.Infrastructure.Entities;

namespace VanAn.CoreHub.Infrastructure.Configurations;

/// <summary>
/// CAFE TAKE-AWAY W3-1 (D1): mã lấy đồ gán cho order — PK = OrderId (Single-Identity).
/// </summary>
public class PickupCodeRecordConfiguration : IEntityTypeConfiguration<PickupCodeRecordEntity>
{
    public void Configure(EntityTypeBuilder<PickupCodeRecordEntity> builder)
    {
        builder.ToTable("PickupCodeRecords");

        builder.HasKey(e => e.Id); // Id == OrderId
        builder.Property("TenantId").IsRequired();

        builder.Property(e => e.Code).IsRequired().HasMaxLength(8);
    }
}