using VanAn.KhachLink.Models;
using VanAn.Shared.Domain;
using VanAn.Shared.DTOs;

namespace VanAn.KhachLink.Services
{
    public class CartState
    {
        public List<CartItem> Items { get; set; } = [];
        /// <summary>Issue 4: Customer note for the order (entered on cart page, sent at checkout).</summary>
        public string OrderNote { get; set; } = string.Empty;
        /// <summary>CAFE TAKE-AWAY W1-1 (2026-11-29): mode đặt hàng từ mode switcher
        /// storefront — "DINEIN" | "TAKEAWAY" (khớp Order.OrderType domain enum có sẵn).
        /// Null = chưa chọn → Checkout giữ default "DINEIN" hiện có (backward-compatible,
        /// additive — cart localStorage cũ deserialize null). Checkout prefill nối ở W3-4.</summary>
        public string? OrderType { get; set; }
        /// <summary>CAFE TAKE-AWAY W1-1: số bàn khi DINEIN (QR bàn deep-link hoặc nhập tay).
        /// Checkout/seller badge (W2/W3) đọc từ đây.</summary>
        public string? TableNumber { get; set; }
        /// <summary>LIVESTREAM W3 (FR-B5): phiên live dẫn đơn — TakeawayStore đọc ?live=,
        /// Checkout append [Live: {id}] vào CustomerNotes để seller biết đơn từ live nào.</summary>
        public Guid? LiveSessionId { get; set; }
        /// <summary>F25: tenant pricing mode — giá catalog đã gồm VAT (gross, default)
        /// hay chưa gồm (net → VAT cộng thêm). Set từ ShopFeatureSettings.Price_Includes_Vat
        /// bởi trang checkout/cart; default true khớp chuẩn bán lẻ VN.</summary>
        public bool PriceIncludesVat { get; set; } = true;

        /// <summary>Subtotal theo giá catalog (gross mode = giá khách trả, net mode = giá chưa thuế).</summary>
        public decimal SubTotal => Items.Sum(item => item.TotalPrice);
        /// <summary>Nguyên giá chưa VAT — dòng "Tạm tính" hiển thị đồng nhất ở mọi mode.</summary>
        public decimal NetSubTotal => Items.Sum(item => VatPricing.NetAmount(item.TotalPrice, item.VatRate, PriceIncludesVat));
        /// <summary>Dòng VAT riêng — gross: trích ra từ giá, net: cộng thêm trên giá.</summary>
        public decimal TotalVatAmount => Items.Sum(item => VatPricing.VatAmount(item.TotalPrice, item.VatRate, PriceIncludesVat));
        /// <summary>Tổng khách trả = nguyên giá + VAT (gross: = giá catalog, net: = catalog + VAT).</summary>
        public decimal TotalAmount => NetSubTotal + TotalVatAmount;

        public void AddItem(ProductDto product, int quantity = 1)
        {
            if (quantity <= 0)
            {
                return;
            }

            CartItem? existingItem = Items.FirstOrDefault(i => i.ProductId == product.ProductId);
            if (existingItem != null)
            {
                // CartItem is immutable, create new instance with updated quantity
                int index = Items.IndexOf(existingItem);
                Items[index] = existingItem with { Quantity = existingItem.Quantity + quantity };
            }
            else
            {
                Items.Add(new CartItem
                {
                    Id = Guid.NewGuid(),
                    ProductId = product.ProductId,
                    ProductName = product.Name,
                    Description = product.Description ?? string.Empty,
                    Quantity = quantity,
                    UnitPrice = product.Price,
                    VatRate = product.VatRate,
                    TenantId = product.TenantId,
                    TenantName = product.TenantName ?? string.Empty,
                    IsFree = product.IsFree,
                    IsCharity = product.ProductType == FeaturedProductType.Charity
                });
            }
        }

        public void RemoveItem(Guid productId)
        {
            _ = Items.RemoveAll(i => i.ProductId == productId);
        }

        public void UpdateQuantity(Guid productId, int quantity)
        {
            if (quantity <= 0)
            {
                RemoveItem(productId);
                return;
            }

            CartItem? item = Items.FirstOrDefault(i => i.ProductId == productId);
            if (item != null)
            {
                // CartItem is immutable, create new instance with updated quantity
                int index = Items.IndexOf(item);
                Items[index] = item with { Quantity = quantity };
            }
        }

        public void Clear()
        {
            Items.Clear();
        }

        public int GetTotalItems()
        {
            return Items.Sum(i => i.Quantity);
        }
    }
}
