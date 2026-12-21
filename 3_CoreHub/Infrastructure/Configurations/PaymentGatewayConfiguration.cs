using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using VanAn.Shared.Domain.Aggregates.PaymentAggregate;

namespace VanAn.CoreHub.Infrastructure.Configurations
{
    /// <summary>
    /// A3 Phase B: PaymentProviderConfig (per-tenant Tingee merchant/shop/VA — no secrets)
    /// + GatewayPayment (payment link lifecycle; (Provider, ProviderOrderRef) unique =
    /// webhook idempotency anchor for Tingee 5-retry policy).
    /// </summary>
    public class PaymentProviderConfigConfiguration : IEntityTypeConfiguration<PaymentProviderConfig>
    {
        public void Configure(EntityTypeBuilder<PaymentProviderConfig> builder)
        {
            _ = builder.HasKey(e => e.Id);
            _ = builder.Property(e => e.TenantId).IsRequired();
            _ = builder.Property(e => e.Provider).IsRequired().HasMaxLength(30);
            _ = builder.Property(e => e.MerchantId).HasMaxLength(64);
            _ = builder.Property(e => e.ShopId).HasMaxLength(64);
            _ = builder.Property(e => e.VaAccountNumber).HasMaxLength(32);
            _ = builder.Property(e => e.VaBankBin).HasMaxLength(6);
            _ = builder.Property(e => e.IsActive).IsRequired();
            _ = builder.HasIndex(e => new { e.TenantId, e.Provider }).IsUnique()
                .HasFilter("\"IsActive\"");
        }
    }

    public class GatewayPaymentConfiguration : IEntityTypeConfiguration<GatewayPayment>
    {
        public void Configure(EntityTypeBuilder<GatewayPayment> builder)
        {
            _ = builder.HasKey(e => e.Id);
            _ = builder.Property(e => e.TenantId).IsRequired();
            _ = builder.Property(e => e.OrderId).IsRequired();
            _ = builder.Property(e => e.ReferenceType).HasMaxLength(40);
            _ = builder.HasIndex(e => e.ReferenceId);
            _ = builder.Property(e => e.Provider).IsRequired().HasMaxLength(30);
            _ = builder.Property(e => e.ProviderOrderRef).IsRequired().HasMaxLength(64);
            _ = builder.Property(e => e.Amount).HasPrecision(18, 2).IsRequired();
            _ = builder.Property(e => e.CheckoutUrl).IsRequired().HasMaxLength(500);
            _ = builder.Property(e => e.QrCodeContent).HasMaxLength(500);
            _ = builder.Property(e => e.Status).HasConversion<int>().IsRequired();
            _ = builder.Property(e => e.ProviderReference).HasMaxLength(64);
            _ = builder.HasIndex(e => new { e.Provider, e.ProviderOrderRef }).IsUnique();
            _ = builder.HasIndex(e => e.OrderId);
        }
    }
}
