using VanAn.Shared.Domain.Common;

namespace VanAn.Shared.Domain.Aggregates.TenantAggregate
{
    /// <summary>
    /// Trang chính sách pháp lý đã render sẵn của storefront. HTML do ops cung cấp (tin cậy),
    /// tenant không tự nhập. Duy nhất theo (TenantId, Key).
    /// </summary>
    public class TenantLegalPage : BaseEntity, IMustHaveTenant
    {
        /// <summary>
        /// Bộ key chuẩn 12 trang — khớp generator tools/bct (9 mẫu VBC + delivery/warranty/about tự sinh).
        /// Thứ tự theo bố cục hồ sơ Thông báo TMĐT.
        /// </summary>
        public static readonly IReadOnlyList<string> AllowedKeys =
        [
            "privacy", "complaint", "price", "payment", "conditions", "delivery",
            "returnService", "warranty", "support", "terms", "rights", "about"
        ];

        public TenantLegalPageId PageId { get; private set; } = null!;
        public string Key { get; private set; } = string.Empty;
        public string RenderedHtml { get; private set; } = string.Empty;
        public bool IsPublished { get; private set; }

        private TenantLegalPage() { }

        public TenantLegalPage(TenantId tenantId, string key, string renderedHtml, bool isPublished) : base(tenantId)
        {
            ArgumentNullException.ThrowIfNull(tenantId);
            if (tenantId.Value == Guid.Empty)
                throw new ArgumentException("TenantId cannot be empty.", nameof(tenantId));

            PageId = new TenantLegalPageId(Guid.NewGuid());
            Id = PageId.Value;
            Key = NormalizeKey(key) ?? throw new ArgumentException($"Invalid legal page key: {key}.", nameof(key));
            SetContent(renderedHtml, isPublished);
        }

        public void Update(string renderedHtml, bool isPublished, string? updatedBy = null)
        {
            SetContent(renderedHtml, isPublished);
            UpdateAudit(updatedBy);
        }

        /// <summary>Trả về key chuẩn (không phân biệt hoa thường), hoặc null nếu không hợp lệ.</summary>
        public static string? NormalizeKey(string? key) =>
            AllowedKeys.FirstOrDefault(k => string.Equals(k, key?.Trim(), StringComparison.OrdinalIgnoreCase));

        private void SetContent(string renderedHtml, bool isPublished)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(renderedHtml);
            RenderedHtml = renderedHtml;
            IsPublished = isPublished;
        }
    }
}
